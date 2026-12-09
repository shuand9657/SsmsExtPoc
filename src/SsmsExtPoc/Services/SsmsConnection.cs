using System;
using Microsoft.SqlServer.Management.Smo.RegSvrEnum;
using Microsoft.SqlServer.Management.UI.VSIntegration;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using IVsMonitorSelection = Microsoft.VisualStudio.Shell.Interop.IVsMonitorSelection;

namespace SsmsExtPoc.Services
{
    internal sealed class ConnectionSnapshot
    {
        public bool IsConnected { get; set; }
        public string Server { get; set; }
        public string Database { get; set; }
        public string User { get; set; }
        public string Authentication { get; set; }
    }

    internal static class SsmsConnection
    {
        /// <summary>
        /// Redgate SharedSSMS 的做法：目前文件框架 → VSFPROPID_DocView → ISqlToolsWindowWithConnectionState。
        /// SSMS 19 不會初始化 ServiceCache 的 serviceProvider，所以不能用 ServiceCache.ScriptFactory。
        /// </summary>
        public static IVsWindowFrame GetActiveDocumentFrame(IServiceProvider serviceProvider)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (!(serviceProvider.GetService(typeof(SVsShellMonitorSelection)) is IVsMonitorSelection monitor))
                return null;
            if (ErrorHandler.Failed(monitor.GetCurrentElementValue((uint)VSConstants.VSSELELEMID.SEID_DocumentFrame, out object value)))
                return null;
            return value as IVsWindowFrame;
        }

        public static ISqlToolsWindowWithConnectionState GetActiveQueryWindow(IServiceProvider serviceProvider)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var frame = GetActiveDocumentFrame(serviceProvider);
            if (frame == null || ErrorHandler.Failed(frame.GetProperty((int)__VSFPROPID.VSFPROPID_DocView, out object docView)))
                return null;

            return docView as ISqlToolsWindowWithConnectionState;
        }

        public static ConnectionSnapshot GetActiveWindowConnection(IServiceProvider serviceProvider)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var window = GetActiveQueryWindow(serviceProvider);
            if (window == null)
                return null;

            UIConnectionInfo info = window.Connection;
            if (info == null)
                return new ConnectionSnapshot { IsConnected = false };

            return new ConnectionSnapshot
            {
                IsConnected = window.IsConnected,
                Server = info.ServerName,
                Database = info.AdvancedOptions?["DATABASE"],
                User = info.UserName,
                Authentication = DescribeAuth(info.AuthenticationType)
            };
        }

        private static string DescribeAuth(int type)
        {
            switch (type)
            {
                case 0: return "Windows";
                case 1: return "SQL Server";
                case 2: return "Azure AD Password";
                case 3: return "Azure AD Integrated";
                default: return $"其他 ({type})";
            }
        }
    }
}
