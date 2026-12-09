using System;
using System.Drawing;
using System.Windows.Forms;

namespace SsmsExtPoc.Completion
{
    /// <summary>Ctrl+K, I 的說明框：引擎說明＋下方灰字 MS_Description。</summary>
    internal sealed class QuickInfoPopup : NoActivateForm
    {
        private const int MaxWidth = 560;
        private const int Pad = 6;
        private const TextFormatFlags Flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl;

        private readonly Font _font = new Font("Segoe UI", 9f);
        private ThemeColors _colors = ThemeColors.Current();
        private string _text = string.Empty;
        private string _note = string.Empty;
        private Rectangle _textBounds, _noteBounds;

        public QuickInfoPopup()
        {
            DoubleBuffered = true;
        }

        /// <param name="wordTopLeft">名稱起點的螢幕座標（該行頂端）</param>
        public void ShowInfo(IWin32Window owner, QuickInfoResult info, Point wordTopLeft, int lineHeight)
        {
            _colors = ThemeColors.Current();
            _text = info.Text;
            _note = info.MsDescription ?? string.Empty;

            var limit = new Size(MaxWidth - Pad * 2, int.MaxValue);
            var textSize = TextRenderer.MeasureText(_text, _font, limit, Flags);
            _textBounds = new Rectangle(Pad, Pad, textSize.Width, textSize.Height);
            int height = _textBounds.Bottom, width = textSize.Width;
            if (_note.Length > 0)
            {
                var noteSize = TextRenderer.MeasureText(_note, _font, limit, Flags);
                _noteBounds = new Rectangle(Pad, height + 4, noteSize.Width, noteSize.Height);
                height = _noteBounds.Bottom;
                width = Math.Max(width, noteSize.Width);
            }
            var size = new Size(Math.Min(MaxWidth, width + Pad * 2), height + Pad);

            var area = Screen.FromPoint(wordTopLeft).WorkingArea;
            int x = Math.Max(area.Left, Math.Min(wordTopLeft.X, area.Right - size.Width));
            int y = wordTopLeft.Y + lineHeight + 2;
            if (y + size.Height > area.Bottom)
                y = wordTopLeft.Y - size.Height - 2;

            ShowNoActivate(owner, new Rectangle(new Point(x, y), size));
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(_colors.Background);
            using (var pen = new Pen(_colors.Border))
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);

            int w = Width - Pad * 2;
            TextRenderer.DrawText(g, _text, _font, new Rectangle(_textBounds.X, _textBounds.Y, w, _textBounds.Height), _colors.Text, Flags);
            if (_note.Length > 0)
                TextRenderer.DrawText(g, _note, _font, new Rectangle(_noteBounds.X, _noteBounds.Y, w, _noteBounds.Height), _colors.DimText, Flags);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _font.Dispose();
            base.Dispose(disposing);
        }
    }
}
