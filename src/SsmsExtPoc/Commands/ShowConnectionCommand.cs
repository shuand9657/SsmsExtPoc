using System;
using System.ComponentModel.Design;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using SsmsExtPoc.Services;

namespace SsmsExtPoc.Commands
{
    internal static class ShowConnectionCommand
    {
        public static void Register(AsyncPackage package, OleMenuCommandService commandService)
        {
            var id = new CommandID(PackageGuids.CmdSet, PackageIds.ShowConnection);
            commandService.AddCommand(new MenuCommand((s, e) => Execute(package), id));
        }

        private static void Execute(AsyncPackage package)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            string message;
            try
            {
                var conn = SsmsConnection.GetActiveWindowConnection(package);
                if (conn == null)
                    message = "目前作用中的文件不是查詢視窗。";
                else if (conn.Server == null)
                    message = "查詢視窗尚未連線。";
                else
                    message = $"Server：{conn.Server}\nDatabase：{conn.Database}\nUser：{conn.User}\n驗證：{conn.Authentication}\n已連線：{(conn.IsConnected ? "是" : "否")}";
            }
            catch (Exception ex)
            {
                message = "取得連線失敗：" + ex.Message;
                Log.Write(ex.ToString());
            }

            VsShellUtilities.ShowMessageBox(package, message, "SSMS Ext PoC - 目前連線",
                OLEMSGICON.OLEMSGICON_INFO, OLEMSGBUTTON.OLEMSGBUTTON_OK, OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
        }
    }
}
