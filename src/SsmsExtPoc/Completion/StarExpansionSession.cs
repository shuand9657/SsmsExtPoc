using System;
using System.Runtime.InteropServices;
using System.Text;
using ISqlToolsWindowWithConnectionState = Microsoft.SqlServer.Management.UI.VSIntegration.ISqlToolsWindowWithConnectionState;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.TextManager.Interop;
using SsmsExtPoc.Settings;
using Task = System.Threading.Tasks.Task;

namespace SsmsExtPoc.Completion
{
    /// <summary>
    /// 游標在 SELECT 清單的 * 之後按 Tab：展開成欄位清單（每欄一行、逗號在行尾、對齊 * 的位置）。
    /// 引擎在背景計算；不能展開時把 Tab 照常送出。
    /// </summary>
    internal sealed class StarExpansionSession
    {
        private readonly IVsTextView _view;
        private readonly ISqlToolsWindowWithConnectionState _window;
        private readonly ParseState _parseState;
        private readonly Action _sendTab;
        private int _requestId;

        public StarExpansionSession(IVsTextView view, ISqlToolsWindowWithConnectionState window, ParseState parseState, Action sendTab)
        {
            _view = view;
            _window = window;
            _parseState = parseState;
            _sendTab = sendTab;
        }

        /// <returns>true 表示 Tab 由這裡處理（展開或稍後補送 Tab）。</returns>
        public bool TryHandleTab()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (!PocSettings.CompletionEnabled || !_window.IsConnected || _window.Connection == null)
                return false;
            if (ErrorHandler.Failed(_view.GetCaretPos(out int line, out int col)) || col == 0)
                return false;
            if (ErrorHandler.Failed(_view.GetBuffer(out IVsTextLines buffer)))
                return false;
            buffer.GetLineText(line, 0, line, col, out string lineBefore);
            if (lineBefore.Length == 0 || lineBefore[lineBefore.Length - 1] != '*')
                return false;
            buffer.GetLineText(0, 0, line, col, out string before);
            if (SqlText.IsInStringOrComment(before))
                return false;

            buffer.GetLastLineIndex(out int lastLine, out int lastIndex);
            buffer.GetLineText(0, 0, lastLine, lastIndex, out string sql);
            var info = _window.Connection.Copy();
            string database = CurrentDatabase.Get(_window, info, out _);
            int id = ++_requestId;

            _ = ThreadHelper.JoinableTaskFactory.RunAsync(async () =>
            {
                StarExpansionResult result = null;
                string error = null;
                try
                {
                    result = await Task.Run(() => CompletionEngine.Instance.ExpandStar(info, database, sql, line + 1, col + 1, _parseState));
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }

                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                if (id != _requestId || !Unchanged(buffer, line, col, lineBefore))
                    return;

                if (result?.Columns != null)
                {
                    Apply(buffer, result, line, col);
                    return;
                }

                if (error != null)
                    Log.Write("Expand * error: " + error);
                else if (result?.Reason != null)
                    Log.Write("Expand * skipped: " + result.Reason);
                _sendTab();
            });
            return true;
        }

        private bool Unchanged(IVsTextLines buffer, int line, int col, string lineBefore)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (ErrorHandler.Failed(_view.GetCaretPos(out int nowLine, out int nowCol)) || nowLine != line || nowCol != col)
                return false;
            return ErrorHandler.Succeeded(buffer.GetLineText(line, 0, line, col, out string now)) && now == lineBefore;
        }

        private void Apply(IVsTextLines buffer, StarExpansionResult result, int line, int col)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            buffer.GetLineText(result.StartLine, 0, result.StartLine, result.StartColumn, out string head);
            var indent = new StringBuilder(head.Length);
            foreach (char c in head)
                indent.Append(c == '\t' ? '\t' : ' ');

            string text = string.Join("," + Environment.NewLine + indent, result.Columns);
            IntPtr ptr = Marshal.StringToCoTaskMemUni(text);
            try
            {
                var changed = new TextSpan[1];
                int hr = buffer.ReplaceLines(result.StartLine, result.StartColumn, line, col, ptr, text.Length, changed);
                if (ErrorHandler.Failed(hr))
                {
                    Log.Write($"Expand * failed: ReplaceLines 0x{hr:X8}");
                    return;
                }
                _view.SetCaretPos(changed[0].iEndLine, changed[0].iEndIndex);
            }
            finally
            {
                Marshal.FreeCoTaskMem(ptr);
            }
            Log.Write($"Expanded * into {result.Columns.Count} columns.");
        }
    }
}
