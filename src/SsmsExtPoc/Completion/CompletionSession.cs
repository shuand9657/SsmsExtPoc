using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using ISqlToolsWindowWithConnectionState = Microsoft.SqlServer.Management.UI.VSIntegration.ISqlToolsWindowWithConnectionState;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.TextManager.Interop;
using SsmsExtPoc.Diagnostics;
using SsmsExtPoc.Settings;
using OlePoint = Microsoft.VisualStudio.OLE.Interop.POINT;
using Task = System.Threading.Tasks.Task;

namespace SsmsExtPoc.Completion
{
    /// <summary>單一查詢視窗的補完狀態：觸發、取得候選、篩選、確認。</summary>
    internal sealed class CompletionSession : IDisposable
    {
        private const int DebounceMs = 150;

        private readonly IVsTextView _view;
        private readonly ISqlToolsWindowWithConnectionState _window;
        private readonly ParseState _parseState = new ParseState();
        private readonly Timer _debounce;

        private CompletionPopup _popup;
        private List<CompletionItem> _all = new List<CompletionItem>();
        private int _line;
        private int _startCol;
        private int _requestId;
        private string _lastDatabase;
        private readonly HashSet<CompletionItem> _describing = new HashSet<CompletionItem>();
        private volatile CompletionItem _wantedDescription;

        public CompletionSession(IVsTextView view, ISqlToolsWindowWithConnectionState window)
        {
            _view = view;
            _window = window;
            _debounce = new Timer { Interval = DebounceMs };
            _debounce.Tick += (s, e) =>
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                _debounce.Stop();
                using (Activity.OnUi("completion fetch"))
                    Fetch();
            };
        }

        public bool IsActive => _popup != null && _popup.IsShown;

        public ParseState ParseState => _parseState;

        public void OnTypeChar(char ch)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (IsActive)
            {
                if (SqlText.IsIdentifierChar(ch))
                {
                    Refilter();
                    return;
                }
                Dismiss();
            }

            if (ch == '.')
            {
                TriggerNow();
                return;
            }

            if (ch == ' ' && IsAfterOn())
            {
                _debounce.Stop();
                Fetch(joinsOnly: true);
                return;
            }

