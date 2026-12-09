using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.SqlServer.Management.SqlParser.Metadata;
using Microsoft.SqlServer.Management.SqlParser.Parser;
using Microsoft.SqlServer.Management.SqlParser.SqlCodeDom;

namespace SsmsExtPoc.Completion
{
    internal sealed class JoinCondition
    {
        public string Text;
        public string Reason;
    }

    /// <summary>
    /// JOIN ... ON 之後的條件建議：ON 前面的資料表與同一個 FROM 中更早的資料表比對，
    /// 依序為外鍵、命名規則（X_ID → X.ID）、同名關聯欄位（兩表都有 X_ID，且 X 是存在的資料表）。
    /// </summary>
    internal static class JoinSuggestion
    {
        public const string Kind = "Join";

        /// <param name="line">1-based</param>
        /// <param name="col">1-based</param>
        /// <returns>游標前（略過正在打的單字）不是 ON 時回傳 null。</returns>
        public static List<JoinCondition> Build(ParseResult parse, string sql, int line, int col)
        {
            int onEnd = OnEnd(sql, SqlText.OffsetOf(sql, line, col));
            if (onEnd < 0)
                return null;

            var join = FindJoin(parse.Script, onEnd);
            if (join == null)
                return null;

            var right = new List<SqlTableExpression>();
            StarExpansion.CollectTables(join.Right, right);
            if (right.Count == 0)
                return null;
            var target = right[right.Count - 1];

            var scope = new List<SqlTableExpression>();
            StarExpansion.CollectTables((SqlCodeObject)StarExpansion.Ancestor<SqlFromClause>(join) ?? join.Left, scope);
            var earlier = scope.Where(t => t.StartLocation.Offset < target.StartLocation.Offset && !ReferenceEquals(t, target)).Reverse().ToList();

            var result = new List<JoinCondition>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var other in earlier)
            {
                foreach (var c in Conditions(target, other))
                {
                    if (seen.Add(c.Text))
                        result.Add(c);
                }
            }
            return result;
        }

        /// <summary>游標往前略過正在打的單字與空白後，若是 ON 則回傳 ON 結尾的位置，否則 -1。</summary>
        private static int OnEnd(string sql, int caret)
        {
            int i = caret;
            while (i > 0 && SqlText.IsIdentifierChar(sql[i - 1]))
                i--;
            if (i > 0 && (sql[i - 1] == '.' || sql[i - 1] == '['))
                return -1;
            while (i > 0 && char.IsWhiteSpace(sql[i - 1]))
                i--;
            if (i < 2 || string.Compare(sql, i - 2, "ON", 0, 2, StringComparison.OrdinalIgnoreCase) != 0)
                return -1;
            if (i > 2 && SqlText.IsIdentifierChar(sql[i - 3]))
                return -1;
            return i;
        }

        /// <summary>涵蓋這個 ON、且右邊資料表在 ON 之前結束的 JOIN；取最內層。</summary>
        private static SqlQualifiedJoinTableExpression FindJoin(SqlCodeObject node, int onEnd)
        {
            foreach (var child in node.Children)
            {
                var found = FindJoin(child, onEnd);
                if (found != null)
                    return found;
            }
            return node is SqlQualifiedJoinTableExpression join
                && join.StartLocation.Offset < onEnd && join.EndLocation.Offset >= onEnd
                && join.Right != null && join.Right.EndLocation.Offset <= onEnd
                ? join : null;
        }

        private static IEnumerable<JoinCondition> Conditions(SqlTableExpression target, SqlTableExpression other)
        {
            var t = Bound(target);
            var o = Bound(other);
            if (t == null || o == null)
                yield break;

            string tn = StarExpansion.Name(target, true), on = StarExpansion.Name(other, true);
            if (tn == null || on == null)
                yield break;

            var tTable = t.Unaliased as ITable;
            var oTable = o.Unaliased as ITable;

            foreach (var c in ForeignKeys(tTable, oTable, tn, on, false))
                yield return c;
            foreach (var c in ForeignKeys(oTable, tTable, on, tn, true))
                yield return c;

            foreach (var c in Naming(t, oTable, tn, on, false))
                yield return c;
            foreach (var c in Naming(o, tTable, on, tn, true))
                yield return c;

            foreach (var c in SameName(t, o, tTable ?? oTable, tn, on))
                yield return c;
        }

