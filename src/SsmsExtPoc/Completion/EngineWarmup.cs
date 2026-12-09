using System;
using Microsoft.VisualStudio.Shell;
using SsmsExtPoc.Settings;
using ISqlToolsWindowWithConnectionState = Microsoft.SqlServer.Management.UI.VSIntegration.ISqlToolsWindowWithConnectionState;
using Task = System.Threading.Tasks.Task;

namespace SsmsExtPoc.Completion
{
    /// <summary>查詢視窗開啟或取得焦點時，背景預載目前伺服器＋資料庫的資料表清單與 MS_Description。</summary>
    internal static class EngineWarmup
    {
        public static void Request(ISqlToolsWindowWithConnectionState window)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!PocSettings.CompletionEnabled || window == null || !window.IsConnected || window.Connection == null)
                return;

            var info = window.Connection.Copy();
            string database = CurrentDatabase.Get(window, info, out _);
            if (!CompletionEngine.Instance.TryBeginWarmup(info, database))
                return;

            _ = ThreadHelper.JoinableTaskFactory.RunAsync(async () =>
            {
                string message;
                try
                {
                    var r = await Task.Run(() => CompletionEngine.Instance.Warmup(info, database));
                    message = $"Warm-up {info.ServerName}/{database}: provider {(r.ProviderCached ? "cached" : "created")} {r.ProviderMs} ms, "
                        + $"{r.Objects} objects {r.ObjectsMs} ms, {r.Descriptions} MS_Description {r.DescriptionsMs} ms.";
                }
                catch (Exception ex)
                {
                    CompletionEngine.Instance.CancelWarmup(info, database);
                    message = $"Warm-up {info.ServerName}/{database} failed: {ex.Message}";
                }
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                Log.Write(message);
            });
        }
    }
}
