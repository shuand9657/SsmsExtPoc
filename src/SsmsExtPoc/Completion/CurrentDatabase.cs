using System;
using System.Data;
using System.Reflection;
using Microsoft.SqlServer.Management.Smo.RegSvrEnum;

namespace SsmsExtPoc.Completion
{
    /// <summary>
    /// 取得查詢視窗目前使用的資料庫：讀 SSMS 內部 ScriptAndResultsEditorControl.m_connection 的 Database
    /// （USE 與上方下拉選單都會更新）。讀不到時退回連線時的 DATABASE。
    /// </summary>
    internal static class CurrentDatabase
    {
        private const string FieldName = "m_connection";
        private static FieldInfo _field;
        private static bool _resolved;

        public static string Get(object queryWindow, UIConnectionInfo info, out bool fromLiveConnection)
        {
            fromLiveConnection = false;
            try
            {
                var field = GetField(queryWindow.GetType());
                if (field?.GetValue(queryWindow) is IDbConnection conn && conn.State == ConnectionState.Open && !string.IsNullOrEmpty(conn.Database))
                {
                    fromLiveConnection = true;
                    return conn.Database;
                }
            }
            catch (Exception ex)
            {
                Log.Write("Read current database failed: " + ex.Message);
            }
            return CompletionEngine.GetDatabase(info);
        }

        private static FieldInfo GetField(Type type)
        {
            if (_resolved)
                return _field;
            for (var t = type; t != null && _field == null; t = t.BaseType)
                _field = t.GetField(FieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            _resolved = true;
            Log.Write(_field != null
                ? $"Current database source: {_field.DeclaringType.Name}.{FieldName}"
                : $"Field {FieldName} not found on {type.FullName}; using connection-time DATABASE.");
            return _field;
        }
    }
}
