using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.SqlServer.Management.Common;
using Microsoft.SqlServer.Management.Smo.RegSvrEnum;
using Microsoft.SqlServer.Management.SmoMetadataProvider;
using Microsoft.SqlServer.Management.SqlParser.Binder;
using Microsoft.SqlServer.Management.SqlParser.Intellisense;
using Microsoft.SqlServer.Management.SqlParser.MetadataProvider;
using Microsoft.SqlServer.Management.SqlParser.Parser;
using SsmsExtPoc.Diagnostics;

namespace SsmsExtPoc.Completion
{
    /// <summary>每個查詢視窗保留上一次剖析結果，供 IncrementalParse 使用。</summary>
    internal sealed class ParseState
    {
        public ParseResult Last;
    }

    internal sealed class Candidate
    {
        public string Title;
        public string Type;
        public Declaration Declaration;
        public ServerEntry Server;
    }

    /// <summary>同一伺服器（與驗證身分）共用的 binder、連線與 MS_Description 快取。</summary>
    internal sealed class ServerEntry
    {
        public IBinder Binder;
        public ServerConnection Connection;
        public readonly Dictionary<string, Dictionary<string, string>> MsDescriptions =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
    }

    internal sealed class CompletionResult
    {
        public IList<Declaration> Declarations;
        public List<Candidate> Candidates;
        /// <summary>游標在 JOIN ... ON 之後時的條件建議；不在這個位置時為 null。</summary>
        public List<JoinCondition> Joins;
        public string JoinError;
        public bool ProviderCached;
        public long ProviderMs, BindMs, FindMs;
    }

    internal sealed class WarmupResult
    {
        public bool ProviderCached;
        public int Objects, Descriptions;
        public long ProviderMs, ObjectsMs, DescriptionsMs;
    }

    /// <summary>
    /// 包裝 SSMS 內建 IntelliSense 引擎（SqlParser + SmoMetadataProvider）。
    /// 引擎不保證執行緒安全，所有呼叫以單一鎖序列化，並在背景執行緒執行。
    /// </summary>
    internal sealed class CompletionEngine
    {
        public static CompletionEngine Instance { get; } = new CompletionEngine();

        private static readonly ParseOptions Options = new ParseOptions("GO", true);
        private static readonly MetadataDisplayInfoProvider DisplayInfo = new MetadataDisplayInfoProvider();

        private readonly object _gate = new object();
        private readonly Dictionary<string, ServerEntry> _servers = new Dictionary<string, ServerEntry>();
        private readonly HashSet<string> _warmed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public void ClearCache()
        {
            lock (_gate)
                _servers.Clear();
            lock (_warmed)
                _warmed.Clear();
        }

        /// <summary>同一伺服器＋資料庫只預載一次；回傳 false 表示已預載過或正在預載。</summary>
        public bool TryBeginWarmup(UIConnectionInfo info, string database)
        {
            lock (_warmed)
                return _warmed.Add(ServerKey(info) + "|" + database);
        }

        public void CancelWarmup(UIConnectionInfo info, string database)
        {
            lock (_warmed)
                _warmed.Remove(ServerKey(info) + "|" + database);
        }

        /// <summary>
        /// 預先建立 provider、繫結「SELECT * FROM 」並取候選，讓引擎先向伺服器載入資料表清單；
        /// 同時載入 MS_Description。之後第一次跳出候選視窗就不必等。
        /// </summary>
        public WarmupResult Warmup(UIConnectionInfo info, string database)
        {
            const string sql = "SELECT * FROM ";
            Activity.SetEngine("waiting for lock");
            lock (_gate)
            {
                try
                {
                    var result = new WarmupResult();
                    var sw = Stopwatch.StartNew();
                    var server = GetServer(info, database, out result.ProviderCached);
                    result.ProviderMs = sw.ElapsedMilliseconds;

                    Activity.SetEngine("warm-up " + database);
                    var parse = Parser.IncrementalParse(sql, null, Options);
                    Bind(server, database, parse);
                    result.Objects = Resolver.FindCompletions(parse, 1, sql.Length + 1, DisplayInfo)?.Count ?? 0;
                    result.ObjectsMs = sw.ElapsedMilliseconds - result.ProviderMs;

                    Activity.SetEngine("warm-up MS_Description " + database);
                    result.Descriptions = MsDescriptionStore.Preload(server, database);
                    result.DescriptionsMs = sw.ElapsedMilliseconds - result.ProviderMs - result.ObjectsMs;
                    return result;
                }
                finally
                {
                    Activity.SetEngine(null);
                }
            }
        }

