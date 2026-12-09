using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SsmsExtPoc.Formatting
{
    internal sealed class FormatResult
    {
        public bool Success { get; set; }
        public string Text { get; set; }
        public string Error { get; set; }
    }

    /// <summary>使用 SSMS 內建的 ScriptDom 解析並重新產生 T-SQL。注意：ScriptDom 重新產生時會遺失註解。</summary>
    internal static class SqlFormatter
    {
        public static FormatResult Format(string sql)
        {
            var parser = new TSql160Parser(initialQuotedIdentifiers: true);
            TSqlFragment fragment;
            IList<ParseError> errors;
            using (var reader = new StringReader(sql))
                fragment = parser.Parse(reader, out errors);

            if (errors.Count > 0)
            {
                var msg = string.Join("\n", errors.Take(5).Select(e => $"第 {e.Line} 行，第 {e.Column} 欄：{e.Message}"));
                return new FormatResult { Success = false, Error = msg };
            }

            var generator = new Sql160ScriptGenerator(new SqlScriptGeneratorOptions
            {
                KeywordCasing = KeywordCasing.Uppercase,
                IncludeSemicolons = true,
                IndentationSize = 4,
                AlignClauseBodies = true,
                NewLineBeforeFromClause = true,
                NewLineBeforeWhereClause = true,
                NewLineBeforeJoinClause = true,
                NewLineBeforeGroupByClause = true,
                NewLineBeforeOrderByClause = true,
                MultilineSelectElementsList = true
            });
            generator.GenerateScript(fragment, out var formatted);
            return new FormatResult { Success = true, Text = formatted };
        }

        public static bool ContainsComments(string sql) => sql.Contains("--") || sql.Contains("/*");
    }
}
