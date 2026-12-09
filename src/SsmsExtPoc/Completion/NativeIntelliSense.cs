using System;
using EnvDTE;
using Microsoft.VisualStudio.Shell;
using SsmsExtPoc.Settings;

namespace SsmsExtPoc.Completion
{
    /// <summary>
    /// 比照 Redgate NativeIntellisenseController：以 DTE「TextEditor/SQL」的 AutoListMembers／AutoListParams 開關原生 IntelliSense。
    /// 原始值存在 PocSettings；只有使用者切回原生時才清除，所以 SSMS 當掉或關閉時的還原沒寫入成功，下次啟動仍以存下的原值為準。
    /// </summary>
    internal static class NativeIntelliSense
    {
        public static void Apply(DTE dte, bool pocEnabled)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (pocEnabled)
            {
                if (PocSettings.SavedNative == null)
                {
                    var current = Read(dte);
                    PocSettings.SavedNative = current;
                    Log.Write($"Native IntelliSense original: AutoListMembers={current.ListMembers}, AutoListParams={current.ListParams}");
                }
                Write(dte, false, false);
                Log.Write("Native IntelliSense disabled (PoC completion on).");
            }
            else
            {
                Restore(dte);
                PocSettings.SavedNative = null;
            }
        }

        /// <summary>寫回原始值，但保留存下的原值（供 SSMS 關閉時使用）。</summary>
        public static void Restore(DTE dte)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var saved = PocSettings.SavedNative;
            if (saved == null)
                return;
            Write(dte, saved.Value.ListMembers, saved.Value.ListParams);
            Log.Write($"Native IntelliSense restored: AutoListMembers={saved.Value.ListMembers}, AutoListParams={saved.Value.ListParams}");
        }

        private static (bool ListMembers, bool ListParams) Read(DTE dte)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            bool members = true, parameters = true;
            foreach (Property p in GetProperties(dte))
            {
                if (IsListMembers(p.Name)) members = Convert.ToBoolean(p.Value);
                else if (IsListParams(p.Name)) parameters = Convert.ToBoolean(p.Value);
            }
            return (members, parameters);
        }

        private static void Write(DTE dte, bool members, bool parameters)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            foreach (Property p in GetProperties(dte))
            {
                if (IsListMembers(p.Name)) p.Value = members;
                else if (IsListParams(p.Name)) p.Value = parameters;
            }
        }

        private static Properties GetProperties(DTE dte)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return dte.get_Properties("TextEditor", "SQL");
        }

        private static bool IsListMembers(string name) => name == "AutoListMembers" || name == "Auto List Members";
        private static bool IsListParams(string name) => name == "AutoListParams" || name == "Auto List Params";
    }
}
