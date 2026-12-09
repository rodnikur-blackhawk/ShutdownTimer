using System;
using System.ComponentModel;
using System.Windows.Documents;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TimerShared;

namespace ShutdownTimer
{
    /// <summary>
    /// The main window: while a timer runs, a card with the time left, Pause / Resume and Cancel;
    /// below it, hours and minutes (or a preset) and Start.
    /// </summary>
    internal sealed class TimerWindow : Window
    {
        readonly TimerApp app;
        readonly Border statusCard;
        readonly TextBlock bigTime, statusLine, when;
        readonly Button pauseButton, startButton;
        TextBox hours, minutes;
        int total = 60; // minutes to set
        bool updating;

        public TimerWindow(TimerApp app)
        {
            this.app = app;
            Title = Program.AppName;
            Width = 440;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(app.Light ? Color.FromRgb(0xF3, 0xF3, 0xF3) : Color.FromRgb(0x20, 0x20, 0x20));
            FontFamily = app.UiFont;
            FontSize = 14;
            Foreground = app.Ink;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            Icon = Bitmap(IconPainter.Render(64));

            var root = new StackPanel { Margin = new Thickness(24, 20, 24, 24) };

            // ---- header
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
            var logo = new Image { Source = Bitmap(IconPainter.Render(80)), Width = 40, Height = 40, Margin = new Thickness(0, 0, 14, 0) };
            DockPanel.SetDock(logo, Dock.Left);
            head.Children.Add(logo);
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            names.Children.Add(new TextBlock { Text = Program.AppName, FontSize = 20, FontWeight = FontWeights.SemiBold, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") });
            names.Children.Add(new TextBlock { Text = Program.T("Вимкнення комп’ютера за таймером", "Shut the PC down on a timer"), Foreground = app.Ink2, FontSize = 13 });
            head.Children.Add(names);
            root.Children.Add(head);

            // ---- running timer
            var status = new StackPanel();
            status.Children.Add(new TextBlock { Text = Program.T("До вимкнення", "Shutdown in"), Foreground = app.Ink2, FontSize = 13 });
            bigTime = new TextBlock { FontSize = 48, FontWeight = FontWeights.Light, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"), Margin = new Thickness(0, -4, 0, 0) };
            Typography.SetNumeralAlignment(bigTime, FontNumeralAlignment.Tabular);
            status.Children.Add(bigTime);
            statusLine = new TextBlock { Foreground = app.Ink2, FontSize = 13, Margin = new Thickness(0, -2, 0, 14) };
            status.Children.Add(statusLine);
            var sb = new Grid();
            sb.ColumnDefinitions.Add(new ColumnDefinition());
            sb.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            sb.ColumnDefinitions.Add(new ColumnDefinition());
            pauseButton = Btn("", "SubtleButton", () => { if (app.Core.Paused) app.Core.Resume(); else app.Core.Pause(); app.Changed(); });
            var cancelTimer = Btn(Program.T("Скасувати таймер", "Cancel timer"), "SubtleButton", () => { app.Core.Cancel(); app.Changed(); });
            Grid.SetColumn(cancelTimer, 2);
            sb.Children.Add(pauseButton);
            sb.Children.Add(cancelTimer);
            status.Children.Add(sb);
            statusCard = CardOf(status);
            statusCard.Margin = new Thickness(0, 0, 0, 12);
            root.Children.Add(statusCard);

            // ---- set a timer
            var set = new StackPanel();
            set.Children.Add(new TextBlock { Text = Program.T("Вимкнути комп’ютер через:", "Shut down the PC in:"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
            var spin = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            spin.Children.Add(Spinner(out hours, Program.T("год", "h"), d => SetTotal(total + d * 60)));
            spin.Children.Add(new FrameworkElement { Width = 16 });
            spin.Children.Add(Spinner(out minutes, Program.T("хв", "min"), d => SetTotal(total + d * 5)));
            set.Children.Add(spin);

            var presets = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
            foreach (var p in new[] { 15, 30, 45, 60, 90, 120, 180 })
            {
                int v = p;
                var b = Btn(PresetText(v), "SubtleButton", () => SetTotal(v));
                b.Height = 28; b.FontSize = 12; b.Padding = new Thickness(10, 0, 10, 0); b.Margin = new Thickness(3);
                presets.Children.Add(b);
            }
            set.Children.Add(presets);
            when = new TextBlock { Foreground = app.Ink2, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 14) };
            set.Children.Add(when);
            startButton = Btn(Program.T("Запустити", "Start"), "AccentButton", StartTimer);
            startButton.IsDefault = true;
            startButton.Height = 34;
            set.Children.Add(startButton);
            root.Children.Add(CardOf(set));

            Content = root;

            TextChangedEventHandler typed = delegate
            {
                if (updating) return;
                int h, m;
                int.TryParse(hours.Text, out h);
                int.TryParse(minutes.Text, out m);
                total = Math.Max(0, Math.Min(99, h)) * 60 + Math.Max(0, Math.Min(59, m));
                RefreshWhen();
            };
            hours.TextChanged += typed;
            minutes.TextChanged += typed;

            if (app.Core.Active) total = Math.Max(1, (int)Math.Ceiling(app.Core.Left.TotalMinutes));
            SetTotal(total);
            Refresh();

            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { Close(); e.Handled = true; }
                else if (e.Key == Key.Enter) { StartTimer(); e.Handled = true; }
            };
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                int dark = app.Light ? 0 : 1;
                DwmSetWindowAttribute(h, 20, ref dark, 4); // title bar in the app's theme
            };
            Loaded += delegate { hours.Focus(); hours.SelectAll(); };
        }

        public static string PresetText(int v)
        {
            if (v < 60) return v + Program.T(" хв", " min");
            if (v % 60 == 0) return (v / 60) + Program.T(" год", " h");
            return (v / 60) + Program.T(" год ", " h ") + (v % 60) + Program.T(" хв", " min");
        }

        void StartTimer()
        {
            if (total <= 0) return;
            app.Core.Start(TimeSpan.FromMinutes(total));
            app.Changed();
        }

        void SetTotal(int v)
        {
            total = Math.Max(0, Math.Min(99 * 60 + 59, v));
            updating = true;
            string h = (total / 60).ToString(), m = (total % 60).ToString("00");
            if (hours.Text != h) hours.Text = h;
            if (minutes.Text != m) minutes.Text = m;
            updating = false;
            RefreshWhen();
        }

        void RefreshWhen()
        {
            startButton.IsEnabled = total > 0;
            startButton.Opacity = total > 0 ? 1 : 0.5;
            when.Text = total > 0
                ? Program.T("Вимкнеться о ", "Shuts down at ") + DateTime.Now.AddMinutes(total).ToString(total >= 24 * 60 ? "dd.MM HH:mm" : "HH:mm")
                : Program.T("Задайте, через скільки вимкнути комп’ютер", "Set when the PC should shut down");
        }

        /// <summary>Every second and after every change (here, in the tray or in DeskFences).</summary>
        public void Refresh()
        {
            var c = app.Core;
            statusCard.Visibility = c.Active ? Visibility.Visible : Visibility.Collapsed;
            startButton.Content = c.Active ? Program.T("Перезапустити з цим часом", "Restart with this time") : Program.T("Запустити", "Start");
            if (!c.Active) return;
            string t = TimerCore.Format(c.Left);
            if (bigTime.Text != t) bigTime.Text = t;
            bigTime.Foreground = c.Final ? app.Danger : c.Paused ? app.Ink2 : app.Ink;
            statusLine.Text = c.Paused ? Program.T("На паузі", "Paused")
                : c.Final ? Program.T("Windows вимикає комп’ютер — ще можна скасувати", "Windows is shutting down — you can still cancel")
                : Program.T("Вимкнеться о ", "Shuts down at ") + c.EndLocal.ToString("HH:mm");
            var content = ButtonContent(c.Paused ? "" : "", c.Paused ? Program.T("Продовжити", "Resume") : Program.T("Пауза", "Pause"));
            pauseButton.Content = content;
            Title = c.Paused ? Program.AppName : t + " — " + Program.AppName;
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (app.Quitting) return;
            // Closing only hides the window: the timer (if any) keeps running in the tray.
            e.Cancel = true;
            Hide();
            app.WindowClosed();
        }

        // ------------------------------------------------------------------ controls
        Border CardOf(UIElement child)
        {
            return new Border { Background = app.Card, BorderBrush = app.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(18, 16, 18, 18), Child = child };
        }

        Button Btn(string text, string style, Action click)
        {
            var b = new Button { Content = text, Height = 32 };
            b.SetResourceReference(StyleProperty, style);
            b.Click += delegate { click(); };
            return b;
        }

        object ButtonContent(string glyph, string text)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = glyph, FontFamily = app.IconFont, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            return sp;
        }

        /// <summary>A number field with − / + buttons; the wheel and the arrow keys change it too.</summary>
        FrameworkElement Spinner(out TextBox box, string unit, Action<int> step)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var b = new TextBox { Width = 64, FontSize = 24, TextAlignment = TextAlignment.Center, Padding = new Thickness(4, 2, 4, 2), Margin = new Thickness(6, 0, 6, 0), MaxLength = 2 };
            b.PreviewTextInput += (s, e) => { foreach (char ch in e.Text) if (!char.IsDigit(ch)) e.Handled = true; };
            DataObject.AddPastingHandler(b, (s, e) => e.CancelCommand());
            b.PreviewMouseWheel += (s, e) => { step(e.Delta > 0 ? 1 : -1); e.Handled = true; };
            b.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Up) { step(1); e.Handled = true; }
                else if (e.Key == Key.Down) { step(-1); e.Handled = true; }
            };
            b.GotKeyboardFocus += delegate { b.SelectAll(); };
            sp.Children.Add(SpinButton("", () => step(-1)));
            sp.Children.Add(b);
            sp.Children.Add(SpinButton("", () => step(1)));
            sp.Children.Add(new TextBlock { Text = unit, FontSize = 13, Foreground = app.Ink2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) });
            box = b;
            return sp;
        }

        static Button SpinButton(string glyph, Action click)
        {
            var b = new Button { Content = glyph, Width = 32, Height = 32 };
            b.SetResourceReference(StyleProperty, "IconButton");
            b.Click += delegate { click(); };
            return b;
        }

        static BitmapSource Bitmap(System.Drawing.Bitmap bmp)
        {
            using (bmp)
            {
                var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                try
                {
                    var src = BitmapSource.Create(bmp.Width, bmp.Height, 96, 96, PixelFormats.Bgra32, null, data.Scan0, data.Stride * bmp.Height, data.Stride);
                    src.Freeze();
                    return src;
                }
                finally { bmp.UnlockBits(data); }
            }
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    }
}
