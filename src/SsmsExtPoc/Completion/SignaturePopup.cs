using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace SsmsExtPoc.Completion
{
    /// <summary>參數提示：簽章（目前參數粗體）＋目前參數或函數的說明；多個多載時顯示「1/2」。</summary>
    internal sealed class SignaturePopup : NoActivateForm
    {
        private const int MaxWidth = 640;
        private const int Pad = 6;
        private const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        private const TextFormatFlags WrapFlags = TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;

        private readonly Font _font = new Font("Consolas", 9.75f);
        private readonly Font _bold = new Font("Consolas", 9.75f, FontStyle.Bold);
        private readonly Font _noteFont = new Font("Segoe UI", 9f);
        private readonly List<(string Text, bool Bold, Rectangle Bounds)> _runs = new List<(string, bool, Rectangle)>();
        private ThemeColors _colors = ThemeColors.Current();
        private string _note = string.Empty;
        private Rectangle _noteBounds;

        public SignaturePopup()
        {
            DoubleBuffered = true;
        }

        /// <param name="lineTopLeft">函數名稱所在行的螢幕座標（該行頂端）</param>
        public void ShowSignature(IWin32Window owner, SignatureInfo sig, int overload, int overloadCount, int parameterIndex, Point lineTopLeft, int lineHeight)
        {
            var colors = ThemeColors.Current();
            if (!colors.Equals(_colors))
                _colors = colors;

            int highlight = sig.Highlight(parameterIndex);
            var size = LayoutRuns(BuildRuns(sig, overload, overloadCount, highlight), BuildNote(sig, highlight));

            var area = Screen.FromPoint(lineTopLeft).WorkingArea;
            int x = Math.Max(area.Left, Math.Min(lineTopLeft.X, area.Right - size.Width));
            int y = lineTopLeft.Y - size.Height - 2;
            if (y < area.Top)
                y = lineTopLeft.Y + lineHeight + 2;

            ShowNoActivate(owner, new Rectangle(new Point(x, y), size));
            Invalidate();
        }

        private static List<(string Text, bool Bold)> BuildRuns(SignatureInfo sig, int overload, int overloadCount, int highlight)
        {
            var runs = new List<(string, bool)>();
            if (overloadCount > 1)
                runs.Add(($"{overload + 1}/{overloadCount}  ", false));

            runs.Add((sig.Name + (sig.Parentheses ? "(" : " "), false));
            for (int i = 0; i < sig.Parameters.Count; i++)
            {
                string text = sig.Parameters[i].Display + (i < sig.Parameters.Count - 1 ? ", " : string.Empty);
                runs.Add((text, i == highlight));
            }
            if (sig.VarArg)
                runs.Add((sig.Parameters.Count > 0 ? ", ..." : "...", false));
            if (sig.Parentheses)
                runs.Add((")", false));
            if (!string.IsNullOrEmpty(sig.Returns))
                runs.Add(("  " + sig.Returns, false));
            return runs;
        }

        private static string BuildNote(SignatureInfo sig, int highlight)
        {
            var lines = new List<string>();
            if (highlight >= 0 && !string.IsNullOrWhiteSpace(sig.Parameters[highlight].Description))
                lines.Add(sig.Parameters[highlight].Description.Trim());
            if (!string.IsNullOrWhiteSpace(sig.Description))
                lines.Add(sig.Description.Trim());
            return string.Join(Environment.NewLine, lines);
        }

        /// <summary>簽章依參數斷行（不拆開單一參數），寬度上限 MaxWidth。</summary>
        private Size LayoutRuns(List<(string Text, bool Bold)> runs, string note)
        {
            _runs.Clear();
            int lineHeight = TextRenderer.MeasureText("Ag", _font, Size.Empty, Flags).Height;
            int x = Pad, y = Pad, widest = 0;
            using (var g = CreateGraphics())
            {
                foreach (var run in runs)
                {
                    var font = run.Bold ? _bold : _font;
                    int w = TextRenderer.MeasureText(g, run.Text, font, Size.Empty, Flags).Width;
                    if (x > Pad && x + w > MaxWidth - Pad)
                    {
                        x = Pad + 16;
                        y += lineHeight;
                    }
                    _runs.Add((run.Text, run.Bold, new Rectangle(x, y, w, lineHeight)));
                    x += w;
                    widest = Math.Max(widest, x);
                }
            }
            y += lineHeight;

            _note = note;
            if (note.Length > 0)
            {
                var noteSize = TextRenderer.MeasureText(note, _noteFont, new Size(MaxWidth - Pad * 2, int.MaxValue), WrapFlags);
                _noteBounds = new Rectangle(Pad, y + 4, Math.Max(noteSize.Width, widest - Pad), noteSize.Height);
                y = _noteBounds.Bottom;
                widest = Math.Max(widest, _noteBounds.Right);
            }
            return new Size(Math.Min(MaxWidth, widest + Pad), y + Pad);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(_colors.Background);
            using (var pen = new Pen(_colors.Border))
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);

            foreach (var run in _runs)
                TextRenderer.DrawText(g, run.Text, run.Bold ? _bold : _font, run.Bounds, _colors.Text, Flags);
            if (_note.Length > 0)
                TextRenderer.DrawText(g, _note, _noteFont, _noteBounds, _colors.DimText, WrapFlags);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _font.Dispose();
                _bold.Dispose();
                _noteFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
