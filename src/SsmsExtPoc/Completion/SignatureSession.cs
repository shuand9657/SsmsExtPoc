using System;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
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
    /// <summary>
    /// 單一查詢視窗的參數提示：輸入「(」「,」、EXEC 程序名稱後的空白或 Ctrl+Shift+Space 時觸發；
    /// 顯示中移動游標會重新計算目前參數，離開參數範圍即關閉。
    /// </summary>
    internal sealed class SignatureSession : IDisposable
    {
        private const int RefreshDelayMs = 120;
        private static readonly Regex ExecProcedure = new Regex(@"\bEXEC(UTE)?\s+[\w.\[\]#@$]+\s$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private readonly IVsTextView _view;
        private readonly ISqlToolsWindowWithConnectionState _window;
        private readonly ParseState _parseState;
        private readonly Timer _refresh;

        private SignaturePopup _popup;
        private SignatureResult _result;
        private int _overload;
        private int _requestId;

        public SignatureSession(IVsTextView view, ISqlToolsWindowWithConnectionState window, ParseState parseState)
        {
            _view = view;
            _window = window;
            _parseState = parseState;
            _refresh = new Timer { Interval = RefreshDelayMs };
            _refresh.Tick += (s, e) =>
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                _refresh.Stop();
                using (Activity.OnUi("signature refresh"))
                    Fetch();
            };
        }

        public bool IsActive => _popup != null && _popup.IsShown;

        public bool HasOverloads => IsActive && _result != null && _result.Signatures.Count > 1;

        public void OnTypeChar(char ch)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (ch == '(' || ch == ',' || (ch == ')' && IsActive))
            {
                TriggerNow();
                return;
            }
            if (ch == ' ' && IsExecProcedure())
            {
                TriggerNow();
                return;
            }
            if (IsActive && !SqlText.IsIdentifierChar(ch))
                ScheduleRefresh();
        }

        public void OnCaretMayHaveMoved()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (IsActive)
                ScheduleRefresh();
        }

        public void TriggerNow()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _refresh.Stop();
            Fetch();
        }

        public void MoveOverload(int delta)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!HasOverloads)
                return;
            int count = _result.Signatures.Count;
            _overload = ((_overload + delta) % count + count) % count;
            Show();
        }

        public void Dismiss()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _refresh.Stop();
            _requestId++;
            _result = null;
            _popup?.HideIfShown();
        }

        public void Dispose()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            Dismiss();
            _refresh.Dispose();
            _popup?.Dispose();
        }

        private void ScheduleRefresh()
        {
            _refresh.Stop();
            _refresh.Start();
        }

        private bool IsExecProcedure()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (ErrorHandler.Failed(_view.GetCaretPos(out int line, out int col)) || ErrorHandler.Failed(_view.GetBuffer(out IVsTextLines buffer)))
                return false;
            return ErrorHandler.Succeeded(buffer.GetLineText(line, 0, line, col, out string before)) && ExecProcedure.IsMatch(before);
        }

        private void Fetch()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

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
                SignatureResult result;
                try
                {
                    result = await Task.Run(() => CompletionEngine.Instance.FindSignature(info, database, sql, before, line + 1, col + 1, _parseState));
                }
                catch (Exception ex)
                {
                    await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                    Log.Write("Signature error: " + ex.Message);
                    return;
                }

                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                if (id != _requestId)
                    return;
                if (ErrorHandler.Failed(_view.GetCaretPos(out int nowLine, out int nowCol)) || nowLine != line || nowCol != col)
                {
                    ScheduleRefresh();
                    return;
                }
                if (result == null)
                {
                    Dismiss();
                    return;
                }

                using (Activity.OnUi("signature show"))
                {
                    bool sameCall = _result != null && _result.NameLine == result.NameLine && _result.NameColumn == result.NameColumn
                                    && _result.Signatures.Count == result.Signatures.Count;
                    _overload = sameCall ? Math.Min(_overload, result.Signatures.Count - 1) : PickOverload(result);
                    _result = result;
                    Show();
                }
            });
        }

        /// <summary>預設選第一個參數數量足夠的多載。</summary>
        private static int PickOverload(SignatureResult result)
        {
            for (int i = 0; i < result.Signatures.Count; i++)
            {
                var sig = result.Signatures[i];
                if (sig.VarArg || sig.Parameters.Count > result.ParameterIndex)
                    return i;
            }
            return 0;
        }

        private void Show()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (_result == null)
                return;

            var pt = new OlePoint[1];
            if (ErrorHandler.Failed(_view.GetPointOfLineColumn(_result.NameLine, _result.NameColumn, pt)))
                return;
            IntPtr hwnd = _view.GetWindowHandle();
            var screen = new NativeMethods.POINT { X = pt[0].x, Y = pt[0].y };
            NativeMethods.ClientToScreen(hwnd, ref screen);
            _view.GetLineHeight(out int lineHeight);

            if (_popup == null)
                _popup = new SignaturePopup();
            var owner = new OwnerWindow(NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT));
            _popup.ShowSignature(owner, _result.Signatures[_overload], _overload, _result.Signatures.Count, _result.ParameterIndex,
                new System.Drawing.Point(screen.X, screen.Y), lineHeight);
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