        /// <summary>from 的外鍵參照 to 的主鍵。</summary>
        private static IEnumerable<JoinCondition> ForeignKeys(ITable from, ITable to, string fromName, string toName, bool fromIsOther)
        {
            if (from == null || to == null)
                yield break;
            var pk = PrimaryKey(to);
            foreach (var constraint in from.Constraints)
            {
                if (!(constraint is IForeignKeyConstraint fk) || !SameTable(fk.ReferencedTable, to))
                    continue;
                var cols = fk.Columns.ToList();
                if (cols.Count == 0 || cols.Count != pk.Count)
                    continue;
                var pairs = cols.Select((c, i) => (c.Name, pk[i].Name));
                yield return Make(pairs, fromName, toName, fromIsOther, "外鍵 " + fk.Name);
            }
        }

        /// <summary>from 有欄位「to 的名稱_主鍵」（SYS_DEPTS_ID → SYS_DEPTS.ID）。</summary>
        private static IEnumerable<JoinCondition> Naming(ITabular from, ITable to, string fromName, string toName, bool fromIsOther)
        {
            if (to == null)
                yield break;
            var pk = PrimaryKey(to);
            if (pk.Count != 1)
                yield break;
            string expected = to.Name + "_" + pk[0].Name;
            var col = from.Columns.FirstOrDefault(c => string.Equals(c.Name, expected, StringComparison.OrdinalIgnoreCase));
            if (col != null)
                yield return Make(new[] { (col.Name, pk[0].Name) }, fromName, toName, fromIsOther, $"命名規則：{col.Name} → {to.Name}.{pk[0].Name}");
        }

        /// <summary>兩表都有 X_主鍵 欄位，且 X 是同一 schema 中存在的資料表。</summary>
        private static IEnumerable<JoinCondition> SameName(ITabular target, ITabular other, ITable anyTable, string tn, string on)
        {
            var schema = anyTable?.Schema;
            if (schema == null)
                yield break;
            var otherCols = new HashSet<string>(other.Columns.Select(c => c.Name), StringComparer.OrdinalIgnoreCase);
            foreach (var c in target.Columns)
            {
                if (!otherCols.Contains(c.Name) || !IsReferenceColumn(schema, c.Name))
                    continue;
                yield return Make(new[] { (c.Name, c.Name) }, tn, on, false, "同名關聯欄位 " + c.Name);
            }
        }

        private static bool IsReferenceColumn(ISchema schema, string column)
        {
            for (int i = column.IndexOf('_'); i > 0; i = column.IndexOf('_', i + 1))
            {
                string table = column.Substring(0, i), key = column.Substring(i + 1);
                if (key.Length == 0)
                    continue;
                ITable referenced;
                try
                {
                    referenced = schema.Tables[table];
                }
                catch
                {
                    referenced = null;
                }
                if (referenced == null)
                    continue;
                var pk = PrimaryKey(referenced);
                if (pk.Count == 1 && string.Equals(pk[0].Name, key, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <param name="pairs">(from 欄位, to 欄位)</param>
        /// <param name="fromIsOther">true：from 是較早的資料表，輸出時要把新資料表放左邊</param>
        private static JoinCondition Make(IEnumerable<(string From, string To)> pairs, string fromName, string toName, bool fromIsOther, string reason)
        {
            var parts = pairs.Select(p => fromIsOther
                ? $"{toName}.{StarExpansion.QuoteColumn(p.To)} = {fromName}.{StarExpansion.QuoteColumn(p.From)}"
                : $"{fromName}.{StarExpansion.QuoteColumn(p.From)} = {toName}.{StarExpansion.QuoteColumn(p.To)}");
            return new JoinCondition { Text = string.Join(" AND ", parts), Reason = reason };
        }

        private static List<IColumn> PrimaryKey(ITable table) => table.Columns.Where(c => c.InPrimaryKey).ToList();

        private static bool SameTable(ITable a, ITable b)
            => a != null && b != null
               && string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase)
               && string.Equals(a.Schema?.Name, b.Schema?.Name, StringComparison.OrdinalIgnoreCase);

        private static ITabular Bound(SqlTableExpression table)
        {
            try
            {
                return table.BoundTable;
            }
            catch
            {
                return null;
            }
        }
    }
}
