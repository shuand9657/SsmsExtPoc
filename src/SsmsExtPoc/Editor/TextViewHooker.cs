using System;
using System.Collections.Generic;
using ISqlToolsWindowWithConnectionState = Microsoft.SqlServer.Management.UI.VSIntegration.ISqlToolsWindowWithConnectionState;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TextManager.Interop;
using IVsMonitorSelection = Microsoft.VisualStudio.Shell.Interop.IVsMonitorSelection;

namespace SsmsExtPoc.Editor
{
    /// <summary>
    /// 監聽文件框架切換（IVsSelectionEvents / SEID_DocumentFrame），取得 IVsTextView 後以 AddCommandFilter 插入命令鏈。
    /// </summary>
    internal sealed class TextViewHooker : IVsSelectionEvents
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly Dictionary<IVsTextView, EditorCommandFilter> _filters = new Dictionary<IVsTextView, EditorCommandFilter>();
        private IVsMonitorSelection _monitor;
        private uint _cookie;

        public TextViewHooker(IServiceProvider serviceProvider)
        {
            _serviceProvider = serviceProvider;
        }

        public void Start()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            _monitor = _serviceProvider.GetService(typeof(SVsShellMonitorSelection)) as IVsMonitorSelection;
            if (_monitor == null)
            {
                Log.Write("IVsMonitorSelection unavailable.");
                return;
            }
            _monitor.AdviseSelectionEvents(this, out _cookie);

            if (ErrorHandler.Succeeded(_monitor.GetCurrentElementValue((uint)VSConstants.VSSELELEMID.SEID_DocumentFrame, out object current)))
                Hook(current as IVsWindowFrame);
        }

        public int OnElementValueChanged(uint elementid, object varValueOld, object varValueNew)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (elementid == (uint)VSConstants.VSSELELEMID.SEID_DocumentFrame)
            {
                try
                {
                    DismissAll();
                    Hook(varValueNew as IVsWindowFrame);
                }
                catch (Exception ex)
                {
                    Log.Write("Hook error: " + ex);
                }
            }
            return VSConstants.S_OK;
        }

        public int OnSelectionChanged(IVsHierarchy pHierOld, uint itemidOld, IVsMultiItemSelect pMISOld, ISelectionContainer pSCOld,
            IVsHierarchy pHierNew, uint itemidNew, IVsMultiItemSelect pMISNew, ISelectionContainer pSCNew) => VSConstants.S_OK;

        public int OnCmdUIContextChanged(uint dwCmdUICookie, int fActive) => VSConstants.S_OK;

        public void DismissAll()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            foreach (var filter in _filters.Values)
                filter.DismissCompletion();
        }

        private void Hook(IVsWindowFrame frame)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (frame == null)
                return;

            frame.GetProperty((int)__VSFPROPID.VSFPROPID_DocView, out object docView);
            var view = VsShellUtilities.GetTextView(frame);
            if (view == null)
            {
                Log.Write($"No IVsTextView for frame (DocView = {docView?.GetType().FullName ?? "null"}).");
                return;
            }
            if (_filters.ContainsKey(view))
                return;

            var queryWindow = docView as ISqlToolsWindowWithConnectionState;
            var filter = new EditorCommandFilter(view, queryWindow);
            if (ErrorHandler.Succeeded(view.AddCommandFilter(filter, out var next)))
            {
                filter.Next = next;
                _filters[view] = filter;
                Log.Write($"Command filter attached (views: {_filters.Count}, query window: {queryWindow != null}).");
            }
            else
            {
                filter.Dispose();
                Log.Write("AddCommandFilter failed.");
            }
        }
    }
}
