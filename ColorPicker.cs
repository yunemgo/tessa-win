using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Tessa
{
    /// <summary>
    /// Geçişli renk seçici: kare alan (yatay doygunluk, dikey parlaklık; HSV) + yanında dikey ton çubuğu +
    /// altında koyuluk/açıklık kaydırıcısı (HSL açıklık: siyah - renk - beyaz). Sürüklerken Changing (anında önizleme),
    /// fare bırakılınca Committed. SetColor olay üretmez.
    /// </summary>
    public class ColorPicker : StackPanel
    {
        public event Action<Color> Changing, Committed;

        const double SvW = 168, SvH = 104, HueW = 16, Thumb = 12;
        double _h, _s = 1, _v = 1; // HSV, h 0-360
        public bool Dragging { get; private set; }

        readonly Border _svBase = new Border { Width = SvW, Height = SvH, CornerRadius = new CornerRadius(8) };
        readonly Canvas _sv = new Canvas { Width = SvW, Height = SvH, Background = Brushes.Transparent, Cursor = Cursors.Cross, ClipToBounds = false };
        readonly Ellipse _svThumb = new Ellipse { Width = Thumb, Height = Thumb, Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false };
        readonly Canvas _hue = new Canvas { Width = HueW, Height = SvH, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        readonly Border _hueThumb = new Border { Width = HueW + 4, Height = 6, CornerRadius = new CornerRadius(3), BorderBrush = Brushes.White, BorderThickness = new Thickness(2), IsHitTestVisible = false };
        readonly Border _lightBar = new Border { Height = 12, CornerRadius = new CornerRadius(6) };
        readonly Canvas _light = new Canvas { Height = 16, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        readonly Ellipse _lightThumb = new Ellipse { Width = 14, Height = 14, Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false };

        public ColorPicker()
        {
            // Kare alan: ton rengi + soldan beyaz + aşağıdan siyah
            var sat = new Border { CornerRadius = new CornerRadius(8), Background = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0) };
            var val = new Border { CornerRadius = new CornerRadius(8), Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) };
            var svGrid = new Grid { Width = SvW, Height = SvH };
            svGrid.Children.Add(_svBase); svGrid.Children.Add(sat); svGrid.Children.Add(val);
            svGrid.Children.Add(_sv);
            _sv.Children.Add(_svThumb);
            AutomationSet(svGrid, "PickSV");

            // Ton çubuğu
            var hueBg = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            for (int i = 0; i <= 6; i++) hueBg.GradientStops.Add(new GradientStop(FromHsv(i * 60 % 360 + (i == 6 ? 360 : 0), 1, 1), i / 6.0));
            var hueGrid = new Grid { Width = HueW, Height = SvH, Margin = new Thickness(10, 0, 0, 0) };
            hueGrid.Children.Add(new Border { CornerRadius = new CornerRadius(8), Background = hueBg });
            hueGrid.Children.Add(_hue);
            _hue.Children.Add(_hueThumb);
            AutomationSet(hueGrid, "PickHue");

            var top = new StackPanel { Orientation = Orientation.Horizontal };
            top.Children.Add(svGrid); top.Children.Add(hueGrid);
            Children.Add(top);

            // Koyuluk / açıklık
            var lbl = new TextBlock { Text = "Koyuluk / açıklık", Margin = new Thickness(0, 8, 0, 2) };
            lbl.SetResourceReference(TextBlock.FontSizeProperty, "F10");
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "SubFg");
            Children.Add(lbl);
            var lightGrid = new Grid { Width = SvW + 10 + HueW, HorizontalAlignment = HorizontalAlignment.Left };
            _lightBar.VerticalAlignment = VerticalAlignment.Center;
            lightGrid.Children.Add(_lightBar);
            lightGrid.Children.Add(_light);
            _light.Children.Add(_lightThumb);
            AutomationSet(lightGrid, "PickLight");
            Children.Add(lightGrid);

            Hook(_sv, p =>
            {
                _s = Math.Clamp(p.X / SvW, 0, 1);
                _v = 1 - Math.Clamp(p.Y / SvH, 0, 1);
            });
            Hook(_hue, p => _h = Math.Clamp(p.Y / SvH, 0, 0.9999) * 360);
            Hook(_light, p =>
            {
                double w = _light.ActualWidth > 0 ? _light.ActualWidth : SvW + 10 + HueW;
                double l = Math.Clamp(p.X / w, 0, 1);
                ToHsl(Current, out double hh, out double ss, out _);
                var c = FromHsl(hh, ss, l);
                if (ss < 0.001) { ToHsv(c, out _, out _s, out _v); } // gri: ton korunur
                else ToHsv(c, out _h, out _s, out _v);
            });
            Loaded += (s, e) => Layout();
            _light.SizeChanged += (s, e) => Layout();
        }

        static void AutomationSet(FrameworkElement e, string id) => System.Windows.Automation.AutomationProperties.SetAutomationId(e, id);

        public Color Current => FromHsv(_h, _s, _v);

        /// <summary>Dışarıdan renk ver (olay üretmez). Sürükleme sırasında yok sayılır.</summary>
        public void SetColor(Color c)
        {
            if (Dragging) return;
            ToHsv(c, out double h, out _s, out _v);
            if (_s > 0.001 && _v > 0.001) _h = h; // gri/siyahta ton değişmesin
            Layout();
        }

        void Hook(Canvas c, Action<Point> set)
        {
            c.MouseLeftButtonDown += (s, e) =>
            {
                Dragging = true;
                c.CaptureMouse();
                set(e.GetPosition(c)); Layout(); Changing?.Invoke(Current);
                e.Handled = true;
            };
            c.MouseMove += (s, e) =>
            {
                if (!Dragging || !c.IsMouseCaptured) return;
                set(e.GetPosition(c)); Layout(); Changing?.Invoke(Current);
            };
            c.MouseLeftButtonUp += (s, e) =>
            {
                if (!Dragging) return;
                Dragging = false;
                c.ReleaseMouseCapture();
                Committed?.Invoke(Current);
            };
            c.LostMouseCapture += (s, e) =>
            {
                if (!Dragging) return;
                Dragging = false;
                Committed?.Invoke(Current);
            };
        }

        void Layout()
        {
            _svBase.Background = new SolidColorBrush(FromHsv(_h, 1, 1));
            Canvas.SetLeft(_svThumb, _s * SvW - Thumb / 2);
            Canvas.SetTop(_svThumb, (1 - _v) * SvH - Thumb / 2);
            _svThumb.Stroke = _v > 0.6 && _s < 0.4 ? Brushes.Black : Brushes.White;
            Canvas.SetLeft(_hueThumb, -2);
            Canvas.SetTop(_hueThumb, _h / 360 * SvH - 3);

            var cur = Current;
            ToHsl(cur, out double hh, out double ss, out double ll);
            var bar = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
            bar.GradientStops.Add(new GradientStop(Colors.Black, 0));
            bar.GradientStops.Add(new GradientStop(FromHsl(hh, ss, 0.5), 0.5));
            bar.GradientStops.Add(new GradientStop(Colors.White, 1));
            _lightBar.Background = bar;
            double w = _light.ActualWidth > 0 ? _light.ActualWidth : SvW + 10 + HueW;
            Canvas.SetLeft(_lightThumb, ll * w - 7);
            Canvas.SetTop(_lightThumb, 1);
            _lightThumb.Fill = new SolidColorBrush(cur);
            _lightThumb.Stroke = ll > 0.7 ? Brushes.Black : Brushes.White;
        }

        // ---------------- Renk dönüşümleri ----------------
        public static Color FromHsv(double h, double s, double v)
        {
            h = (h % 360 + 360) % 360;
            double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
            double r, g, b;
            if (h < 60) (r, g, b) = (c, x, 0);
            else if (h < 120) (r, g, b) = (x, c, 0);
            else if (h < 180) (r, g, b) = (0, c, x);
            else if (h < 240) (r, g, b) = (0, x, c);
            else if (h < 300) (r, g, b) = (x, 0, c);
            else (r, g, b) = (c, 0, x);
            byte B(double t) => (byte)Math.Round(Math.Clamp(t + m, 0, 1) * 255);
            return Color.FromRgb(B(r), B(g), B(b));
        }

        public static void ToHsv(Color col, out double h, out double s, out double v)
        {
            double r = col.R / 255.0, g = col.G / 255.0, b = col.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            v = max; s = max == 0 ? 0 : d / max; h = 0;
            if (d == 0) return;
            if (max == r) h = 60 * ((g - b) / d % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
            if (h < 0) h += 360;
        }

        static void ToHsl(Color c, out double h, out double s, out double l)
        {
            ToHsv(c, out h, out double sv, out double v);
            l = v * (1 - sv / 2);
            s = l == 0 || l == 1 ? 0 : (v - l) / Math.Min(l, 1 - l);
        }

        static Color FromHsl(double h, double s, double l)
        {
            double v = l + s * Math.Min(l, 1 - l);
            double sv = v == 0 ? 0 : 2 * (1 - l / v);
            return FromHsv(h, sv, v);
        }
    }
}
