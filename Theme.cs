using System.Windows;
using System.Windows.Media;

namespace Tessa
{
    /// <summary>Kullanıcının kaydettiği ya da özel renk seçiciyle oluşturduğu palet (ayar dosyasında saklanır).</summary>
    public class PaletteCore
    {
        public string Name { get; set; }
        public string Bg { get; set; }
        public string Card { get; set; }
        public string Accent { get; set; }
        public string Fg { get; set; }
    }

    public class Theme
    {
        public string Name, Bg, Card, Btn, BtnHover, Fg, Sub, Accent, OnAccent, Line;

        /// <summary>Mevcut (v20 ve öncesi) renkler: adları ve değerleri aynen korunur.</summary>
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

        /// <summary>Hazır paletler: arka plan, kart, vurgu ve yazı birlikte. Eski 8 tema (değerleri aynen) + yeni paletler; Grafit bir kez.</summary>
        public static readonly Theme[] Palettes =
        {
            All[0], All[1], All[2], All[3], All[4], All[5], All[6], All[7],
            FromCore("Gece mavisi",    "#0F1629", "#1A2440", "#6EA8FE", "#EAF1FF"),
            FromCore("Derin okyanus",  "#06202B", "#0D3340", "#2DD4BF", "#E6FBFF"),
            FromCore("Orman",          "#0F1C14", "#1A2E21", "#7BD88F", "#EAF7EE"),
            FromCore("Gün batımı",     "#2A1420", "#3D1E2C", "#FF9E64", "#FFF0E8"),
            FromCore("Lavanta gecesi", "#1A1530", "#2A2148", "#C4B5FD", "#F3F0FF"),
            FromCore("Kiraz",          "#2B0F18", "#421826", "#FF6B8B", "#FFEFF3"),
            FromCore("Kum (koyu)",     "#241E16", "#362D21", "#E9C46A", "#FBF5E9"),
            FromCore("Kahve",          "#1E1511", "#2E211A", "#D4A373", "#F8EEE6"),
            FromCore("Buz (açık)",     "#EEF5FA", "#DCE9F2", "#1D6FA5", "#10273A"),
            FromCore("Kağıt (açık)",   "#F7F4EC", "#ECE6D8", "#8A5A2B", "#2B241A"),
            FromCore("Neon",           "#0B0B12", "#161625", "#39FF88", "#F0FFF6"),
        };

        public const string CustomName = "Özel";

        public Theme Clone() => (Theme)MemberwiseClone();

        public bool IsLight => Lum(C(Bg)) > 0.4;

        // ---------------- Renk yardımcıları ----------------
        public static Color C(string hex)
        {
            try { return (Color)ColorConverter.ConvertFromString(hex); }
            catch { return Colors.Gray; }
        }

        public static string Hex(Color c) => c.A == 255 ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

        static Color WithA(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);
        static Color Opaque(Color c) => WithA(c, 255);

        /// <summary>c'yi (kendi saydamlığıyla) alt rengin üstüne koyar; sonuç opak.</summary>
        public static Color Over(Color c, Color under)
        {
            double a = c.A / 255.0;
            byte M(byte x, byte y) => (byte)Math.Round(x * a + y * (1 - a));
            return Color.FromRgb(M(c.R, under.R), M(c.G, under.G), M(c.B, under.B));
        }

        static Color Mix(Color a, Color b, double t) =>
            Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

        /// <summary>WCAG göreli parlaklık.</summary>
        public static double Lum(Color c)
        {
            double L(byte v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
            return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B);
        }

        public static double Ratio(Color a, Color b)
        {
            double x = Lum(a), y = Lum(b);
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }

        static void ToHsl(Color c, out double h, out double s, out double l)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            l = (max + min) / 2; h = 0; s = 0;
            if (max == min) return;
            double d = max - min;
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
            else if (max == g) h = (b - r) / d + 2;
            else h = (r - g) / d + 4;
            h /= 6;
        }

