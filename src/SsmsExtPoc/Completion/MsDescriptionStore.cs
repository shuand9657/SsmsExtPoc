using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Reflection;
using Microsoft.SqlServer.Management.SqlParser.Intellisense;
using Microsoft.SqlServer.Management.SqlParser.Metadata;

namespace SsmsExtPoc.Completion
{
    /// <summary>
    /// 擴充屬性 MS_Description：每個資料庫第一次用到時一次查回所有資料表、檢視、程序、函數及其欄位的描述並快取。
    /// 只在 CompletionEngine 的鎖內呼叫。
    /// </summary>
    internal static class MsDescriptionStore
    {
        private static readonly FieldInfo MetadataObjectField =
            typeof(Declaration).GetField("metadataObject", BindingFlags.Instance | BindingFlags.NonPublic);

        private const string Query = @"
SELECT s.name, o.name, c.name, CAST(ep.value AS nvarchar(4000))
FROM {0}.sys.extended_properties ep
JOIN {0}.sys.objects o ON o.object_id = ep.major_id
JOIN {0}.sys.schemas s ON s.schema_id = o.schema_id
LEFT JOIN {0}.sys.columns c ON ep.minor_id <> 0 AND c.object_id = ep.major_id AND c.column_id = ep.minor_id
WHERE ep.class = 1 AND ep.name = N'MS_Description'
  AND o.type IN ('U', 'V', 'P', 'FN', 'IF', 'TF')
  AND (ep.minor_id = 0 OR c.column_id IS NOT NULL)";

        public static string Find(ServerEntry server, Declaration declaration)
        {
            if (server == null || !(MetadataObjectField?.GetValue(declaration) is IMetadataObject obj))
                return null;

            string column = null;
            ISchemaOwnedObject owner;
            if (obj is IColumn col)
            {
                column = col.Name;
                owner = (col.Parent?.Unaliased ?? col.Parent) as ISchemaOwnedObject;
            }
            else if (obj is ITabular tabular)
            {
                owner = (tabular.Unaliased ?? tabular) as ISchemaOwnedObject;
            }
            else
            {
                owner = obj as ISchemaOwnedObject;
            }

            string database = owner?.Schema?.Database?.Name;
            if (string.IsNullOrEmpty(database))
                return null;

            var map = GetMap(server, database);
            string key = Key(owner.Schema.Name, owner.Name, column);
            return map.TryGetValue(key, out var text) ? text : null;
        }

        public static int Preload(ServerEntry server, string database) => GetMap(server, database).Count;

        private static Dictionary<string, string> GetMap(ServerEntry server, string database)
        {
            if (server.MsDescriptions.TryGetValue(database, out var map))
                return map;

            map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            server.MsDescriptions[database] = map;

            var sw = Stopwatch.StartNew();
            try
            {
                string db = "[" + database.Replace("]", "]]") + "]";
                var data = server.Connection.ExecuteWithResults(string.Format(Query, db));
                foreach (DataRow row in data.Tables[0].Rows)
                {
                    string text = row[3] as string;
                    if (!string.IsNullOrWhiteSpace(text))
                        map[Key((string)row[0], (string)row[1], row[2] as string)] = text.Trim();
                }
                ThreadHelperLog($"MS_Description loaded for {database}: {map.Count} entries in {sw.ElapsedMilliseconds} ms.");
            }
            catch (Exception ex)
            {
                ThreadHelperLog($"MS_Description load failed for {database}: {ex.Message}");
            }
            return map;
        }

        private static string Key(string schema, string obj, string column)
            => column == null ? $"{schema}.{obj}" : $"{schema}.{obj}.{column}";

        private static void ThreadHelperLog(string message)
            => _ = Microsoft.VisualStudio.Shell.ThreadHelper.JoinableTaskFactory.RunAsync(async () =>
            {
                await Microsoft.VisualStudio.Shell.ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                Log.Write(message);
            });
    }
}