        /// <param name="line">1-based</param>
        /// <param name="col">1-based</param>
        public CompletionResult FindCompletions(UIConnectionInfo info, string database, string sql, int line, int col, ParseState state)
        {
            Activity.SetEngine("waiting for lock");
            lock (_gate)
            {
                try
                {
                    var result = new CompletionResult();
                    var sw = Stopwatch.StartNew();

                    var server = GetServer(info, database, out result.ProviderCached);
                    result.ProviderMs = sw.ElapsedMilliseconds;

                    var parse = ParseAndBindSafe(server, database, sql, line, col, state);
                    result.BindMs = sw.ElapsedMilliseconds - result.ProviderMs;

                    Activity.SetEngine("find completions");
                    result.Declarations = Resolver.FindCompletions(parse, line, col, DisplayInfo) ?? new List<Declaration>();
                    result.Candidates = new List<Candidate>(result.Declarations.Count);
                    foreach (var d in result.Declarations)
                    {
                        if (!string.IsNullOrEmpty(d.Title))
                            result.Candidates.Add(new Candidate { Title = d.Title, Type = d.Type.ToString(), Declaration = d, Server = server });
                    }
                    try
                    {
                        Activity.SetEngine("join suggestions");
                        result.Joins = JoinSuggestion.Build(parse, sql, line, col);
                    }
                    catch (Exception ex)
                    {
                        result.JoinError = ex.Message;
                    }
                    result.FindMs = sw.ElapsedMilliseconds - result.ProviderMs - result.BindMs;
                    return result;
                }
                finally
                {
                    Activity.SetEngine(null);
                }
            }
        }

        /// <summary>游標所在函數／預存程序的參數提示；游標不在參數範圍內時回傳 null。</summary>
        /// <param name="line">1-based</param>
        /// <param name="col">1-based</param>
        /// <param name="sqlBeforeCaret">游標前的文字；彙總函數（COUNT 等）後面接著既有文字時，引擎用完整文字找不到參數位置，改用這段重試。</param>
        public SignatureResult FindSignature(UIConnectionInfo info, string database, string sql, string sqlBeforeCaret, int line, int col, ParseState state)
        {
            Activity.SetEngine("waiting for lock");
            lock (_gate)
            {
                try
                {
                    var server = GetServer(info, database, out _);

                    var parse = ParseAndBindSafe(server, database, sql, line, col, state);

                    Activity.SetEngine("find signature");
                    var locations = Resolver.GetMethodNameAndParams(parse, line, col, DisplayInfo);
                    if (locations == null && sqlBeforeCaret.Length < sql.Length)
                    {
                        parse = ParseAndBindSafe(server, database, sqlBeforeCaret, line, col, null);
                        Activity.SetEngine("find signature (text before caret)");
                        locations = Resolver.GetMethodNameAndParams(parse, line, col, DisplayInfo);
                    }
                    if (locations == null)
                        return null;
                    var methods = Resolver.FindMethods(parse, line, col, DisplayInfo);
                    if (methods == null || methods.Count == 0)
                        return null;

                    int index = 0;
                    if (locations.ParamSeperatorLocations != null)
                    {
                        foreach (var sep in locations.ParamSeperatorLocations)
                        {
                            if (sep.LineNumber < line || (sep.LineNumber == line && sep.ColumnNumber < col))
                                index++;
                        }
                    }

                    var result = new SignatureResult
                    {
                        ParameterIndex = index,
                        NameLine = locations.NameStartLocation.LineNumber - 1,
                        NameColumn = locations.NameStartLocation.ColumnNumber - 1,
                    };
                    foreach (var m in methods)
                    {
                        var sig = new SignatureInfo
                        {
                            Name = m.Name,
                            Returns = m.Type,
                            Description = m.Description,
                            Parentheses = m.ShouldShowParentheses,
                            VarArg = m.IsVarArg,
                        };
                        if (m.Parameters != null)
                        {
                            foreach (var p in m.Parameters)
                                sig.Parameters.Add(new ParameterInfo { Display = string.IsNullOrEmpty(p.Display) ? p.Name : p.Display, Description = p.Description });
                        }
                        result.Signatures.Add(sig);
                    }
                    return result;
                }
                finally
                {
                    Activity.SetEngine(null);
                }
            }
        }

