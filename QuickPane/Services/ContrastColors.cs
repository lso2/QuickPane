// ContrastColors.cs
// Purpose: the colors of the Windows contrast theme that is on, for Theme.Contrast.xaml.
// Reason: a person picks these colors in Windows, and they are read each time the theme file loads.
// Defines: ContrastColors.
// Doc: docs/notes/QuickPane/Services/ContrastColors.cs.md
using System.Runtime.InteropServices;
using System.Windows.Media;
using NM = QuickPane.Interop.NativeMethods;

namespace QuickPane.Services
{
    /// <summary>
    /// Read straight from Windows. WPF's SystemColors are a copy that WPF drops when a message about the
    /// change reaches one of its own windows, and that can be later than the change itself.
    /// </summary>
    public static class ContrastColors
    {
        /// <summary>True while a contrast theme is on.</summary>
        public static bool On
        {
            get
            {
                var contrast = new NM.HIGHCONTRAST { cbSize = Marshal.SizeOf(typeof(NM.HIGHCONTRAST)) };
                return NM.SystemParametersInfo(NM.SPI_GETHIGHCONTRAST, (uint)contrast.cbSize, ref contrast, 0) &&
                    (contrast.dwFlags & NM.HCF_HIGHCONTRASTON) != 0;
            }
        }

        public static Color Window { get { return Of(NM.COLOR_WINDOW); } }
        public static Color WindowText { get { return Of(NM.COLOR_WINDOWTEXT); } }
        public static Color Highlight { get { return Of(NM.COLOR_HIGHLIGHT); } }
        public static Color HighlightText { get { return Of(NM.COLOR_HIGHLIGHTTEXT); } }
        public static Color GrayText { get { return Of(NM.COLOR_GRAYTEXT); } }

        /// <summary>All of them in one string, for finding out whether any has changed.</summary>
        public static string All
        {
            get { return Window + " " + WindowText + " " + Highlight + " " + HighlightText + " " + GrayText; }
        }

        private static Color Of(int index)
        {
            uint c = NM.GetSysColor(index); // 0x00BBGGRR
            return Color.FromRgb((byte)c, (byte)(c >> 8), (byte)(c >> 16));
        }
    }
}
