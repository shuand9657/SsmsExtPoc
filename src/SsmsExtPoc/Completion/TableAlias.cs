using System;
using System.Collections.Generic;
using System.Text;

namespace SsmsExtPoc.Completion
{
    /// <summary>
    /// 選擇資料表／檢視時自動加別名：只用在 SELECT 的 FROM、JOIN 與 FROM 子句中的逗號之後；
    /// 別名取各段（以 _ 分隔，沒有 _ 時用大小寫分段）的第一個字母小寫，同一陳述式已用過就加數字。
    /// </summary>
    internal static class TableAlias
    {
        private const int ScanLimit = 20000;

        private static readonly HashSet<string> StatementKeywords = Set("SELECT", "UPDATE", "DELETE", "INSERT", "MERGE");

        /// <summary>逗號往前找到這些字代表不在 FROM 子句。</summary>
        private static readonly HashSet<string> NotFromClause = Set(
            "SELECT", "WHERE", "ON", "GROUP", "ORDER", "HAVING", "SET", "VALUES", "INTO", "BY", "UPDATE", "DELETE", "INSERT", "MERGE", "USING");

        /// <summary>資料表名稱後面接這些字時還沒有別名。</summary>
        private static readonly HashSet<string> AfterTableKeywords = Set(
            "WHERE", "JOIN", "INNER", "LEFT", "RIGHT", "FULL", "CROSS", "OUTER", "ON", "GROUP", "ORDER", "HAVING",
            "UNION", "EXCEPT", "INTERSECT", "OPTION", "FOR", "GO", "SELECT", "INSERT", "UPDATE", "DELETE", "WITH",
            "PIVOT", "UNPIVOT", "WINDOW", "DECLARE", "SET", "EXEC", "EXECUTE", "IF", "BEGIN", "END", "RETURN", "PRINT", "USE");

        private static readonly HashSet<string> Reserved = Set(
            "ADD", "ALL", "AND", "ANY", "AS", "ASC", "AT", "BY", "DB", "DESC", "END", "FOR", "GO", "IF", "IN", "IS", "KEY",
            "NOT", "OF", "ON", "OR", "SET", "TO", "TOP", "USE", "ELSE", "EXEC", "FROM", "FULL", "INTO", "JOIN", "LEFT", "NULL",
            "OPEN", "OVER", "PROC", "READ", "RULE", "SOME", "THEN", "TRAN", "USER", "VIEW", "WHEN", "WITH", "DROP", "FILE");

        /// <param name="before">緩衝區開頭到名稱起點的文字</param>
        /// <param name="after">游標之後到緩衝區結尾的文字</param>
        /// <returns>要加的別名；不適用時回傳 null。</returns>
        public static string Suggest(string before, string after, string tableName)
        {
            if (string.IsNullOrEmpty(tableName))
                return null;
            if (before.Length > ScanLimit)
                before = before.Substring(before.Length - ScanLimit);
            if (after.Length > ScanLimit)
                after = after.Substring(0, ScanLimit);

            string masked = Mask(before + after);
            string mb = masked.Substring(0, before.Length);
            string ma = masked.Substring(before.Length);

            if (HasAliasAlready(ma))
                return null;

            int pos = SkipQualifier(mb, mb.Length);
            pos = SkipSpaces(mb, pos);
            if (pos == 0)
                return null;

            int clauseStart;
            if (mb[pos - 1] == ',')
            {
                clauseStart = FindFromBeforeComma(mb, pos - 1);
                if (clauseStart < 0)
                    return null;
            }
            else
            {
                string word = WordBefore(mb, pos, out clauseStart);
                if (!Is(word, "FROM") && !Is(word, "JOIN"))
                    return null;
            }

            int selectPos = FindGoverningSelect(mb, clauseStart);
            if (selectPos < 0)
                return null;

            var used = CollectWords(mb.Substring(selectPos) + " " + UntilBatchEnd(ma));
            return Pick(BaseAlias(tableName), used);
        }

        private static bool HasAliasAlready(string after)
        {
            if (after.Length > 0 && SqlText.IsIdentifierChar(after[0]))
                return true;
            int i = SkipSpacesForward(after, 0);
            if (i < after.Length && after[i] == '.')
                return true;
            int start = i;
            while (i < after.Length && SqlText.IsIdentifierChar(after[i]))
                i++;
            if (i == start)
                return i < after.Length && after[i] == '[';
            return !AfterTableKeywords.Contains(after.Substring(start, i - start));
        }

        /// <summary>略過名稱前面的「schema.」「db.schema.」。</summary>
        private static int SkipQualifier(string s, int pos)
        {
            while (pos > 0 && s[pos - 1] == '.')
            {
                pos--;
                if (pos > 0 && s[pos - 1] == ']')
                {
                    int open = s.LastIndexOf('[', pos - 1);
                    if (open < 0)
                        return pos;
                    pos = open;
                }
                else
                {
                    while (pos > 0 && SqlText.IsIdentifierChar(s[pos - 1]))
                        pos--;
                }
            }
            return pos;
        }

        /// <summary>逗號往前（同一層括號）找到 FROM 才算 FROM 子句；回傳 FROM 的位置。</summary>
        private static int FindFromBeforeComma(string s, int pos)
        {
            int depth = 0;
            while (pos > 0)
            {
                char c = s[pos - 1];
                if (c == ')') { depth++; pos--; continue; }
                if (c == '(') { if (depth == 0) return -1; depth--; pos--; continue; }
                if (SqlText.IsIdentifierChar(c))
                {
                    string word = WordBefore(s, pos, out int start);
                    if (depth == 0)
                    {
                        if (Is(word, "FROM"))
                            return start;
                        if (NotFromClause.Contains(word))
                            return -1;
                    }
                    pos = start;
                    continue;
                }
                pos--;
            }
            return -1;
        }

