using System.Collections.Generic;
using System.Drawing;

namespace SsmsExtPoc.Completion
{
    /// <summary>候選項目類型的標示：左側色塊上的字母，以及右側顯示的類型名稱。</summary>
    internal sealed class KindStyle
    {
        private static readonly KindStyle Other = new KindStyle("·", Color.FromArgb(128, 128, 128), null);
        private static readonly Dictionary<string, KindStyle> Map = Build();

        private KindStyle(string glyph, Color color, string label)
        {
            Glyph = glyph;
            Color = color;
            Label = label;
        }

        public string Glyph { get; }
        public Color Color { get; }
        public string Label { get; }

        public static KindStyle For(string kind)
            => kind != null && Map.TryGetValue(kind, out var style) ? style : Other;

        public string LabelOr(string kind) => Label ?? kind;

        private static Dictionary<string, KindStyle> Build()
        {
            var table = Color.FromArgb(0, 122, 204);
            var view = Color.FromArgb(0, 150, 136);
            var column = Color.FromArgb(214, 124, 0);
            var proc = Color.FromArgb(136, 72, 196);
            var func = Color.FromArgb(196, 52, 140);
            var schema = Color.FromArgb(76, 150, 48);
            var variable = Color.FromArgb(160, 130, 0);
            var type = Color.FromArgb(96, 112, 140);
            var snippet = Color.FromArgb(200, 64, 64);

            var map = new Dictionary<string, KindStyle>();
            void Add(KindStyle style, params string[] kinds)
            {
                foreach (var k in kinds)
                    map[k] = style;
            }

            Add(new KindStyle("T", table, "Table"), "Table", "VirtualTable");
            Add(new KindStyle("T", table, "Table variable"), "TableVariable", "TableParameter");
            Add(new KindStyle("V", view, "View"), "View");
            Add(new KindStyle("C", column, "Column"), "Column", "ForeignKeyColumn", "IndexedColumn");
            Add(new KindStyle("P", proc, "Procedure"), "StoredProcedure");
            Add(new KindStyle("P", proc, "Extended procedure"), "ExtendedStoredProcedure");
            Add(new KindStyle("F", func, "Scalar function"), "ScalarValuedFunction");
            Add(new KindStyle("F", func, "Table function"), "TableValuedFunction");
            Add(new KindStyle("F", func, "Built-in function"), "BuiltInFunction");
            Add(new KindStyle("F", func, "Aggregate"), "UserDefinedAggregate");
            Add(new KindStyle("S", schema, "Schema"), "Schema");
            Add(new KindStyle("DB", schema, "Database"), "Database");
            Add(new KindStyle("Sy", view, "Synonym"), "Synonym");
            Add(new KindStyle("@", variable, "Variable"), "ScalarVariable", "CursorVariable");
            Add(new KindStyle("@", variable, "Parameter"), "ScalarParameter", "CursorParameter");
            Add(new KindStyle("Ty", type, "Type"), "SystemDataType", "ScalarDataType", "UserDefinedDataType",
                "UserDefinedTableType", "UserDefinedClrType", "TableDataType", "CursorDataType");
            Add(new KindStyle("Sn", snippet, "Snippet"), Snippets.Kind);
            Add(new KindStyle("J", Color.FromArgb(0, 128, 128), "Join"), JoinSuggestion.Kind);
            return map;
        }
    }
}
