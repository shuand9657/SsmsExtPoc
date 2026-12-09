using System;
using System.ComponentModel.Design;
using Microsoft.VisualStudio.Shell;
using SsmsExtPoc.Completion;
using SsmsExtPoc.Editor;
using SsmsExtPoc.Settings;

namespace SsmsExtPoc.Commands
{
    internal static class CompletionCommands
    {
        public static void Register(SsmsExtPocPackage package, OleMenuCommandService commandService, TextViewHooker hooker)
        {
            var toggle = new OleMenuCommand((s, e) => Toggle(package, hooker), new CommandID(PackageGuids.CmdSet, PackageIds.ToggleCompletion));
            toggle.BeforeQueryStatus += (s, e) => toggle.Checked = PocSettings.CompletionEnabled;
            commandService.AddCommand(toggle);

            commandService.AddCommand(new MenuCommand((s, e) => Refresh(), new CommandID(PackageGuids.CmdSet, PackageIds.RefreshCompletion)));

            var alias = new OleMenuCommand((s, e) => ToggleAutoAlias(), new CommandID(PackageGuids.CmdSet, PackageIds.ToggleAutoAlias));
            alias.BeforeQueryStatus += (s, e) => alias.Checked = PocSettings.AutoAliasEnabled;
            commandService.AddCommand(alias);
        }

        private static void Toggle(SsmsExtPocPackage package, TextViewHooker hooker)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                bool enabled = !PocSettings.CompletionEnabled;
                PocSettings.CompletionEnabled = enabled;
                hooker.DismissAll();
                NativeIntelliSense.Apply((EnvDTE.DTE)package.Dte, enabled);
                Log.Write(enabled ? "PoC completion enabled." : "PoC completion disabled; using native IntelliSense.");
            }
            catch (Exception ex)
            {
                Log.Write("Toggle completion error: " + ex);
            }
        }

        private static void ToggleAutoAlias()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            bool enabled = !PocSettings.AutoAliasEnabled;
            PocSettings.AutoAliasEnabled = enabled;
            Log.Write(enabled ? "Auto table alias enabled." : "Auto table alias disabled.");
        }

        private static void Refresh()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            CompletionEngine.Instance.ClearCache();
            Log.Write("Completion metadata cache cleared; it will reload on next completion.");
        }
    }
}
