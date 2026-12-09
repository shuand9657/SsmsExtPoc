using System;
using System.ComponentModel.Design;
using EnvDTE;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using SsmsExtPoc.Formatting;

namespace SsmsExtPoc.Commands
{
    internal static class FormatSqlCommand
    {
        public static void Register(SsmsExtPocPackage package, OleMenuCommandService commandService)
        {
            var id = new CommandID(PackageGuids.CmdSet, PackageIds.FormatSql);
            var cmd = new OleMenuCommand((s, e) => Execute(package), id);
            cmd.BeforeQueryStatus += (s, e) =>
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                ((OleMenuCommand)s).Visible = ((OleMenuCommand)s).Enabled = GetTextDocument(package) != null;
            };
            commandService.AddCommand(cmd);
        }

        private static TextDocument GetTextDocument(SsmsExtPocPackage package)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                return package.Dte?.ActiveDocument?.Object("TextDocument") as TextDocument;
            }
            catch
            {
                return null;
            }
        }

        private static void Execute(SsmsExtPocPackage package)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var doc = GetTextDocument(package);
            if (doc == null)
                return;

            var selection = doc.Selection;
            bool useSelection = !selection.IsEmpty;
            string sql = useSelection ? selection.Text : doc.StartPoint.CreateEditPoint().GetText(doc.EndPoint);
            if (string.IsNullOrWhiteSpace(sql))
                return;

            if (SqlFormatter.ContainsComments(sql) &&
                Ask(package, "這段 SQL 含有註解，ScriptDom 格式化後註解會遺失，要繼續嗎？") != 6 /* IDYES */)
                return;

            var result = SqlFormatter.Format(sql);
            if (!result.Success)
            {
                VsShellUtilities.ShowMessageBox(package, result.Error, "SSMS Ext PoC - 語法錯誤",
                    OLEMSGICON.OLEMSGICON_WARNING, OLEMSGBUTTON.OLEMSGBUTTON_OK, OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
                return;
            }

            var undo = package.Dte.UndoContext;
            bool openedUndo = !undo.IsOpen;
            if (openedUndo)
                undo.Open("Format SQL");
            try
            {
                if (useSelection)
                    selection.Insert(result.Text, (int)vsInsertFlags.vsInsertFlagsContainNewText);
                else
                    doc.StartPoint.CreateEditPoint().ReplaceText(doc.EndPoint, result.Text, (int)vsEPReplaceTextOptions.vsEPReplaceTextKeepMarkers);
            }
            catch (Exception ex)
            {
                Log.Write("Format failed: " + ex);
            }
            finally
            {
                if (openedUndo)
                    undo.Close();
            }
        }

        private static int Ask(IServiceProvider sp, string message) =>
            VsShellUtilities.ShowMessageBox(sp, message, "SSMS Ext PoC",
                OLEMSGICON.OLEMSGICON_QUERY, OLEMSGBUTTON.OLEMSGBUTTON_YESNO, OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_SECOND);
    }
}
