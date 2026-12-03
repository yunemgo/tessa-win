using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Tessa
{
    /// <summary>Flip saat renkleri: kaynak anahtarları (DynamicResource). Ada temanın anahtarlarını, tam ekran pencere kendi anahtarlarını verir.</summary>
    sealed class FlipKeys
    {
        public string Card = "BtnBg", Fg = "Fg", Split = "IslandBg", Sep = "SubFg";
        /// <summary>Minimal: kart ve ayırma çizgisi yok, ince yazı.</summary>
        public bool Minimal;
    }

    /// <summary>
    /// Tek flip rakam. Değişince eski rakamın üst yarısı aşağı katlanır, sonra yeni rakamın alt yarısı açılır.
    /// Süre Look.Ms (Ayarlar > Animasyon); "Kapalı"da rakam anında değişir.
    /// </summary>
    sealed class FlipDigit : Grid
    {
        const double W = 46, H = 66;
        readonly TextBlock _topStatic, _botStatic, _topFlip, _botFlip;
        readonly FrameworkElement _topFlipHost, _botFlipHost;
        readonly ScaleTransform _topScale = new ScaleTransform(1, 1), _botScale = new ScaleTransform(1, 0);
        char _value = ' ';

        public FlipDigit(FlipKeys k)
        {
            Width = W; Height = H;
            Margin = new Thickness(2, 0, 2, 0);
            (var t1, _topStatic) = Half(k, top: true);
            (var b1, _botStatic) = Half(k, top: false);
            (var t2, _topFlip) = Half(k, top: true);
            (var b2, _botFlip) = Half(k, top: false);
            _topFlipHost = t2; _botFlipHost = b2;
            t2.RenderTransformOrigin = new Point(0.5, 1); t2.RenderTransform = _topScale;
            b2.RenderTransformOrigin = new Point(0.5, 0); b2.RenderTransform = _botScale;
            t2.Visibility = b2.Visibility = Visibility.Hidden;
            Children.Add(t1); Children.Add(b1); Children.Add(t2); Children.Add(b2);
            if (!k.Minimal)
            {
                var line = new Rectangle { Height = 1.5, VerticalAlignment = VerticalAlignment.Center };
                line.SetResourceReference(Shape.FillProperty, k.Split);
                Children.Add(line);
            }
        }

        static (FrameworkElement, TextBlock) Half(FlipKeys k, bool top)
        {
            var tb = new TextBlock
            {
                FontSize = H * 0.74, FontWeight = k.Minimal ? FontWeights.Light : FontWeights.SemiBold,
                FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, k.Fg);
            // Rakam tam kart boyunda ortalanır; yarım kart onun üst ya da alt yarısını gösterir
            var inner = new Grid { Height = H, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, top ? 0 : -H / 2, 0, 0) };
            inner.Children.Add(tb);
            var b = new Border
            {
                // Üst yarı biraz uzun: iki yarının birleştiği yerde ince ek yeri görünmesin (flip stillerinde çizgi zaten üstünde)
                Height = top ? H / 2 + 0.75 : H / 2, VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom,
                CornerRadius = top ? new CornerRadius(8, 8, 0, 0) : new CornerRadius(0, 0, 8, 8),
                ClipToBounds = true, Child = inner,
            };
            if (!k.Minimal) b.SetResourceReference(Border.BackgroundProperty, k.Card);
            return (b, tb);
        }

        public void Set(char c, bool animate)
        {
            if (c == _value) return;
            char old = _value;
            _value = c;
            int ms = Look.Ms(150);
            if (!animate || ms <= 0 || old == ' ')
            {
                _topStatic.Text = _botStatic.Text = c.ToString();
                _topFlipHost.Visibility = _botFlipHost.Visibility = Visibility.Hidden;
                _topScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                _botScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                return;
            }
            // Arkada: üstte yeni, altta eski. Önde: eski üst katlanır, sonra yeni alt açılır.
            _topStatic.Text = c.ToString();
            _botStatic.Text = old.ToString();
            _topFlip.Text = old.ToString();
            _botFlip.Text = c.ToString();
            _topFlipHost.Visibility = _botFlipHost.Visibility = Visibility.Visible;
            _botScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _botScale.ScaleY = 0;
            var d = TimeSpan.FromMilliseconds(ms);
            var a1 = new DoubleAnimation(1, 0, d) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
            var a2 = new DoubleAnimation(0, 1, d) { BeginTime = d, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            a2.Completed += (s, e) =>
            {
                if (_value != c) return; // arada yeni değer geldi
                _botStatic.Text = c.ToString();
                _topFlipHost.Visibility = _botFlipHost.Visibility = Visibility.Hidden;
            };
            _topScale.BeginAnimation(ScaleTransform.ScaleYProperty, a1);
            _botScale.BeginAnimation(ScaleTransform.ScaleYProperty, a2);
        }
    }

    /// <summary>DD:SS ya da (1 saatten uzunsa) SS:DD:SS flip saat. Boyut: dışarıdaki Viewbox ölçekler.</summary>
    sealed class FlipClock : StackPanel
    {
        readonly FlipKeys _k;
        readonly List<FlipDigit> _digits = new List<FlipDigit>();
        bool _hours;
        bool _built;

        public FlipClock(FlipKeys k)
        {
            _k = k;
            Orientation = Orientation.Horizontal;
            HorizontalAlignment = HorizontalAlignment.Center;
            VerticalAlignment = VerticalAlignment.Center;
        }

        void Build(bool hours)
        {
            Children.Clear(); _digits.Clear();
            _hours = hours; _built = true;
            int groups = hours ? 3 : 2;
            for (int g = 0; g < groups; g++)
            {
                if (g > 0) Children.Add(Colon());
                for (int i = 0; i < 2; i++) { var d = new FlipDigit(_k); _digits.Add(d); Children.Add(d); }
            }
        }

        FrameworkElement Colon()
        {
            var p = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 5, 0) };
            for (int i = 0; i < 2; i++)
            {
                var e = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, i == 0 ? 0 : 14, 0, 0) };
                e.SetResourceReference(Shape.FillProperty, _k.Sep);
                p.Children.Add(e);
            }
            return p;
        }

        public void SetTime(TimeSpan t, bool animate)
        {
            if (t < TimeSpan.Zero) t = TimeSpan.Zero;
            int total = (int)Math.Ceiling(t.TotalSeconds - 0.0001);
            int h = total / 3600, m = total / 60 % 60, s = total % 60;
            bool hours = h > 0;
            if (!_built || hours != _hours) { Build(hours); animate = false; }
            string txt = hours ? $"{Math.Min(h, 99):00}{m:00}{s:00}" : $"{m:00}{s:00}";
            for (int i = 0; i < _digits.Count; i++) _digits[i].Set(txt[i], animate);
        }
    }
}
