using System.Windows;
using System.Windows.Media;

namespace Tessa
{
    public class Theme
    {
        public string Name, Bg, Card, Btn, BtnHover, Fg, Sub, Accent, OnAccent, Line;

        public static readonly Theme[] All =
        {
            new Theme { Name = "Lavanta", Bg = "#F21B1A2B", Card = "#14FFFFFF", Btn = "#1FFFFFFF", BtnHover = "#33FFFFFF",
                        Fg = "#F4F3FF", Sub = "#A5A3C2", Accent = "#B9A5FF", OnAccent = "#1B1A2B", Line = "#22FFFFFF" },
            new Theme { Name = "Okyanus", Bg = "#F2112230", Card = "#14FFFFFF", Btn = "#1FFFFFFF", BtnHover = "#33FFFFFF",
                        Fg = "#EEF8FF", Sub = "#9DB6C7", Accent = "#7DD3FC", OnAccent = "#0E1E2A", Line = "#22FFFFFF" },
            new Theme { Name = "Mint", Bg = "#F2132623", Card = "#14FFFFFF", Btn = "#1FFFFFFF", BtnHover = "#33FFFFFF",
                        Fg = "#EEFFF9", Sub = "#9CC2B6", Accent = "#86EFC5", OnAccent = "#10221E", Line = "#22FFFFFF" },
            new Theme { Name = "Gül", Bg = "#F2291A24", Card = "#14FFFFFF", Btn = "#1FFFFFFF", BtnHover = "#33FFFFFF",
                        Fg = "#FFF1F7", Sub = "#C6A3B5", Accent = "#F9A8D4", OnAccent = "#2A1A24", Line = "#22FFFFFF" },
            new Theme { Name = "Şeftali", Bg = "#F2282019", Card = "#14FFFFFF", Btn = "#1FFFFFFF", BtnHover = "#33FFFFFF",
                        Fg = "#FFF6EE", Sub = "#C7AE9B", Accent = "#FDC49B", OnAccent = "#2A2019", Line = "#22FFFFFF" },
            new Theme { Name = "Grafit", Bg = "#F21C1C1F", Card = "#14FFFFFF", Btn = "#1FFFFFFF", BtnHover = "#33FFFFFF",
                        Fg = "#F5F5F7", Sub = "#A1A1A8", Accent = "#E4E4EA", OnAccent = "#1C1C1F", Line = "#22FFFFFF" },
            new Theme { Name = "Bulut (açık)", Bg = "#F5F6F5FB", Card = "#0D2A2840", Btn = "#142A2840", BtnHover = "#262A2840",
                        Fg = "#24223A", Sub = "#6F6C88", Accent = "#7C68EE", OnAccent = "#FFFFFF", Line = "#1A2A2840" },
            new Theme { Name = "Kum (açık)", Bg = "#F5FBF6EE", Card = "#0D3A2A18", Btn = "#143A2A18", BtnHover = "#263A2A18",
                        Fg = "#3A2D20", Sub = "#8A7660", Accent = "#E08A4F", OnAccent = "#FFFFFF", Line = "#1A3A2A18" },
        };

        public static Theme Get(string name) => All.FirstOrDefault(t => t.Name == name) ?? All[0];

        static SolidColorBrush B(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        public static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

        public void Apply(ResourceDictionary r)
        {
            r["IslandBg"] = B(Bg);
            r["CardBg"] = B(Card);
            r["BtnBg"] = B(Btn);
            r["BtnHover"] = B(BtnHover);
            r["Fg"] = B(Fg);
            r["SubFg"] = B(Sub);
            r["Accent"] = B(Accent);
            r["OnAccent"] = B(OnAccent);
            r["Line"] = B(Line);
            var a = C(Accent);
            var soft = new SolidColorBrush(Color.FromArgb(0x33, a.R, a.G, a.B)); soft.Freeze();
            var strong = new SolidColorBrush(Color.FromArgb(0x66, a.R, a.G, a.B)); strong.Freeze();
            r["AccentSoft"] = soft;
            r["AccentStrong"] = strong;
        }
    }
}
