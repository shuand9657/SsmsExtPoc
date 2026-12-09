using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.SqlServer.Management.UI.VSIntegration.ObjectExplorer;
using Microsoft.VisualStudio.Shell;

namespace SsmsExtPoc.ObjectExplorer
{
    /// <summary>
    /// 物件總管右鍵選單（Redgate SharedSSMS.2018 的做法）：
    /// 由全域 service provider 取得 IObjectExplorerService，以反射取其 Tree（TreeView）並監聽 AfterSelect，
    /// 再於選取節點的 menu handler（HierarchyObject）動態加入項目。
    /// 使用 SSMS 內部 API，SSMS 版本升級時需重新驗證。
    /// </summary>
    internal sealed class ObjectExplorerExtender
    {
        private static readonly HashSet<string> TargetUrnPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Server/Database",
            "Server/Database/Table",
            "Server/Database/View",
            "Server/Database/StoredProcedure",
        };

        private readonly HashSet<HierarchyObject> _extendedMenus = new HashSet<HierarchyObject>();
        private IObjectExplorerService _objectExplorer;
        private TreeView _tree;

        public void TryAttach()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (_tree != null)
                return;

            try
            {
                _objectExplorer = _objectExplorer ?? Package.GetGlobalService(typeof(IObjectExplorerService)) as IObjectExplorerService;
                if (_objectExplorer == null)
                    return;

                var treeProp = _objectExplorer.GetType().GetProperty("Tree", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                _tree = treeProp?.GetValue(_objectExplorer) as TreeView;
                if (_tree == null)
                {
                    Log.Write($"Object Explorer Tree not found on {_objectExplorer.GetType().FullName}.");
                    return;
                }

                _tree.AfterSelect += OnAfterSelect;
                Log.Write("Object Explorer extender attached.");
            }
            catch (Exception ex)
            {
                Log.Write("Object Explorer attach failed: " + ex);
            }
        }

        private void OnAfterSelect(object sender, TreeViewEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                _objectExplorer.GetSelectedNodes(out int count, out INodeInformation[] nodes);
                if (count != 1 || nodes == null || nodes.Length == 0)
                    return;

                var node = nodes[0];
                if (!TargetUrnPaths.Contains(node.UrnPath))
                    return;

                if (node.GetService(typeof(IMenuHandler)) is HierarchyObject menu && _extendedMenus.Add(menu))
                {
                    menu.AddChild(string.Empty, new NodeInfoMenuItem());
                    Log.Write($"Context menu added for {node.UrnPath}");
                }
            }
            catch (Exception ex)
            {
                Log.Write("AfterSelect error: " + ex);
            }
        }
    }
}
