using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Tessa
{
    // Temaya uyan küçük onay penceresi. Varsayılan (Enter/Esc) her zaman "Vazgeç".
    static class Confirm
    {
        public static bool Ask(Window owner, string message, string yesText, string noText = "Vazgeç")
        {
            Brush R(string key, Brush fallback) => owner.TryFindResource(key) as Brush ?? fallback;
            var bg = R("CardBg", Brushes.White);
            var fg = R("Fg", Brushes.Black);
            var btnBg = R("BtnBg", Brushes.LightGray);
            var line = R("Line", Brushes.Gray);

            var win = new Window
            {
                Owner = owner,
                Title = "Tessa",
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize,
                SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ShowInTaskbar = false,
                Topmost = true,
            };

            Button Btn(string text)
            {
                var b = new Button
                {
                    Content = text,
                    MinWidth = 96,
                    Padding = new Thickness(14, 6, 14, 6),
                    Margin = new Thickness(8, 0, 0, 0),
                    Foreground = fg,
                    Background = btnBg,
                    BorderBrush = line,
                    Cursor = Cursors.Hand,
                };
                return b;
            }

            var yes = Btn(yesText);
            var no = Btn(noText);
            no.IsDefault = true;
            no.IsCancel = true;
            yes.Click += (s, e) => win.DialogResult = true;
            no.Click += (s, e) => win.DialogResult = false;

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 16, 0, 0),
            };
            buttons.Children.Add(yes);
            buttons.Children.Add(no);

            var panel = new StackPanel();
            panel.Children.Add(new TextBlock
            {
                Text = message,
                Foreground = fg,
                FontSize = 14,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 360,
            });
            panel.Children.Add(buttons);

            win.Content = new Border
            {
                Background = bg,
                BorderBrush = line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(20),
                Margin = new Thickness(10),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, Opacity = 0.35, ShadowDepth = 0 },
                Child = panel,
            };
            win.Loaded += (s, e) => no.Focus();
            win.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) win.DragMove(); };

            return win.ShowDialog() == true;
        }
    }
}