        /// <summary>往前（同一層括號）找第一個陳述式關鍵字，必須是 SELECT；回傳其位置。</summary>
        private static int FindGoverningSelect(string s, int pos)
        {
            int depth = 0;
            while (pos > 0)
            {
                char c = s[pos - 1];
                if (c == ')') { depth++; pos--; continue; }
                if (c == '(') { if (depth == 0) return -1; depth--; pos--; continue; }
                if (SqlText.IsIdentifierChar(c))
                {
                    string word = WordBefore(s, pos, out int start);
                    if (depth == 0 && StatementKeywords.Contains(word))
                        return Is(word, "SELECT") ? start : -1;
                    pos = start;
                    continue;
                }
                pos--;
            }
            return -1;
        }

        private static string BaseAlias(string name)
        {
            name = name.Trim('[', ']', '#', '@');
            var parts = name.Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
            var sb = new StringBuilder();
            if (parts.Length > 1)
            {
                foreach (var p in parts)
                    sb.Append(p[0]);
            }
            else if (name.Length > 0)
            {
                sb.Append(name[0]);
                for (int i = 1; i < name.Length; i++)
                {
                    if (char.IsUpper(name[i]) && char.IsLower(name[i - 1]))
                        sb.Append(name[i]);
                }
            }

            var alias = new StringBuilder();
            foreach (char c in sb.ToString().ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(c))
                    alias.Append(c);
            }
            if (alias.Length == 0 || char.IsDigit(alias[0]))
                alias.Insert(0, 't');
            return alias.ToString();
        }

        private static string Pick(string baseAlias, HashSet<string> used)
        {
            if (!used.Contains(baseAlias) && !Reserved.Contains(baseAlias))
                return baseAlias;
            for (int n = 2; ; n++)
            {
                string candidate = baseAlias + n;
                if (!used.Contains(candidate))
                    return candidate;
            }
        }

        private static string UntilBatchEnd(string after)
        {
            int i = 0;
            while (i < after.Length)
            {
                int lineEnd = after.IndexOf('\n', i);
                if (lineEnd < 0)
                    lineEnd = after.Length;
                if (i > 0 && Is(after.Substring(i, lineEnd - i).Trim(), "GO"))
                    return after.Substring(0, i);
                i = lineEnd + 1;
            }
            return after;
        }

        /// <summary>陳述式中出現的字；只當「xx.」前置用的不算（例：先寫好 SELECT sd.x 再選資料表，應該給 sd）。</summary>
        private static HashSet<string> CollectWords(string s)
        {
            var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int i = 0;
            while (i < s.Length)
            {
                if (!SqlText.IsIdentifierChar(s[i])) { i++; continue; }
                int start = i;
                while (i < s.Length && SqlText.IsIdentifierChar(s[i]))
                    i++;
                if (i < s.Length && s[i] == '.')
                    continue;
                words.Add(s.Substring(start, i - start));
            }
            return words;
        }

        private static string WordBefore(string s, int pos, out int start)
        {
            start = pos;
            while (start > 0 && SqlText.IsIdentifierChar(s[start - 1]))
                start--;
            return s.Substring(start, pos - start);
        }

        private static int SkipSpaces(string s, int pos)
        {
            while (pos > 0 && char.IsWhiteSpace(s[pos - 1]))
                pos--;
            return pos;
        }

        private static int SkipSpacesForward(string s, int pos)
        {
            while (pos < s.Length && char.IsWhiteSpace(s[pos]))
                pos++;
            return pos;
        }

        /// <summary>字串與註解的內容換成空白（保留換行），避免裡面的字被當成關鍵字。</summary>
        private static string Mask(string s)
        {
            var c = s.ToCharArray();
            int i = 0;
            while (i < c.Length)
            {
                char next = i + 1 < c.Length ? c[i + 1] : '\0';
                if (c[i] == '-' && next == '-')
                {
                    while (i < c.Length && c[i] != '\n')
                        c[i++] = ' ';
                }
                else if (c[i] == '/' && next == '*')
                {
                    int depth = 0;
                    while (i < c.Length)
                    {
                        char n = i + 1 < c.Length ? c[i + 1] : '\0';
                        if (c[i] == '/' && n == '*') { depth++; Blank(c, i, 2); i += 2; }
                        else if (c[i] == '*' && n == '/') { depth--; Blank(c, i, 2); i += 2; if (depth == 0) break; }
                        else { Blank(c, i, 1); i++; }
                    }
                }
                else if (c[i] == '\'')
                {
                    c[i++] = ' ';
                    while (i < c.Length)
                    {
                        if (c[i] == '\'')
                        {
                            if (i + 1 < c.Length && c[i + 1] == '\'') { c[i] = c[i + 1] = ' '; i += 2; continue; }
                            c[i++] = ' ';
                            break;
                        }
                        Blank(c, i, 1);
                        i++;
                    }
                }
                else
                {
                    i++;
                }
            }
            return new string(c);
        }

        private static void Blank(char[] c, int i, int count)
        {
            for (int k = i; k < i + count && k < c.Length; k++)
            {
                if (c[k] != '\r' && c[k] != '\n')
                    c[k] = ' ';
            }
        }

        private static bool Is(string word, string keyword) => string.Equals(word, keyword, StringComparison.OrdinalIgnoreCase);

        private static HashSet<string> Set(params string[] words) => new HashSet<string>(words, StringComparer.OrdinalIgnoreCase);
    }
}
