using System;
using Microsoft.VisualStudio.Settings;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Settings;

namespace SsmsExtPoc.Settings
{
    /// <summary>存在 SSMS 使用者設定存放區（UserSettings\SsmsExtPoc），重開 SSMS 仍保留。</summary>
    internal static class PocSettings
    {
        private const string Collection = "SsmsExtPoc";
        private const string CompletionEnabledKey = "CompletionEnabled";
        private const string AutoAliasKey = "AutoAlias";
        private const string NativeSavedKey = "NativeSaved";
        private const string NativeListMembersKey = "NativeAutoListMembers";
        private const string NativeListParamsKey = "NativeAutoListParams";

        private static WritableSettingsStore _store;

        public static void Initialize(IServiceProvider serviceProvider)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _store = new ShellSettingsManager(serviceProvider).GetWritableSettingsStore(SettingsScope.UserSettings);
            if (!_store.CollectionExists(Collection))
                _store.CreateCollection(Collection);
        }

        public static bool CompletionEnabled
        {
            get => _store.GetBoolean(Collection, CompletionEnabledKey, true);
            set => _store.SetBoolean(Collection, CompletionEnabledKey, value);
        }

        /// <summary>選擇資料表／檢視時自動加別名，預設開啟。</summary>
        public static bool AutoAliasEnabled
        {
            get => _store.GetBoolean(Collection, AutoAliasKey, true);
            set => _store.SetBoolean(Collection, AutoAliasKey, value);
        }

        /// <summary>原生 IntelliSense 的原始設定；有值代表目前是由 PoC 關掉的。</summary>
        public static (bool ListMembers, bool ListParams)? SavedNative
        {
            get
            {
                if (!_store.GetBoolean(Collection, NativeSavedKey, false))
                    return null;
                return (_store.GetBoolean(Collection, NativeListMembersKey, true), _store.GetBoolean(Collection, NativeListParamsKey, true));
            }
            set
            {
                if (value == null)
                {
                    _store.SetBoolean(Collection, NativeSavedKey, false);
                    return;
                }
                _store.SetBoolean(Collection, NativeListMembersKey, value.Value.ListMembers);
                _store.SetBoolean(Collection, NativeListParamsKey, value.Value.ListParams);
                _store.SetBoolean(Collection, NativeSavedKey, true);
            }
        }
    }
}