        /// <summary>游標所在名稱的說明（Ctrl+K, I）；不在名稱上時回傳 null。</summary>
        /// <param name="line">1-based</param>
        /// <param name="col">1-based</param>
        public QuickInfoResult FindQuickInfo(UIConnectionInfo info, string database, string sql, int line, int col, ParseState state)
        {
            Activity.SetEngine("waiting for lock");
            lock (_gate)
            {
                try
                {
                    var server = GetServer(info, database, out _);
                    var parse = ParseAndBindSafe(server, database, sql, line, col, state);

                    Activity.SetEngine("find quick info");
                    var quick = Resolver.GetQuickInfo(parse, line, col, DisplayInfo);
                    if (quick == null || string.IsNullOrWhiteSpace(quick.Text))
                        return null;

                    var result = new QuickInfoResult
                    {
                        Text = quick.Text.Trim(),
                        StartLine = quick.StartLocation.LineNumber - 1,
                        StartColumn = quick.StartLocation.ColumnNumber - 1,
                    };

                    int start = quick.StartLocation.Offset, end = quick.EndLocation.Offset;
                    if (start >= 0 && end > start && end <= sql.Length)
                    {
                        Activity.SetEngine("quick info MS_Description");
                        result.MsDescription = FindMsDescription(server, parse, sql.Substring(start, end - start), quick.EndLocation);
                    }
                    return result;
                }
                finally
                {
                    Activity.SetEngine(null);
                }
            }
        }

        /// <summary>游標緊接在 SELECT 清單的 * 之後時，取得要展開的欄位；不是這種位置時回傳 null。</summary>
        /// <param name="line">1-based</param>
        /// <param name="col">1-based</param>
        public StarExpansionResult ExpandStar(UIConnectionInfo info, string database, string sql, int line, int col, ParseState state)
        {
            Activity.SetEngine("waiting for lock");
            lock (_gate)
            {
                try
                {
                    var server = GetServer(info, database, out _);
                    var parse = ParseAndBindSafe(server, database, sql, line, col, state);
                    Activity.SetEngine("expand *");
                    return StarExpansion.Build(parse, line, col);
                }
                finally
                {
                    Activity.SetEngine(null);
                }
            }
        }

        /// <summary>在名稱結尾取補完候選，找出同名宣告以取得中繼資料物件（別名欄位也能對回實體資料表）。</summary>
        private static string FindMsDescription(ServerEntry server, ParseResult parse, string word, Location end)
        {
            string name = word.Trim().Trim('[', ']', '"');
            var declarations = Resolver.FindCompletions(parse, end.LineNumber, end.ColumnNumber, DisplayInfo);
            if (declarations == null)
                return null;
            foreach (var d in declarations)
            {
                if (!string.Equals(d.Title, name, StringComparison.OrdinalIgnoreCase))
                    continue;
                string text = MsDescriptionStore.Find(server, d);
                if (!string.IsNullOrEmpty(text))
                    return text;
            }
            return null;
        }

