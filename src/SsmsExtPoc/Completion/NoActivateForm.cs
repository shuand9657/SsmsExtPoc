using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SsmsExtPoc.Completion
{
    /// <summary>不搶焦點的無框浮動視窗；按鍵仍由編輯器的 Command Filter 處理。</summary>
    internal class NoActivateForm : Form
    {
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        public NoActivateForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        /// <summary>以實際視窗狀態判斷；Form.Visible 在視窗被外部隱藏（例如 F5 執行時）後可能仍為 true。</summary>
        public bool IsShown => IsHandleCreated && NativeMethods.IsWindowVisible(Handle);

        /// <summary>顯示在指定位置並置於最上層；每次重設擁有者視窗，避免被 SSMS 隱藏後不再出現。</summary>
        public void ShowNoActivate(IWin32Window owner, Rectangle bounds)
        {
            Bounds = bounds;
            if (!Visible)
                Show(owner);

            NativeMethods.SetOwner(Handle, owner.Handle);
            NativeMethods.SetWindowPos(Handle, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
        }

        public void HideIfShown()
        {
            if (Visible || IsShown)
                Hide();
        }

        private static class NativeMethods
        {
            private const int GWL_HWNDPARENT = -8;
            public const uint SWP_NOACTIVATE = 0x0010;
            public const uint SWP_SHOWWINDOW = 0x0040;

            [DllImport("user32.dll")]
            public static extern bool IsWindowVisible(IntPtr hWnd);

            [DllImport("user32.dll")]
            public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

            public static void SetOwner(IntPtr hWnd, IntPtr owner)
            {
                if (IntPtr.Size == 8)
                    SetWindowLongPtr64(hWnd, GWL_HWNDPARENT, owner);
                else
                    SetWindowLong32(hWnd, GWL_HWNDPARENT, owner.ToInt32());
            }

            [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
            private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr value);

            [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
            private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int value);
        }
    }
}
