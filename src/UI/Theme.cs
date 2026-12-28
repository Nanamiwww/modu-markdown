using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

namespace CodexMarkdownReader.UI
{
    public enum ThemeMode { System, Light, Dark }

    internal static class ReaderTypography
    {
        // Set both language and explicit CJK fallbacks. WPF's default en-US
        // fallback can mix Japanese and Traditional Chinese faces in one line.
        public static readonly XmlLanguage Language = XmlLanguage.GetLanguage("zh-CN");
        public static readonly FontFamily Interface = new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI, Microsoft YaHei, SimSun");
        public static readonly FontFamily Body = new FontFamily("Segoe UI, Microsoft YaHei, Microsoft YaHei UI, SimSun");
        public static readonly FontFamily Heading = new FontFamily("Segoe UI Semibold, Segoe UI, Microsoft YaHei, Microsoft YaHei UI, SimSun");
        public static readonly FontFamily Code = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei, Microsoft YaHei UI, SimSun");
        public static readonly FontFamily Math = new FontFamily("Cambria Math, Microsoft YaHei, Microsoft YaHei UI, SimSun");

        // A profile can be copied from another PC. Never resolve a location or
        // a composite URI supplied by the file as a font source.
        private static readonly Lazy<SortedDictionary<string, string>> installed =
            new Lazy<SortedDictionary<string, string>>(InstalledFonts);
        private static SortedDictionary<string, string> InstalledFonts()
        {
            var result = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var font in Fonts.SystemFontFamilies)
            {
                string name = font.Source;
                if (String.IsNullOrWhiteSpace(name) || name.Length > 120 || name.IndexOfAny(new[] { ':', '/', '\\', '#', ',', '@' }) >= 0) continue;
                string localized;
                result[name] = font.FamilyNames.TryGetValue(Language, out localized) ? localized : name;
            }
            return result;
        }

        internal static IEnumerable<KeyValuePair<string, string>> FontChoices { get { return installed.Value; } }

        internal static FontFamily InstalledFamily(string name, FontFamily fallback)
        {
            if (String.IsNullOrEmpty(name) || !installed.Value.ContainsKey(name)) return fallback;
            return new FontFamily(name + ", " + fallback.Source);
        }

