using System;
using System.Collections.Generic;

namespace SsmsExtPoc.Completion
{
    internal sealed class CompletionItem
    {
        public CompletionItem(string displayText, string insertText, string kind, object source)
        {
            DisplayText = displayText;
            InsertText = insertText;
            Kind = kind;
            Source = source;
            Style = KindStyle.For(kind);
            DescriptionLoaded = source == null;
        }

        public string DisplayText { get; }
        public string InsertText { get; }
        public string Kind { get; }
        public KindStyle Style { get; }

        /// <summary>引擎的 Declaration；說明要用到時才在背景計算（計算時可能查詢資料庫）。</summary>
        public object Source { get; }

        public string Description { get; private set; }
        public bool DescriptionLoaded { get; private set; }

        public void SetDescription(string description)
        {
            Description = description;
            DescriptionLoaded = true;
        }

        public override string ToString() => DisplayText;
    }

    internal static class Snippets
    {
        public const string Kind = "Snippet";

        public static readonly IReadOnlyDictionary<string, string> All = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ssf"] = "SELECT * FROM ",
            ["st100"] = "SELECT TOP (100) * FROM ",
            ["scf"] = "SELECT COUNT(*) FROM ",
            ["bt"] = "BEGIN TRAN;\r\n\r\n-- ROLLBACK;\r\n-- COMMIT;",
        };
    }

    internal static class SqlText
    {
        /// <summary>T-SQL 識別字字元；避免 sys_bt 這類名稱被誤判為 snippet「bt」。</summary>
        public static bool IsIdentifierChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '@' || c == '#' || c == '$';

        public static int FindWordStart(string lineBeforeCaret)
        {
            int start = lineBeforeCaret.Length;
            while (start > 0 && IsIdentifierChar(lineBeforeCaret[start - 1]))
                start--;
            return start;
        }

        /// <summary>1-based 行列轉成字元位置（0-based）。</summary>
        public static int OffsetOf(string sql, int line, int col)
        {
            int offset = 0;
            for (int l = 1; l < line && offset < sql.Length; l++)
            {
                int next = sql.IndexOf('\n', offset);
                if (next < 0)
                    return sql.Length;
                offset = next + 1;
            }
            return Math.Min(sql.Length, offset + col - 1);
        }

        /// <summary>名稱不是一般識別字時加上中括號。</summary>
        public static string QuoteIfNeeded(string name)
        {
            if (string.IsNullOrEmpty(name) || name.StartsWith("[", StringComparison.Ordinal))
                return name;
            bool regular = char.IsLetter(name[0]) || name[0] == '_' || name[0] == '@' || name[0] == '#';
            for (int i = 1; regular && i < name.Length; i++)
                regular = IsIdentifierChar(name[i]);
            return regular ? name : "[" + name.Replace("]", "]]") + "]";
        }

        /// <summary>掃描游標前的文字，判斷游標是否位於字串或註解中。</summary>
        public static bool IsInStringOrComment(string textBeforeCaret)
        {
            bool inString = false, inLineComment = false;
            int blockDepth = 0;
            string s = textBeforeCaret;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                char next = i + 1 < s.Length ? s[i + 1] : '\0';
                if (inLineComment)
                {
                    if (c == '\n') inLineComment = false;
                }
                else if (blockDepth > 0)
                {
                    if (c == '*' && next == '/') { blockDepth--; i++; }
                    else if (c == '/' && next == '*') { blockDepth++; i++; }
                }
                else if (inString)
                {
                    if (c == '\'')
                    {
                        if (next == '\'') i++;
                        else inString = false;
                    }
                }
                else if (c == '\'') inString = true;
                else if (c == '-' && next == '-') { inLineComment = true; i++; }
                else if (c == '/' && next == '*') { blockDepth = 1; i++; }
            }
            return inString || inLineComment || blockDepth > 0;
        }
    }
}
