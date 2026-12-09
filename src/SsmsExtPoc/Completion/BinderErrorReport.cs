using System;
using System.IO;
using System.Text;
using Microsoft.SqlServer.Management.SqlParser.Parser;

namespace SsmsExtPoc.Completion
{
    /// <summary>繫結錯誤的診斷與退路：把錯誤與當時的 SQL 寫到 log 資料夾，並提供「只留游標所在陳述式」的文字。</summary>
    internal static class BinderErrorReport
    {
        private static readonly TimeSpan Throttle = TimeSpan.FromMinutes(5);
        private static string _lastKey;
        private static DateTime _lastTime;

        /// <summary>同一種錯誤＋處理結果 5 分鐘內只記一次，避免每次按鍵都寫檔。</summary>
        public static void Write(Exception ex, string sql, int line, int col, string outcome)
        {
            string key = ex.Message + "|" + outcome;
            var now = DateTime.Now;
            if (key == _lastKey && now - _lastTime < Throttle)
                return;
            _lastKey = key;
            _lastTime = now;

            string file = null;
            try
            {
                Directory.CreateDirectory(Log.Folder);
                file = Path.Combine(Log.Folder, $"binder-error-{now:yyyyMMdd-HHmmss}.txt");
                var text = new StringBuilder()
                    .AppendLine($"Outcome: {outcome}")
                    .AppendLine($"Caret: line {line}, column {col}")
                    .AppendLine()
                    .AppendLine(ex.ToString())
                    .AppendLine()
                    .AppendLine("----- SQL -----")
                    .Append(sql)
                    .ToString();
                File.WriteAllText(file, text, Encoding.UTF8);
            }
            catch
            {
                file = null;
            }

            Log.Post($"Binder error ({outcome}): {ex.Message}" + (file == null ? string.Empty : $" Details: {file}"));
        }

        /// <summary>
        /// 只保留游標所在陳述式（到下一個陳述式開頭為止，包含後面還沒打完的文字），其餘字元換成空白、保留換行，
        /// 讓行列位置不變。找不到陳述式時回傳 null。
        /// </summary>
        public static string IsolateStatement(ParseResult parse, string sql, int line, int col)
        {
            if (parse?.Script == null)
                return null;

            int caret = SqlText.OffsetOf(sql, line, col);
            int start = -1, end = sql.Length;
            foreach (var batch in parse.Script.Batches)
            {
                foreach (var statement in batch.Statements)
                {
                    int s = statement.StartLocation.Offset;
                    if (s <= caret)
                        start = s;
                    else if (start >= 0)
                    {
                        end = Math.Min(end, s);
                        break;
                    }
                }
                if (end < sql.Length)
                    break;
            }
            if (start < 0)
                return null;

            var chars = sql.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if ((i < start || i >= end) && chars[i] != '\r' && chars[i] != '\n')
                    chars[i] = ' ';
            }
            return new string(chars);
        }
    }
}