            if (SqlText.IsIdentifierChar(ch) && TryGetWord(out _, out _, out string word) && !char.IsDigit(word[0]))
            {
                _debounce.Stop();
                _debounce.Start();
            }
            else
            {
                _debounce.Stop();
            }
        }

        /// <summary>Backspace、方向鍵等命令執行後：游標離開目前單字就關閉，否則重新篩選。</summary>
        public void OnCaretMayHaveMoved()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!IsActive)
                return;
            if (ErrorHandler.Failed(_view.GetCaretPos(out int line, out int col)) || line != _line || col < _startCol)
            {
                Dismiss();
                return;
            }
            Refilter();
        }

        public void TriggerNow()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _debounce.Stop();
            Fetch();
        }

        public void MoveSelection(int delta)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _popup?.MoveSelection(delta);
        }

        public int PageSize => _popup?.PageSize ?? 10;

        public bool Commit()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var item = _popup?.SelectedItem;
            if (item == null || ErrorHandler.Failed(_view.GetCaretPos(out int line, out int col)) || line != _line || col < _startCol)
            {
                Dismiss();
                return false;
            }

            _view.GetBuffer(out IVsTextLines buffer);
            string insert = item.InsertText + AliasFor(item, buffer, line, col);
            IntPtr text = Marshal.StringToCoTaskMemUni(insert);
            try
            {
                var changed = new TextSpan[1];
                if (ErrorHandler.Succeeded(buffer.ReplaceLines(line, _startCol, line, col, text, insert.Length, changed)))
                    _view.SetCaretPos(changed[0].iEndLine, changed[0].iEndIndex);
            }
            finally
            {
                Marshal.FreeCoTaskMem(text);
            }

            Dismiss();
            return true;
        }

        /// <summary>SELECT 的 FROM／JOIN 選資料表或檢視時，回傳「 別名」；不適用時回傳空字串。</summary>
        private string AliasFor(CompletionItem item, IVsTextLines buffer, int line, int col)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!PocSettings.AutoAliasEnabled || (item.Kind != "Table" && item.Kind != "View"))
                return string.Empty;
            buffer.GetLastLineIndex(out int lastLine, out int lastIndex);
            if (ErrorHandler.Failed(buffer.GetLineText(0, 0, line, _startCol, out string before))
                || ErrorHandler.Failed(buffer.GetLineText(line, col, lastLine, lastIndex, out string after)))
                return string.Empty;

            string alias = TableAlias.Suggest(before, after, item.DisplayText);
            return alias == null ? string.Empty : " " + alias;
        }

        public void Dismiss()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _debounce.Stop();
            _requestId++;
            if (_popup != null && _popup.IsShown)
                _popup.HidePopup();
        }

        public void Dispose()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            Dismiss();
            _debounce.Dispose();
            _popup?.Dispose();
        }

        /// <param name="joinsOnly">打完「ON 」時：只有找到 JOIN 條件建議才顯示清單。</param>
        private void Fetch(bool joinsOnly = false)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (!PocSettings.CompletionEnabled || !_window.IsConnected || _window.Connection == null)
                return;
            if (ErrorHandler.Failed(_view.GetCaretPos(out int line, out int col)) || ErrorHandler.Failed(_view.GetBuffer(out IVsTextLines buffer)))
                return;

            buffer.GetLineText(0, 0, line, col, out string before);
            if (SqlText.IsInStringOrComment(before))
                return;

            buffer.GetLineText(line, 0, line, col, out string lineBefore);
            int startCol = SqlText.FindWordStart(lineBefore);

            buffer.GetLastLineIndex(out int lastLine, out int lastIndex);
            buffer.GetLineText(0, 0, lastLine, lastIndex, out string sql);

            var info = _window.Connection.Copy();
            string database = CurrentDatabase.Get(_window, info, out bool live);
            if (!string.Equals(database, _lastDatabase, StringComparison.OrdinalIgnoreCase))
            {
                Log.Write($"Completion database: {database} ({(live ? "live connection" : "connection-time DATABASE")}).");
                _lastDatabase = database;
            }
            int id = ++_requestId;

            _ = ThreadHelper.JoinableTaskFactory.RunAsync(async () =>
            {
                CompletionResult result;
                try
                {
                    result = await Task.Run(() => CompletionEngine.Instance.FindCompletions(info, database, sql, line + 1, col + 1, _parseState));
                }
                catch (Exception ex)
                {
                    await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                    Log.Write("Completion error: " + ex.Message);
                    return;
                }

                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                if (!result.ProviderCached)
                    Log.Write($"Completion provider created for {info.ServerName}/{database} in {result.ProviderMs} ms.");
                long total = result.ProviderMs + result.BindMs + result.FindMs;
                if (total >= 1000)
                    Log.Write($"[Perf] Slow completion ({database}, {sql.Length} chars): provider {result.ProviderMs}, parse+bind {result.BindMs}, find {result.FindMs} ms.");
                if (result.JoinError != null)
                    Log.Write("Join suggestion error: " + result.JoinError);
                if (id != _requestId)
                    return;
                if (joinsOnly && (result.Joins == null || result.Joins.Count == 0))
                    return;
                if (ErrorHandler.Failed(_view.GetCaretPos(out int nowLine, out int nowCol)) || nowLine != line || nowCol < startCol)
                    return;

                using (Activity.OnUi($"completion show ({result.Declarations.Count} items)"))
                {
                    _line = line;
                    _startCol = startCol;
                    _all = BuildItems(result);
                    Refilter();
                }
            });
        }

        private static List<CompletionItem> BuildItems(CompletionResult result)
        {
            var items = new List<CompletionItem>();
            if (result.Joins != null)
            {
                foreach (var join in result.Joins)
                {
                    var item = new CompletionItem(join.Text, join.Text, JoinSuggestion.Kind, null);
                    item.SetDescription(join.Reason);
                    items.Add(item);
                }
            }
            items.AddRange(Snippets.All.Select(s => new CompletionItem(s.Key, s.Value, Snippets.Kind, null)));
            items.AddRange(result.Candidates.Select(c => new CompletionItem(c.Title, SqlText.QuoteIfNeeded(c.Title), c.Type, c)));
            return items;
        }

        /// <summary>只為目前選取的項目在背景計算說明；選取已移開的請求直接略過。</summary>
        private void LoadDescription(CompletionItem item)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (item.DescriptionLoaded || !(item.Source is Candidate candidate) || _describing.Contains(item))
                return;

            _describing.Add(item);
            _wantedDescription = item;
            _ = ThreadHelper.JoinableTaskFactory.RunAsync(async () =>
            {
                string description = null;
                long ms = 0;
                bool skipped = false;
                try
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    description = await Task.Run(() =>
                    {
                        if (!ReferenceEquals(_wantedDescription, item))
                        {
                            skipped = true;
                            return null;
                        }
                        return CompletionEngine.Instance.GetDescription(candidate);
                    });
                    ms = sw.ElapsedMilliseconds;
                }
                catch (Exception ex)
                {
                    await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                    _describing.Remove(item);
                    item.SetDescription(null);
                    Log.Write($"Describe {item.DisplayText} failed: {ex.Message}");
                    return;
                }

                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                _describing.Remove(item);
                if (skipped)
                    return;
                item.SetDescription(description);
                if (ms >= 500)
                    Log.Write($"[Perf] Describe {item.DisplayText} took {ms} ms.");
                _popup?.RefreshDescription(item);
            });
        }

        private void Refilter()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (!TryGetWord(out int line, out int col, out string prefix) || line != _line || col - prefix.Length != _startCol)
            {
                Dismiss();
                return;
            }

            var filtered = Filter(prefix);
            if (filtered.Count == 0)
            {
                if (_popup != null && _popup.IsShown)
                    _popup.HidePopup();
                return;
            }

            EnsurePopup();
            _popup.SetItems(filtered);
            ShowPopup();
        }

        /// <summary>前綴相符在前（snippet 只在前綴相符時出現），其次是包含，最後是忽略底線後相符（sysd → SYS_DEPTS）。</summary>
        private List<CompletionItem> Filter(string prefix)
        {
            if (prefix.Length == 0)
                return _all.Where(i => i.Kind != Snippets.Kind).ToList();

            var starts = _all.Where(i => i.DisplayText.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            var contains = _all.Where(i => i.Kind != Snippets.Kind
                && !i.DisplayText.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && i.DisplayText.IndexOf(prefix, StringComparison.OrdinalIgnoreCase) >= 0);
            string bare = prefix.Replace("_", string.Empty);
            var ignoringUnderscore = bare.Length == 0 ? Enumerable.Empty<CompletionItem>() : _all.Where(i => i.Kind != Snippets.Kind
                && i.DisplayText.IndexOf(prefix, StringComparison.OrdinalIgnoreCase) < 0
                && i.DisplayText.Replace("_", string.Empty).IndexOf(bare, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(i => i.DisplayText.Replace("_", string.Empty).StartsWith(bare, StringComparison.OrdinalIgnoreCase) ? 0 : 1);
            return starts.Concat(contains).Concat(ignoringUnderscore).ToList();
        }

        /// <summary>剛打完「ON 」：游標前（去掉空白）的單字是 ON。</summary>
        private bool IsAfterOn()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (ErrorHandler.Failed(_view.GetCaretPos(out int line, out int col)) || ErrorHandler.Failed(_view.GetBuffer(out IVsTextLines buffer)))
                return false;
            if (ErrorHandler.Failed(buffer.GetLineText(line, 0, line, col, out string before)))
                return false;
            string trimmed = before.TrimEnd();
            return trimmed.Length >= 2
                && trimmed.EndsWith("ON", StringComparison.OrdinalIgnoreCase)
                && (trimmed.Length == 2 || !SqlText.IsIdentifierChar(trimmed[trimmed.Length - 3]));
        }

        private bool TryGetWord(out int line, out int col, out string word)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            word = string.Empty;
            line = col = 0;
            if (ErrorHandler.Failed(_view.GetCaretPos(out line, out col)) || ErrorHandler.Failed(_view.GetBuffer(out IVsTextLines buffer)))
                return false;
            if (col == 0)
                return true;
            if (ErrorHandler.Failed(buffer.GetLineText(line, 0, line, col, out string before)))
                return false;
            word = before.Substring(SqlText.FindWordStart(before));
            return true;
        }

        private void EnsurePopup()
        {
            if (_popup != null)
                return;
            _popup = new CompletionPopup();
            _popup.CommitRequested += (s, e) =>
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                Commit();
            };
            _popup.DescriptionNeeded += (s, item) =>
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                LoadDescription(item);
            };
        }

        private void ShowPopup()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var pt = new OlePoint[1];
            if (ErrorHandler.Failed(_view.GetPointOfLineColumn(_line, _startCol, pt)))
                return;
            IntPtr hwnd = _view.GetWindowHandle();
            var screen = new NativeMethods.POINT { X = pt[0].x, Y = pt[0].y };
            NativeMethods.ClientToScreen(hwnd, ref screen);
            _view.GetLineHeight(out int lineHeight);

            var owner = new OwnerWindow(NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT));
            _popup.ShowAt(owner, new Point(screen.X, screen.Y), lineHeight);
        }

        private sealed class OwnerWindow : IWin32Window
        {
            public OwnerWindow(IntPtr handle) => Handle = handle;
            public IntPtr Handle { get; }
        }

        private static class NativeMethods
        {
            public const uint GA_ROOT = 2;

            [StructLayout(LayoutKind.Sequential)]
            public struct POINT
            {
                public int X;
                public int Y;
            }

            [DllImport("user32.dll")]
            public static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

            [DllImport("user32.dll")]
            public static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);
        }
    }
}
