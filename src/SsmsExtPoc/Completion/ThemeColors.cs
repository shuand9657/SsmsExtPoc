using System;
using System.Drawing;
using Microsoft.VisualStudio.PlatformUI;

namespace SsmsExtPoc.Completion
{
    /// <summary>從 SSMS 目前的色彩主題取色，讓清單在淺色／藍色／深色主題下都一致。</summary>
    internal sealed class ThemeColors : IEquatable<ThemeColors>
    {
        public Color Background, Text, DimText, SelectedBackground, SelectedText, Border;

        public static ThemeColors Current()
        {
            try
            {
                var bg = VSColorTheme.GetThemedColor(EnvironmentColors.ToolWindowBackgroundColorKey);
                var fg = VSColorTheme.GetThemedColor(EnvironmentColors.ToolWindowTextColorKey);
                return new ThemeColors
                {
                    Background = bg,
                    Text = fg,
                    DimText = Blend(fg, bg, 0.45),
                    SelectedBackground = VSColorTheme.GetThemedColor(EnvironmentColors.SystemHighlightColorKey),
                    SelectedText = VSColorTheme.GetThemedColor(EnvironmentColors.SystemHighlightTextColorKey),
                    Border = VSColorTheme.GetThemedColor(EnvironmentColors.ToolWindowBorderColorKey),
                };
            }
            catch (Exception ex)
            {
                Log.Write("Read theme colors failed: " + ex.Message);
                return new ThemeColors
                {
                    Background = SystemColors.Window,
                    Text = SystemColors.WindowText,
                    DimText = SystemColors.GrayText,
                    SelectedBackground = SystemColors.Highlight,
                    SelectedText = SystemColors.HighlightText,
                    Border = SystemColors.ControlDark,
                };
            }
        }

        private static Color Blend(Color a, Color b, double amountOfB)
            => Color.FromArgb(
                (int)(a.R + (b.R - a.R) * amountOfB),
                (int)(a.G + (b.G - a.G) * amountOfB),
                (int)(a.B + (b.B - a.B) * amountOfB));

        public bool Equals(ThemeColors o)
            => o != null && Background == o.Background && Text == o.Text && SelectedBackground == o.SelectedBackground
               && SelectedText == o.SelectedText && Border == o.Border;

        public override bool Equals(object obj) => Equals(obj as ThemeColors);

        public override int GetHashCode() => Background.GetHashCode() ^ Text.GetHashCode();
    }
}