        /// <summary>
        /// 剖析並繫結。繫結失敗（例如 Internal Binder Error）時：先丟掉上一次的剖析結果重新剖析
        /// （避免 IncrementalParse 一直沿用壞掉的節點），仍失敗就只繫結游標所在的陳述式。
        /// </summary>
        private static ParseResult ParseAndBindSafe(ServerEntry server, string database, string sql, int line, int col, ParseState state)
        {
            ParseResult parse = null;
            try
            {
                parse = Parser.IncrementalParse(sql, state?.Last, Options);
                Bind(server, database, parse);
                if (state != null)
                    state.Last = parse;
                return parse;
            }
            catch (Exception first)
            {
                if (state != null)
                    state.Last = null;

                try
                {
                    Activity.SetEngine("re-parse after binder error");
                    var fresh = Parser.IncrementalParse(sql, null, Options);
                    Bind(server, database, fresh);
                    if (state != null)
                        state.Last = fresh;
                    BinderErrorReport.Write(first, sql, line, col, "recovered by fresh parse");
                    return fresh;
                }
                catch
                {
                }

                string isolated = BinderErrorReport.IsolateStatement(parse, sql, line, col);
                if (isolated != null)
                {
                    try
                    {
                        Activity.SetEngine("bind current statement only");
                        var single = Parser.IncrementalParse(isolated, null, Options);
                        Bind(server, database, single);
                        BinderErrorReport.Write(first, sql, line, col, "recovered by binding current statement only");
                        return single;
                    }
                    catch
                    {
                    }
                }

                BinderErrorReport.Write(first, sql, line, col, "not recovered");
                throw;
            }
        }

        private static void Bind(ServerEntry server, string database, ParseResult parse)
        {
            Activity.SetEngine("bind " + database);
            server.Binder.Bind(new[] { parse }, database, BindMode.Batch);
        }

        private static string ServerKey(UIConnectionInfo info) => $"{info.ServerName}|{info.AuthenticationType}|{info.UserName}";

        private ServerEntry GetServer(UIConnectionInfo info, string database, out bool cached)
        {
            string key = ServerKey(info);
            cached = _servers.TryGetValue(key, out var server);
            if (!cached)
            {
                Activity.SetEngine("create provider " + info.ServerName);
                var connection = CreateServerConnection(info, database);
                var provider = SmoMetadataProvider.CreateConnectedProvider(connection);
                server = new ServerEntry { Binder = BinderProvider.CreateBinder(provider), Connection = connection };
                _servers[key] = server;
            }
            return server;
        }

        /// <summary>
        /// 計算單一候選的說明（引擎說明 + MS_Description）；可能觸發 SMO 或查詢資料庫，必須在背景執行。
        /// </summary>
        public string GetDescription(Candidate candidate)
        {
            Activity.SetEngine("describe " + candidate.Title);
            lock (_gate)
            {
                try
                {
                    var parts = new List<string>();
                    string engine = candidate.Declaration.Description?.Trim();
                    if (!string.IsNullOrEmpty(engine) && !string.Equals(engine, candidate.Title, StringComparison.OrdinalIgnoreCase))
                        parts.Add(engine);

                    string ms = MsDescriptionStore.Find(candidate.Server, candidate.Declaration);
                    if (!string.IsNullOrEmpty(ms))
                        parts.Add(ms);

                    return string.Join(Environment.NewLine, parts);
                }
                finally
                {
                    Activity.SetEngine(null);
                }
            }
        }

        public static string GetDatabase(UIConnectionInfo info)
        {
            string db = info.AdvancedOptions?["DATABASE"];
            return string.IsNullOrEmpty(db) ? "master" : db;
        }

        private static ServerConnection CreateServerConnection(UIConnectionInfo info, string database)
        {
            ServerConnection conn;
            switch (info.AuthenticationType)
            {
                case 0:
                    conn = new ServerConnection(info.ServerName) { LoginSecure = true };
                    break;
                case 1:
                    conn = new ServerConnection(info.ServerName, info.UserName, info.InMemoryPassword);
                    break;
                default:
                    if (info.RenewableToken == null)
                        throw new NotSupportedException($"尚未支援驗證方式 {info.AuthenticationType}");
                    conn = new ServerConnection(info.RenewableToken) { ServerInstance = info.ServerName };
                    break;
            }

            conn.DatabaseName = database;
            conn.ApplicationName = "SsmsExtPoc IntelliSense";
            conn.ConnectTimeout = 15;
            conn.EncryptConnection = ReadBool(info, "ENCRYPT_CONNECTION");
            conn.TrustServerCertificate = ReadBool(info, "TRUST_SERVER_CERTIFICATE");
            return conn;
        }

        private static bool ReadBool(UIConnectionInfo info, string key)
            => bool.TryParse(info.AdvancedOptions?[key], out bool v) && v;
    }
}