        internal static FontFamily PresetFont(int index)
        {
            string[] names = { "", "Microsoft YaHei UI, Microsoft YaHei", "SimSun, NSimSun", "KaiTi, STKaiti" };
            return index > 0 && index < names.Length ? new FontFamily(names[index] + ", DengXian, Microsoft YaHei, Segoe UI, Global User Interface")
                : Body;
        }
    }

    /// <summary>A named set of colors. Brushes are frozen so renderers can share them across threads and windows.</summary>
    public sealed class Palette
    {
        private readonly Dictionary<string, SolidColorBrush> brushes = new Dictionary<string, SolidColorBrush>(StringComparer.Ordinal);
        public bool IsDark { get; private set; }
        public bool IsHighContrast { get; private set; }

        private Palette(bool dark, bool highContrast)
        {
            IsDark = dark;
            IsHighContrast = highContrast;
        }

        public IEnumerable<string> Keys { get { return brushes.Keys; } }

        public Brush this[string key]
        {
            get
            {
                SolidColorBrush brush;
                return brushes.TryGetValue(key, out brush) ? brush : Brushes.Magenta;
            }
        }

        public Color ColorOf(string key)
        {
            SolidColorBrush brush;
            return brushes.TryGetValue(key, out brush) ? brush.Color : Colors.Magenta;
        }

        private void Set(string key, string hex)
        {
            Set(key, (Color)ColorConverter.ConvertFromString(hex));
        }

        private void Set(string key, Color color)
        {
            SolidColorBrush brush = new SolidColorBrush(color);
            brush.Freeze();
            brushes[key] = brush;
        }

        public static Palette Create(bool dark)
        {
            Palette p = new Palette(dark, false);
            string[,] table = dark ? DarkColors : LightColors;
            for (int i = 0; i < table.GetLength(0); i++) p.Set(table[i, 0], table[i, 1]);
            p.Set("HoverText", p.ColorOf("Text"));
            p.Set("ActiveText", p.ColorOf("Accent"));
            return p;
        }

        public static Palette CreateHighContrast()
        {
            Color window = SystemColors.WindowColor;
            bool dark = (window.R * 0.299 + window.G * 0.587 + window.B * 0.114) < 128;
            Palette p = Create(dark);
            p.IsHighContrast = true;
            Color text = SystemColors.WindowTextColor;
            Color highlight = SystemColors.HighlightColor;
            Color highlightText = SystemColors.HighlightTextColor;
            Color gray = SystemColors.GrayTextColor;
            Color hot = SystemColors.HotTrackColor;
            foreach (string key in new string[] { "WindowBg", "ScrollTrack", "TitleBar", "Surface", "Surface2", "SegmentSelected", "TableHeaderBg", "TableStripeBg", "Sidebar", "EditorBg", "PreviewBg", "CodeBg", "InlineCodeBg", "QuoteBg", "MenuBg", "InfoBg", "WarningBg", "KbdBg", "DropOverlayBg" })
                p.Set(key, window);
            foreach (string key in new string[] { "Border", "BorderStrong", "WindowBorder", "CodeBorder", "QuoteBar", "MenuBorder", "InfoBorder", "WarningBorder", "KbdBorder", "Splitter", "ScrollThumb", "Text", "WarningText" })
                p.Set(key, text);
            p.Set("Muted", text);
            p.Set("Modified", text);
            p.Set("Faint", gray);
            foreach (string key in new string[] { "Accent", "AccentHover", "Hover", "Pressed", "AccentSoft", "Selection", "ScrollThumbHover", "ScrollThumbActive", "FindMatch", "FindCurrent", "MarkBg" })
                p.Set(key, highlight);
            p.Set("HoverText", highlightText);
            p.Set("ActiveText", highlightText);
            p.Set("AccentText", highlightText);
            p.Set("OnAccent", highlightText);
            p.Set("CloseHover", highlight);
            foreach (string key in new string[] { "AlertNote", "AlertTip", "AlertImportant", "AlertWarning", "AlertCaution" }) p.Set(key, text);
            p.Set("MarkBg", window);
            p.Set("Link", hot);
            return p;
        }

        internal static bool ParseAccent(string input, out Color color)
        {
            color = Colors.Transparent;
            string raw = (input ?? "").Trim();
            if (raw.StartsWith("#", StringComparison.Ordinal)) raw = raw.Substring(1);
            int rgb;
            if (raw.Length != 6 || !Int32.TryParse(raw, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb)) return false;
            color = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            return true;
        }

        private static double Linear(byte component)
        {
            double x = component / 255.0;
            return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
        }

        private static double Luminance(Color color)
        {
            return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
        }

        internal static double Contrast(Color a, Color b)
        {
            double x = Luminance(a), y = Luminance(b);
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }

        private static Color Mix(Color a, Color b, double fraction)
        {
            return Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * fraction),
                (byte)Math.Round(a.G + (b.G - a.G) * fraction), (byte)Math.Round(a.B + (b.B - a.B) * fraction));
        }

        internal static Palette Create(bool dark, string requested)
        {
            var palette = Create(dark);
            Color raw;
            if (!ParseAccent(requested, out raw)) return palette;
            // One user color follows both modes. Adjust only as far as needed
            // for small text on selected items, links and filled buttons.
            Color target = dark ? Colors.White : Colors.Black;
            for (int i = 0; i <= 50; i++)
            {
                Color ink = Mix(raw, target, i / 50.0);
                Color soft = Mix(palette.ColorOf("TitleBar"), ink, dark ? 0.18 : 0.10);
                if (Contrast(ink, soft) < 4.5 || Contrast(ink, palette.ColorOf("AccentText")) < 4.5 ||
                    Contrast(ink, palette.ColorOf("SegmentSelected")) < 4.5) continue;
                palette.Set("Accent", ink);
                palette.Set("ActiveText", ink);
                palette.Set("AccentSoft", soft);
                palette.Set("AccentHover", Mix(ink, target, 0.14));
                palette.Set("Link", Mix(ink, target, 0.06));
                palette.Set("Selection", Color.FromArgb(96, ink.R, ink.G, ink.B));
                palette.Set("InfoBg", Mix(palette.ColorOf("Surface"), ink, 0.07));
                palette.Set("InfoBorder", Mix(palette.ColorOf("Surface"), ink, 0.35));
                break;
            }
            return palette;
        }

        private static readonly string[,] LightColors =
        {
            { "WindowBg", "#F4F4F3" }, { "TitleBar", "#F5F5F4" }, { "Surface", "#FFFFFF" }, { "Surface2", "#EBECEB" },
            { "Sidebar", "#F6F6F5" }, { "EditorBg", "#FBFBFA" }, { "PreviewBg", "#FFFFFF" }, { "Border", "#E1E2E1" },
            { "BorderStrong", "#C6C9CB" }, { "WindowBorder", "#B8BABC" }, { "Text", "#272A2F" }, { "Muted", "#565D65" },
            { "Faint", "#626973" }, { "Accent", "#394B5D" }, { "AccentHover", "#2D3C4B" }, { "AccentText", "#FFFFFF" },
            { "AccentSoft", "#E4E8EB" }, { "Hover", "#ECEDEC" }, { "Pressed", "#DDE1E4" }, { "Link", "#425D77" },
            { "CodeBg", "#F6F6F5" }, { "CodeBorder", "#E5E5E3" }, { "InlineCodeBg", "#EDEEEE" }, { "QuoteBg", "#F7F7F6" },
            { "QuoteBar", "#B8C0C6" }, { "Selection", "#766F889E" }, { "Splitter", "#E2E3E2" }, { "DropOverlayBg", "#F2FFFFFF" },
            { "MenuBg", "#FFFFFF" }, { "MenuBorder", "#CFD1D2" }, { "Shadow", "#351B2025" }, { "ScrollThumb", "#A3A8AC" },
            { "ScrollThumbHover", "#868D94" }, { "ScrollThumbActive", "#697179" }, { "ScrollTrack", "#F1F2F2" }, { "InfoBg", "#F1F3F5" }, { "InfoBorder", "#CED5DB" }, { "WarningBg", "#F9F4E9" },
            { "WarningBorder", "#DCCBB0" }, { "WarningText", "#735129" }, { "Danger", "#A64040" }, { "CloseHover", "#A74242" },
            { "MarkBg", "#F6E9BD" }, { "KbdBg", "#F6F6F5" }, { "KbdBorder", "#CFCECB" }, { "AlertNote", "#536B81" },
            { "AlertTip", "#7C6646" }, { "AlertImportant", "#78637A" }, { "AlertWarning", "#8A6430" }, { "AlertCaution", "#AB5047" },
            { "FindMatch", "#88E5C578" }, { "HeadingRule", "#E1E2E1" }, { "TableHeaderBg", "#F3F4F4" }, { "TableStripeBg", "#FAFBFB" },
            { "SegmentSelected", "#FFFFFF" }, { "OnAccent", "#FFFFFF" }, { "Modified", "#805A30" }, { "FindCurrent", "#E9BC6A" }
        };

        private static readonly string[,] DarkColors =
        {
            { "WindowBg", "#1C1E20" }, { "TitleBar", "#232527" }, { "Surface", "#282A2D" }, { "Surface2", "#303337" },
            { "Sidebar", "#212325" }, { "EditorBg", "#1D1F22" }, { "PreviewBg", "#1A1C1F" }, { "Border", "#34373A" },
            { "BorderStrong", "#474B50" }, { "WindowBorder", "#44484E" }, { "Text", "#E4E5E7" }, { "Muted", "#ADB1B6" },
            { "Faint", "#999FA7" }, { "Accent", "#C1CDD8" }, { "AccentHover", "#D6DEE6" }, { "AccentText", "#1E242B" },
            { "AccentSoft", "#353F49" }, { "Hover", "#33373B" }, { "Pressed", "#41474D" }, { "Link", "#ADC3D9" },
            { "CodeBg", "#222529" }, { "CodeBorder", "#363A3D" }, { "InlineCodeBg", "#303337" }, { "QuoteBg", "#222427" },
            { "QuoteBar", "#4B555E" }, { "Selection", "#8874889F" }, { "Splitter", "#373A3D" }, { "DropOverlayBg", "#F224262A" },
            { "MenuBg", "#24272A" }, { "MenuBorder", "#44484D" }, { "Shadow", "#9906080B" }, { "ScrollThumb", "#64696F" },
            { "ScrollThumbHover", "#888F97" }, { "ScrollThumbActive", "#A2A8AD" }, { "ScrollTrack", "#242729" }, { "InfoBg", "#2A3138" }, { "InfoBorder", "#414C57" }, { "WarningBg", "#352E25" },
            { "WarningBorder", "#69553D" }, { "WarningText", "#E5C18C" }, { "Danger", "#ECA09D" }, { "CloseHover", "#A64042" },
            { "MarkBg", "#594E37" }, { "KbdBg", "#303338" }, { "KbdBorder", "#464B51" }, { "AlertNote", "#A5B8CC" },
            { "AlertTip", "#C7B28D" }, { "AlertImportant", "#BFAAC4" }, { "AlertWarning", "#D5AD73" }, { "AlertCaution", "#E19B90" },
            { "FindMatch", "#886C5C37" }, { "HeadingRule", "#383B40" }, { "TableHeaderBg", "#2A2D31" }, { "TableStripeBg", "#202326" },
            { "SegmentSelected", "#41464C" }, { "OnAccent", "#FFFFFF" }, { "Modified", "#D7BC93" }, { "FindCurrent", "#9B7137" }
        };
    }

    internal static class ThemeManager
    {
        public static bool SystemUsesDarkTheme()
        {
            try
            {
                object raw = Registry.GetValue("HKEY_CURRENT_USER\\Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize", "AppsUseLightTheme", 1);
                return Convert.ToInt32(raw, CultureInfo.InvariantCulture) == 0;
            }
            catch { return false; }
        }

        public static Palette Resolve(ThemeMode mode)
        {
            if (SystemParameters.HighContrast) return Palette.CreateHighContrast();
            bool dark = mode == ThemeMode.Dark || (mode == ThemeMode.System && SystemUsesDarkTheme());
            return Palette.Create(dark, ReaderApp.Settings == null ? null : ReaderApp.Settings.AccentColor);
        }

        public static void ApplyTo(ResourceDictionary resources, Palette palette)
        {
            foreach (string key in palette.Keys)
            {
                resources[key] = palette[key];
                resources[key + "Color"] = palette.ColorOf(key);
            }
        }
    }
}
