using System;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace SsmsExtPoc
{
    /// <summary>寫到 SSMS「輸出」視窗的「SSMS Ext PoC」窗格，方便除錯。</summary>
    internal static class Log
    {
        private static readonly Guid PaneGuid = new Guid("5c386514-1388-4361-9d54-d88e9ba97e04");
        private static IVsOutputWindowPane _pane;

        public static void Initialize(IServiceProvider serviceProvider)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!(serviceProvider.GetService(typeof(SVsOutputWindow)) is IVsOutputWindow output))
                return;

            var guid = PaneGuid;
            output.CreatePane(ref guid, "SSMS Ext PoC", 1, 1);
            if (ErrorHandler.Succeeded(output.GetPane(ref guid, out var pane)))
                _pane = pane;
        }

        public static readonly string Folder = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SsmsExtPoc", "logs");

        /// <summary>背景執行緒使用：切回 UI 執行緒再寫入。</summary>
        public static void Post(string message)
            => _ = ThreadHelper.JoinableTaskFactory.RunAsync(async () =>
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                Write(message);
            });

        public static void Write(string message)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var now = DateTime.Now;
            _pane?.OutputStringThreadSafe($"[{now:HH:mm:ss}] {message}{Environment.NewLine}");
            try
            {
                System.IO.Directory.CreateDirectory(Folder);
                System.IO.File.AppendAllText(System.IO.Path.Combine(Folder, $"{now:yyyy-MM-dd}.log"),
                    $"[{now:HH:mm:ss.fff}] {message}{Environment.NewLine}");
            }
            catch
            {
            }
        }
    }
}
