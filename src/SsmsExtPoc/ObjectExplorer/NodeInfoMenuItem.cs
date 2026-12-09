using System;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using EnvDTE;
using Microsoft.SqlServer.Management.UI.VSIntegration.ObjectExplorer;
using Microsoft.VisualStudio.Shell;

namespace SsmsExtPoc.ObjectExplorer
{
    internal sealed class NodeInfoMenuItem : ToolsMenuItemBase
    {
        public NodeInfoMenuItem()
        {
            Text = "SSMS Ext PoC：節點資訊 / SELECT TOP 100";
        }

        public override object Clone() => new NodeInfoMenuItem();

        protected override void Invoke()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var node = Parent;
            if (node == null)
                return;

            string server = node.Connection?.ServerName;
            string info = $"Name：{node.Name}\nUrnPath：{node.UrnPath}\nServer：{server}\nContext：{node.Context}";

            string select = BuildSelectTop(node);
            if (select == null)
            {
                MessageBox.Show(info, "SSMS Ext PoC - 節點資訊", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var answer = MessageBox.Show(info + "\n\n要以此連線開新查詢並產生：\n" + select + " ?",
                "SSMS Ext PoC - 節點資訊", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer == DialogResult.Yes)
                OpenQuery(select);
        }

        private static string BuildSelectTop(INodeInformation node)
        {
            if (!node.UrnPath.EndsWith("/Table", StringComparison.OrdinalIgnoreCase) &&
                !node.UrnPath.EndsWith("/View", StringComparison.OrdinalIgnoreCase))
                return null;

            var db = Regex.Match(node.Context ?? "", @"Database\[@Name='((?:[^']|'')*)'\]");
            var schema = Regex.Match(node.Context ?? "", @"@Schema='((?:[^']|'')*)'");
            string dbPart = db.Success ? $"[{db.Groups[1].Value.Replace("''", "'")}]." : "";
            string schemaName = schema.Success ? schema.Groups[1].Value.Replace("''", "'") : "dbo";
            return $"SELECT TOP (100) * FROM {dbPart}[{schemaName}].[{node.InvariantName ?? node.Name}];";
        }

        /// <summary>透過 SSMS 的 File.NewQuery 命令：會沿用物件總管目前選取節點的連線。</summary>
        private static void OpenQuery(string sql)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                var dte = (DTE)Package.GetGlobalService(typeof(DTE));
                dte.ExecuteCommand("File.NewQuery");
                if (dte.ActiveDocument?.Object("TextDocument") is TextDocument doc)
                    doc.EndPoint.CreateEditPoint().Insert(sql);
            }
            catch (Exception ex)
            {
                Clipboard.SetText(sql);
                MessageBox.Show("開新查詢失敗，已將 SQL 複製到剪貼簿。\n" + ex.Message, "SSMS Ext PoC");
            }
        }
    }
}
