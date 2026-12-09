using System;
using System.Drawing;
using System.Windows.Forms;

namespace SsmsExtPoc.Completion
{
    /// <summary>清單旁的說明框：顯示選取項目的名稱、類型與引擎提供的說明。</summary>
    internal sealed class DescriptionPopup : NoActivateForm
    {
        private const int MaxWidth = 420;
        private const int Pad = 6;
        private const TextFormatFlags Flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl;

        private readonly Font _titleFont;
        private readonly Font _bodyFont;
        private ThemeColors _colors = ThemeColors.Current();
        private string _title = string.Empty;
        private string _body = string.Empty;

        public DescriptionPopup(Font font)
        {
            _bodyFont = font;
            _titleFont = new Font(font, FontStyle.Bold);
            DoubleBuffered = true;
        }

        public void ApplyTheme(ThemeColors colors)
        {
            _colors = colors;
            Invalidate();
        }

        /// <summary>依內容計算大小；沒有可顯示的內容時回傳 Size.Empty。</summary>
        public Size SetContent(CompletionItem item)
        {
            _title = item == null ? string.Empty : $"{item.DisplayText}  ({item.Style.LabelOr(item.Kind)})";
            _body = BuildBody(item);
            if (item == null || _body.Length == 0)
                return Size.Empty;

            var titleSize = TextRenderer.MeasureText(_title, _titleFont, new Size(MaxWidth - Pad * 2, int.MaxValue), Flags);
            var bodySize = TextRenderer.MeasureText(_body, _bodyFont, new Size(MaxWidth - Pad * 2, int.MaxValue), Flags);
            int width = Math.Min(MaxWidth, Math.Max(titleSize.Width, bodySize.Width) + Pad * 2);
            Invalidate();
            return new Size(width, titleSize.Height + bodySize.Height + Pad * 3);
        }

        private static string BuildBody(CompletionItem item)
        {
            if (item == null)
                return string.Empty;
            if (item.Kind == Snippets.Kind)
                return item.InsertText;
            if (!item.DescriptionLoaded)
                return "…";

            return item.Description ?? string.Empty;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(_colors.Background);
            using (var pen = new Pen(_colors.Border))
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);

            int w = Width - Pad * 2;
            var titleSize = TextRenderer.MeasureText(_title, _titleFont, new Size(w, int.MaxValue), Flags);
            TextRenderer.DrawText(g, _title, _titleFont, new Rectangle(Pad, Pad, w, titleSize.Height), _colors.Text, Flags);
            int y = Pad * 2 + titleSize.Height;
            TextRenderer.DrawText(g, _body, _bodyFont, new Rectangle(Pad, y, w, Height - y - Pad), _colors.DimText, Flags);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _titleFont.Dispose();
            base.Dispose(disposing);
        }
    }
}
