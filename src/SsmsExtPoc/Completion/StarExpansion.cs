using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.SqlServer.Management.SqlParser.Metadata;
using Microsoft.SqlServer.Management.SqlParser.Parser;
using Microsoft.SqlServer.Management.SqlParser.SqlCodeDom;

namespace SsmsExtPoc.Completion
{
    internal sealed class StarExpansionResult
    {
        /// <summary>0-based；要取代的範圍是 Start 到游標。</summary>
        public int StartLine, StartColumn;
        public List<string> Columns;
        /// <summary>不能展開的原因；可展開時為 null。</summary>
        public string Reason;
    }

    /// <summary>
    /// SELECT 清單中的 * 或 別名.*：依同一個 SELECT 的 FROM 取出各資料表欄位（照定義順序）。
    /// 多個資料表時欄位前加別名（沒有別名用資料表名稱）。
    /// </summary>
    internal static class StarExpansion
    {
        /// <param name="line">1-based，游標所在行</param>
        /// <param name="col">1-based，游標所在欄，必須緊接在 * 之後</param>
        public static StarExpansionResult Build(ParseResult parse, int line, int col)
        {
            var star = FindStar(parse.Script, line, col);
            if (star == null)
                return null;

            var query = Ancestor<SqlQuerySpecification>(star);
            if (query?.FromClause == null)
                return Fail("no FROM clause");

            var tables = new List<SqlTableExpression>();
            CollectTables(query.FromClause, tables);
            if (tables.Count == 0)
                return Fail("no tables in FROM clause");

            bool prefix = tables.Count > 1;
            string qualifier = star.Qualifier?.ObjectName?.Value;
            var selected = qualifier == null
                ? tables
                : tables.Where(t => string.Equals(Name(t, false), qualifier, StringComparison.OrdinalIgnoreCase)).ToList();
            if (selected.Count == 0)
                return Fail($"table {qualifier} not found in FROM clause");

            var columns = new List<string>();
            foreach (var table in selected)
            {
                ITabular bound = null;
                try
                {
                    bound = table.BoundTable;
                }
                catch
                {
                }
                if (bound == null)
                    return Fail($"table {table.Sql} could not be resolved");

                string head = prefix ? Name(table, true) + "." : string.Empty;
                foreach (IColumn c in bound.Columns)
                    columns.Add(head + QuoteColumn(c.Name));
            }
            if (columns.Count == 0)
                return Fail("no columns");

            return new StarExpansionResult
            {
                StartLine = star.StartLocation.LineNumber - 1,
                StartColumn = star.StartLocation.ColumnNumber - 1,
                Columns = columns,
            };
        }

        private static SqlSelectStarExpression FindStar(SqlCodeObject node, int line, int col)
        {
            if (node is SqlSelectStarExpression star && star.EndLocation.LineNumber == line && star.EndLocation.ColumnNumber == col)
                return star;
            foreach (var child in node.Children)
            {
                var found = FindStar(child, line, col);
                if (found != null)
                    return found;
            }
            return null;
        }

        internal static T Ancestor<T>(SqlCodeObject node) where T : SqlCodeObject
        {
            for (var p = node.Parent; p != null; p = p.Parent)
            {
                if (p is T match)
                    return match;
            }
            return null;
        }

        /// <summary>JOIN 往下找；碰到資料表、子查詢、函數等來源就停（不進子查詢內部）。</summary>
        internal static void CollectTables(SqlCodeObject node, List<SqlTableExpression> tables)
        {
            if (node is SqlTableExpression table && !(node is SqlJoinTableExpression))
            {
                tables.Add(table);
                return;
            }
            foreach (var child in node.Children)
                CollectTables(child, tables);
        }

        /// <param name="asWritten">true：保留原本寫法（含方括號）；false：比對用的名稱</param>
        internal static string Name(SqlTableExpression table, bool asWritten)
        {
            if (table.GetType().GetProperty("Alias")?.GetValue(table) is SqlIdentifier alias)
                return asWritten ? alias.Sql : alias.Value;
            if (table is SqlTableRefExpression tableRef && tableRef.ObjectIdentifier?.ObjectName != null)
                return asWritten ? tableRef.ObjectIdentifier.ObjectName.Sql : tableRef.ObjectIdentifier.ObjectName.Value;
            return null;
        }

