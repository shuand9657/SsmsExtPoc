using System;
using System.Diagnostics;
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
    /// <summary>Ctrl+K, I：顯示游標所在名稱的說明（含 MS_Description）；任何按鍵、捲動或失去焦點即關閉。</summary>
    internal sealed class QuickInfoSession : IDisposable
    {
        private const int SlowMs = 500;

        private readonly IVsTextView _view;
        private readonly ISqlToolsWindowWithConnectionState _window;
        private readonly ParseState _parseState;
        private QuickInfoPopup _popup;
        private int _requestId;

        public QuickInfoSession(IVsTextView view, ISqlToolsWindowWithConnectionState window, ParseState parseState)
        {
            _view = view;
            _window = window;
            _parseState = parseState;
        }

        public bool IsActive => _popup != null && _popup.IsShown;

        public void TriggerNow()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            Dismiss();

            if (!PocSettings.CompletionEnabled || !_window.IsConnected || _window.Connection == null)
                return;
            if (ErrorHandler.Failed(_view.GetCaretPos(out int line, out int col)) || ErrorHandler.Failed(_view.GetBuffer(out IVsTextLines buffer)))
                return;

            buffer.GetLineText(0, 0, line, col, out string before);
            if (SqlText.IsInStringOrComment(before))
                return;
            buffer.GetLastLineIndex(out int lastLine, out int lastIndex);
            buffer.GetLineText(0, 0, lastLine, lastIndex, out string sql);

            var info = _window.Connection.Copy();
            string database = CurrentDatabase.Get(_window, info, out _);
            int id = ++_requestId;

            _ = ThreadHelper.JoinableTaskFactory.RunAsync(async () =>
            {
                QuickInfoResult result;
                var sw = Stopwatch.StartNew();
                try
                {
                    result = await Task.Run(() => CompletionEngine.Instance.FindQuickInfo(info, database, sql, line + 1, col + 1, _parseState));
                }
                catch (Exception ex)
                {
                    await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                    Log.Write("Quick info error: " + ex.Message);
                    return;
                }

                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                if (sw.ElapsedMilliseconds >= SlowMs)
                    Log.Write($"[Perf] Quick info took {sw.ElapsedMilliseconds} ms.");
                if (id != _requestId || result == null)
                    return;
                if (ErrorHandler.Failed(_view.GetCaretPos(out int nowLine, out int nowCol)) || nowLine != line || nowCol != col)
                    return;

                using (Activity.OnUi("quick info show"))
                    Show(result);
            });
        }

        public void Dismiss()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _requestId++;
            _popup?.HideIfShown();
        }

        public void Dispose()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            Dismiss();
            _popup?.Dispose();
        }

        private void Show(QuickInfoResult result)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var pt = new OlePoint[1];
            if (ErrorHandler.Failed(_view.GetPointOfLineColumn(result.StartLine, result.StartColumn, pt)))
                return;
            IntPtr hwnd = _view.GetWindowHandle();
            var screen = new NativeMethods.POINT { X = pt[0].x, Y = pt[0].y };
            NativeMethods.ClientToScreen(hwnd, ref screen);
            _view.GetLineHeight(out int lineHeight);

            if (_popup == null)
                _popup = new QuickInfoPopup();
            var owner = new OwnerWindow(NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT));
            _popup.ShowInfo(owner, result, new System.Drawing.Point(screen.X, screen.Y), lineHeight);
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
