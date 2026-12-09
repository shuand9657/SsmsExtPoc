using System;
using System.ComponentModel.Design;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.TextManager.Interop;
using SsmsExtPoc.Completion;
using SsmsExtPoc.Services;
using Task = System.Threading.Tasks.Task;

namespace SsmsExtPoc.Commands
{
    /// <summary>診斷用：把游標位置的補完候選與各階段耗時輸出到「SSMS Ext PoC」輸出窗格。</summary>
    internal static class CompletionSpikeCommand
    {
        private const int MaxListed = 30;

        public static void Register(AsyncPackage package, OleMenuCommandService commandService)
        {
            var id = new CommandID(PackageGuids.CmdSet, PackageIds.CompletionSpike);
            commandService.AddCommand(new MenuCommand((s, e) => Execute(package), id));
        }

        private static void Execute(AsyncPackage package)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            try
            {
                var window = SsmsConnection.GetActiveQueryWindow(package);
                if (window == null) { Log.Write("[Spike] 目前視窗不是查詢視窗。"); return; }
                if (!window.IsConnected || window.Connection == null) { Log.Write("[Spike] 查詢視窗尚未連線。"); return; }

                var view = VsShellUtilities.GetTextView(SsmsConnection.GetActiveDocumentFrame(package));
                if (view == null) { Log.Write("[Spike] 取不到 IVsTextView。"); return; }

                view.GetCaretPos(out int line, out int col);
                view.GetBuffer(out IVsTextLines buffer);
                buffer.GetLastLineIndex(out int lastLine, out int lastIndex);
                buffer.GetLineText(0, 0, lastLine, lastIndex, out string sql);

                var info = window.Connection.Copy();
                string database = CurrentDatabase.Get(window, info, out _);
                Log.Write($"[Spike] Server={info.ServerName}, Auth={info.AuthenticationType}, DB={database}, caret=({line + 1},{col + 1}), length={sql.Length}");

                _ = package.JoinableTaskFactory.RunAsync(async () =>
                {
                    string report;
                    try
                    {
                        var r = await Task.Run(() => CompletionEngine.Instance.FindCompletions(info, database, sql, line + 1, col + 1, null));
                        var sb = new StringBuilder();
                        sb.AppendLine($"[Spike] provider {(r.ProviderCached ? "cached" : "created")} {r.ProviderMs} ms, parse+bind {r.BindMs} ms, find {r.FindMs} ms");
                        sb.AppendLine($"[Spike] 候選數：{r.Declarations.Count}（列前 {MaxListed} 筆）");
                        foreach (var d in r.Declarations.Take(MaxListed))
                            sb.AppendLine($"    {d.Title}  [{d.Type}]");
                        report = sb.ToString().TrimEnd();
                    }
                    catch (Exception ex)
                    {
                        report = "[Spike] 失敗：" + ex;
                    }
                    await package.JoinableTaskFactory.SwitchToMainThreadAsync();
                    Log.Write(report);
                });
            }
            catch (Exception ex)
            {
                Log.Write("[Spike] 失敗：" + ex);
            }
        }
    }
}