        internal static string QuoteColumn(string name)
            => Reserved.Contains(name) ? "[" + name + "]" : SqlText.QuoteIfNeeded(name);

        /// <summary>T-SQL 保留字（當欄位名稱必須加方括號）。</summary>
        private static readonly HashSet<string> Reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ADD", "ALL", "ALTER", "AND", "ANY", "AS", "ASC", "AUTHORIZATION", "BACKUP", "BEGIN", "BETWEEN", "BREAK", "BROWSE",
            "BULK", "BY", "CASCADE", "CASE", "CHECK", "CHECKPOINT", "CLOSE", "CLUSTERED", "COALESCE", "COLLATE", "COLUMN",
            "COMMIT", "COMPUTE", "CONSTRAINT", "CONTAINS", "CONTAINSTABLE", "CONTINUE", "CONVERT", "CREATE", "CROSS", "CURRENT",
            "CURRENT_DATE", "CURRENT_TIME", "CURRENT_TIMESTAMP", "CURRENT_USER", "CURSOR", "DATABASE", "DBCC", "DEALLOCATE",
            "DECLARE", "DEFAULT", "DELETE", "DENY", "DESC", "DISK", "DISTINCT", "DISTRIBUTED", "DOUBLE", "DROP", "DUMP", "ELSE",
            "END", "ERRLVL", "ESCAPE", "EXCEPT", "EXEC", "EXECUTE", "EXISTS", "EXIT", "EXTERNAL", "FETCH", "FILE", "FILLFACTOR",
            "FOR", "FOREIGN", "FREETEXT", "FREETEXTTABLE", "FROM", "FULL", "FUNCTION", "GOTO", "GRANT", "GROUP", "HAVING",
            "HOLDLOCK", "IDENTITY", "IDENTITY_INSERT", "IDENTITYCOL", "IF", "IN", "INDEX", "INNER", "INSERT", "INTERSECT", "INTO",
            "IS", "JOIN", "KEY", "KILL", "LEFT", "LIKE", "LINENO", "LOAD", "MERGE", "NATIONAL", "NOCHECK", "NONCLUSTERED", "NOT",
            "NULL", "NULLIF", "OF", "OFF", "OFFSETS", "ON", "OPEN", "OPENDATASOURCE", "OPENQUERY", "OPENROWSET", "OPENXML",
            "OPTION", "OR", "ORDER", "OUTER", "OVER", "PERCENT", "PIVOT", "PLAN", "PRECISION", "PRIMARY", "PRINT", "PROC",
            "PROCEDURE", "PUBLIC", "RAISERROR", "READ", "READTEXT", "RECONFIGURE", "REFERENCES", "REPLICATION", "RESTORE",
            "RESTRICT", "RETURN", "REVERT", "REVOKE", "RIGHT", "ROLLBACK", "ROWCOUNT", "ROWGUIDCOL", "RULE", "SAVE", "SCHEMA",
            "SECURITYAUDIT", "SELECT", "SEMANTICKEYPHRASETABLE", "SEMANTICSIMILARITYDETAILSTABLE", "SEMANTICSIMILARITYTABLE",
            "SESSION_USER", "SET", "SETUSER", "SHUTDOWN", "SOME", "STATISTICS", "SYSTEM_USER", "TABLE", "TABLESAMPLE",
            "TEXTSIZE", "THEN", "TO", "TOP", "TRAN", "TRANSACTION", "TRIGGER", "TRUNCATE", "TRY_CONVERT", "TSEQUAL", "UNION",
            "UNIQUE", "UNPIVOT", "UPDATE", "UPDATETEXT", "USE", "USER", "VALUES", "VARYING", "VIEW", "WAITFOR", "WHEN", "WHERE",
            "WHILE", "WITH", "WITHIN", "WRITETEXT",
        };

        private static StarExpansionResult Fail(string reason) => new StarExpansionResult { Reason = reason };
    }
}