        static Color FromHsl(double h, double s, double l)
        {
            l = Math.Clamp(l, 0, 1); s = Math.Clamp(s, 0, 1);
            double r, g, b;
            if (s == 0) r = g = b = l;
            else
            {
                double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
                double F(double t)
                {
                    if (t < 0) t += 1; if (t > 1) t -= 1;
                    if (t < 1 / 6.0) return p + (q - p) * 6 * t;
                    if (t < 0.5) return q;
                    if (t < 2 / 3.0) return p + (q - p) * (2 / 3.0 - t) * 6;
                    return p;
                }
                r = F(h + 1 / 3.0); g = F(h); b = F(h - 1 / 3.0);
            }
            return Color.FromRgb((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
        }

        // ---------------- Palet kurma ----------------
        /// <summary>Dört temel renkten tam tema: düğme, çizgi ve ikincil yazı renkleri bunlardan türetilir.</summary>
        public static Theme FromCore(string name, string bg, string card, string accent, string fg)
        {
            var b = Opaque(C(bg)); var f = Opaque(C(fg)); var cd = Opaque(C(card)); var a = Opaque(C(accent));
            bool light = Lum(b) > 0.4;
            return new Theme
            {
                Name = name,
                Bg = Hex(WithA(b, light ? (byte)0xF5 : (byte)0xF2)),
                Card = Hex(cd),
                Btn = Hex(WithA(f, light ? (byte)0x14 : (byte)0x1F)),
                BtnHover = Hex(WithA(f, light ? (byte)0x26 : (byte)0x33)),
                Line = Hex(WithA(f, light ? (byte)0x1A : (byte)0x22)),
                Fg = Hex(f),
                Sub = Hex(Mix(f, cd, 0.38)),
                Accent = Hex(a),
                OnAccent = Hex(light ? Colors.White : b),
            };
        }

        public static Theme FromCore(PaletteCore p) => FromCore(p.Name, p.Bg, p.Card, p.Accent, p.Fg);

        /// <summary>Ekranda görünen haliyle dört temel renk (kart rengi arka planla birleştirilmiş, opak).</summary>
        public PaletteCore Core(string name)
        {
            var b = Opaque(C(Bg));
            return new PaletteCore { Name = name, Bg = Hex(b), Card = Hex(Over(C(Card), b)), Accent = Hex(Opaque(C(Accent))), Fg = Hex(Opaque(C(Fg))) };
        }

        /// <summary>Paletin öbür türü (koyudan açık, açıktan koyu): ton korunur, parlaklık ters çevrilir.</summary>
        public Theme Derive(bool light)
        {
            var b = Opaque(C(Bg));
            ToHsl(b, out double h, out double s, out _);
            ToHsl(Opaque(C(Accent)), out double ah, out double asat, out _);
            // Gri arka planlı paletlerde (Grafit vb.) vurgunun tonu kullanılır, gri kalır
            if (s < 0.06) { h = ah; s = asat > 0.2 ? 0.12 : 0; }
            double sb = Math.Min(s, 0.35), sc = Math.Min(s, 0.30);
            Theme t = light
                ? FromCore(Name, Hex(FromHsl(h, sb, 0.96)), Hex(FromHsl(h, sc, 0.905)), Accent, Hex(FromHsl(h, Math.Min(s, 0.35), 0.14)))
                : FromCore(Name, Hex(FromHsl(h, sb, 0.11)), Hex(FromHsl(h, sc, 0.17)), Accent, Hex(FromHsl(h, Math.Min(s, 0.30), 0.95)));
            return t;
        }

        // ---------------- Okunurluk ----------------
        /// <summary>Hedefler (WCAG): ana yazı 7:1, ikincil yazı 4.5:1, vurgu (yazı olarak) 4.5:1, vurgu düğmesindeki yazı 4.5:1.</summary>
        public const double FgTarget = 7, SubTarget = 4.5, AccentTarget = 4.5;

        /// <summary>Yazının en kötü durumdaki zemin renkleri: ada yarı saydam olduğu için arkada siyah da beyaz da olabilir,
        /// yazı hem kartın üstünde hem doğrudan adanın üstünde durabilir.</summary>
        public Color[] Surfaces()
        {
            var list = new List<Color>();
            foreach (var back in new[] { Colors.Black, Colors.White })
            {
                var bg = Over(C(Bg), back);
                list.Add(bg);
                list.Add(Over(C(Card), bg));
            }
            return list.ToArray();
        }

        public static double MinRatio(Color fg, Color[] surfaces) => surfaces.Min(s => Ratio(fg, s));

        /// <summary>Yazı rengini, zeminlerden uzaklaşan yönde (açık zeminde koyulaştır, koyuda aç) hedef orana kadar kaydırır.</summary>
        static Color Push(Color fg, Color[] surfaces, double target)
        {
            if (MinRatio(fg, surfaces) >= target) return fg;
            double avg = surfaces.Average(Lum);
            bool up = avg < 0.18;
            ToHsl(fg, out double h, out double s, out double l);
            Color best = fg; double bestR = MinRatio(fg, surfaces);
            for (int i = 1; i <= 100; i++)
            {
                double nl = up ? l + i * 0.01 : l - i * 0.01;
                if (nl < 0 || nl > 1) break;
                var c = FromHsl(h, s, nl);
                double r = MinRatio(c, surfaces);
                if (r > bestR) { best = c; bestR = r; }
                if (r >= target) return c;
            }
            return best;
        }

        /// <summary>
        /// Okunurluk hedefleri tutmayan renkleri en az değişiklikle düzeltir. Tutan renklere dokunmaz.
        /// fixFg/fixAccent false: kullanıcının kendi seçtiği yazı/vurgu rengi aynen kalır (uyarı ReadIssue ile gösterilir);
        /// türetilen renkler (ikincil yazı, vurgu düğmesindeki yazı) her zaman okunur yapılır.
        /// </summary>
        public void EnsureReadable(bool fixFg = true, bool fixAccent = true)
        {
            var surf = Surfaces();
            if (fixFg) Fg = Hex(Push(Opaque(C(Fg)), surf, FgTarget));
            Sub = Hex(Push(Opaque(C(Sub)), surf, SubTarget));
            if (!fixAccent)
            {
                var acc = Opaque(C(Accent));
                var dk = IsLight ? Color.FromRgb(0x14, 0x14, 0x1A) : Opaque(C(Bg));
                OnAccent = Hex(Ratio(dk, acc) >= Ratio(Colors.White, acc) ? dk : Colors.White);
                return;
            }
            var a = Push(Opaque(C(Accent)), surf, AccentTarget);
            // Vurgu düğmesi: üstündeki yazı (koyu ya da beyaz) 4.5:1 olsun; olmuyorsa vurguyu biraz daha kaydır
            var on = Opaque(C(OnAccent));
            for (int i = 0; i < 60; i++)
            {
                var dark = IsLight ? Color.FromRgb(0x14, 0x14, 0x1A) : Opaque(C(Bg));
                var cand = Ratio(dark, a) >= Ratio(Colors.White, a) ? dark : Colors.White;
                if (Ratio(on, a) < AccentTarget) on = cand;
                if (Ratio(on, a) >= AccentTarget) break;
                ToHsl(a, out double h, out double s, out double l);
                a = FromHsl(h, s, IsLight ? l - 0.01 : l + 0.01);
            }
            Accent = Hex(a);
            OnAccent = Hex(on);
        }

        /// <summary>
        /// Kullanıcının seçtiği renklerde okunurluk sorunu (uyarı metni) ya da null. Eşikler: yazı 4.5:1, vurgu düğmesindeki
        /// yazı 4.5:1, vurgunun zeminde yazı olarak görünmesi 3:1. Zeminler en kötü durum (Surfaces).
        /// </summary>
        public string ReadIssue()
        {
            var surf = Surfaces();
            var fg = Opaque(C(Fg)); var a = Opaque(C(Accent)); var on = Opaque(C(OnAccent));
            if (MinRatio(fg, surf) < 4.5) return "Yazı zeminde zor okunuyor";
            if (Ratio(on, a) < 4.5) return "Vurgu düğmelerindeki yazı zor okunuyor";
            if (MinRatio(a, surf) < 3) return "Vurgu rengi zeminde zor seçiliyor";
            return null;
        }

        /// <summary>Saydamlığı (yüzde) uygular. Opak kartlar adayla aynı saydamlıkta olur, beyaz/siyah katman kartlara dokunmaz.</summary>
        public void SetOpacity(int percent)
        {
            byte a = (byte)Math.Round(Math.Clamp(percent, 83, 100) * 2.55);
            Bg = Hex(WithA(C(Bg), a));
            var cd = C(Card);
            if (cd.A > 0x80) Card = Hex(WithA(cd, a));
        }

        public int OpacityPercent => (int)Math.Round(C(Bg).A / 2.55);

        // ---------------- Uygulama ----------------
        static SolidColorBrush B(string hex)
        {
            var b = new SolidColorBrush(C(hex));
            b.Freeze();
            return b;
        }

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

    /// <summary>Köşe, yazı boyutu ve animasyon ayarlarının kaynak değerleri.</summary>
    public static class Look
    {
        /// <summary>Animasyon süre çarpanı: Hızlı 0.55, Normal 1, Kapalı 0.</summary>
        public static double AnimScale = 1;

        public static int Ms(int ms) => (int)Math.Round(ms * AnimScale);

        public static double IslandOpenR = 28, IslandClosedR = 16;
        /// <summary>İkincil boyutun saate oranı (FSec / F13); müzikte saat bu kadar küçülür.</summary>
        public static double SecRatio = 0.8;

        public static void Apply(ResourceDictionary r, string corners, string font, string anim)
        {
            // Kart, düğme, kutu, cihaz kartı, açık ada, kapalı ada
            double[] v = corners switch
            {
                "Az" => new double[] { 9, 7, 6, 8, 14, 10 },
                "Cok" => new double[] { 28, 16, 14, 24, 36, 18 },
                _ => new double[] { 20, 14, 10, 16, 28, 16 },
            };
            r["RCard"] = new CornerRadius(v[0]);
            r["RBtn"] = new CornerRadius(v[1]);
            r["RBox"] = new CornerRadius(v[2]);
            r["RDev"] = new CornerRadius(v[3]);
            IslandOpenR = v[4]; IslandClosedR = v[5];

            int d = font == "Small" ? -1 : font == "Large" ? 1 : 0;
            for (int s = 9; s <= 13; s++) r["F" + s] = (double)(s + d);
            // Kapalı ada ikincil öğeleri: saatin (F13) ~%80'i, yarım piksele yuvarlı
            double sec = Math.Round((13 + d) * 0.8 * 2) / 2;
            SecRatio = sec / (13 + d);
            r["FSec"] = sec;
            r["FSecIcon"] = Math.Round(sec * 1.25);   // pil simgesi: gövdesi yazı yüksekliğine yakın
            r["FSecBolt"] = sec * 0.9;

            AnimScale = anim == "Fast" ? 0.55 : anim == "Off" ? 0 : 1;
        }
    }
}
