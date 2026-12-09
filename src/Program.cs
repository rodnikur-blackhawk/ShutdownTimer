using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using TimerShared;

namespace ShutdownTimer
{
    /// <summary>
    /// Shutdown Timer — shuts the PC down after a set time.
    ///   ShutdownTimer.exe            open the window (a running copy is brought to the front)
    ///   ShutdownTimer.exe --tray     only the tray icon, if a timer is running (used after an update)
    ///   ShutdownTimer.exe --quit     close the running copy (the timer itself stays)
    /// The timer is shared with the DeskFences clock widget (see TimerCore).
    /// </summary>
    public static class Program
    {
        public const string AppName = "Shutdown Timer";
        public const string MessageWindowTitle = "ShutdownTimer.Messages";

        public static readonly bool En = !new[] { "uk", "ru", "be" }.Contains(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
        public static string T(string uk, string en) { return En ? en : uk; }

        [STAThread]
        public static int Main(string[] args)
        {
            string cmd = args.Length > 0 ? args[0].TrimStart('-', '/').ToLowerInvariant() : "show";
            bool first;
            using (var mutex = new Mutex(true, @"Local\ShutdownTimer.Instance", out first))
            {
                if (!first) { Forward(cmd); return 0; }
                if (cmd == "quit") return 0;
                try
                {
                    var app = new TimerApp();
                    return app.Run(cmd);
                }
                catch (Exception ex)
                {
                    Log(ex);
                    MessageBox.Show(ex.Message, AppName, MessageBoxButton.OK, MessageBoxImage.Error);
                    return 1;
                }
            }
        }

        /// <summary>Hands the command to the copy that is already running.</summary>
        static void Forward(string cmd)
        {
            IntPtr h = IntPtr.Zero;
            for (int i = 0; i < 30 && (h = FindWindow(null, MessageWindowTitle)) == IntPtr.Zero; i++) Thread.Sleep(100);
            if (h == IntPtr.Zero) return;
            int pid;
            GetWindowThreadProcessId(h, out pid);
            AllowSetForegroundWindow(pid); // so the running copy may bring its window to the front
            IntPtr text = Marshal.StringToHGlobalUni(cmd);
            try
            {
                var cds = new COPYDATASTRUCT { dwData = new IntPtr(0x5354), cbData = (cmd.Length + 1) * 2, lpData = text };
                SendMessage(h, WM_COPYDATA, IntPtr.Zero, ref cds);
            }
            finally { Marshal.FreeHGlobal(text); }
        }

        public static void Log(Exception ex)
        {
            try
            {
                Directory.CreateDirectory(TimerCore.Dir);
                File.AppendAllText(Path.Combine(TimerCore.Dir, "error.log"), DateTime.Now.ToString("s") + "  " + ex + Environment.NewLine);
            }
            catch { }
        }

        public const int WM_COPYDATA = 0x004A;

        [StructLayout(LayoutKind.Sequential)]
        public struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref COPYDATASTRUCT l);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    }

    // ====================================================================== app: timer + tray + window
    internal sealed class TimerApp : Application
    {
        public static TimerApp Instance { get { return (TimerApp)Current; } }

        public TimerCore Core;
        public bool Light;
        public SolidColorBrush Ink, Ink2, Ink3, Card, Line, Danger;
        public FontFamily UiFont = new FontFamily("Segoe UI Variable Text, Segoe UI");
        public FontFamily IconFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

        TimerWindow window;
        System.Windows.Forms.NotifyIcon tray;
        HwndSource messages;
        DispatcherTimer tick;
        bool told, quitting;
        int trayState = -1;

        public TimerApp() { ShutdownMode = ShutdownMode.OnExplicitShutdown; }

        public int Run(string cmd)
        {
            Startup += delegate { Start(cmd); };
            DispatcherUnhandledException += (s, e) => { Program.Log(e.Exception); e.Handled = true; };
            return base.Run();
        }

        void Start(string cmd)
        {
            LoadTheme();
            Core = new TimerCore { Comment = Program.T("Shutdown Timer: комп’ютер вимикається за таймером", "Shutdown Timer: the PC shuts down on schedule") };

            var p = new HwndSourceParameters(Program.MessageWindowTitle) { Width = 0, Height = 0, WindowStyle = 0, ParentWindow = new IntPtr(-3) /*HWND_MESSAGE*/ };
            messages = new HwndSource(p);
            messages.AddHook(MessageHook);

            tray = new System.Windows.Forms.NotifyIcon { Text = Program.AppName, Visible = true };
            tray.MouseUp += (s, e) =>
            {
                if (e.Button == System.Windows.Forms.MouseButtons.Left) ShowWindow();
                else if (e.Button == System.Windows.Forms.MouseButtons.Right) ShowTrayMenu();
            };
            UpdateTray();

            tick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
            tick.Tick += delegate
            {
                Core.Tick();
                UpdateTray();
                if (window != null) window.Refresh();
                if (!Core.Active && (window == null || !window.IsVisible)) Quit(); // nothing left to do in the background
            };
            tick.Start();

            Handle(cmd);
        }

        IntPtr MessageHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Program.WM_COPYDATA)
            {
                var cds = (Program.COPYDATASTRUCT)Marshal.PtrToStructure(lParam, typeof(Program.COPYDATASTRUCT));
                if (cds.dwData == new IntPtr(0x5354) && cds.lpData != IntPtr.Zero)
                {
                    string cmd = Marshal.PtrToStringUni(cds.lpData).TrimEnd('\0');
                    Dispatcher.BeginInvoke(new Action(() => Handle(cmd)));
                }
                handled = true;
                return new IntPtr(1);
            }
            return IntPtr.Zero;
        }

        void Handle(string cmd)
        {
            switch (cmd)
            {
                case "tray": if (!Core.Active) Quit(); break;
                case "quit": quitting = true; Quit(); break;
                case "pause": Core.Pause(); Changed(); break;
                case "resume": Core.Resume(); Changed(); break;
                case "cancel": Core.Cancel(); Changed(); break;
                default: ShowWindow(); break;
            }
        }

        public void Changed()
        {
            UpdateTray();
            if (window != null) window.Refresh();
        }

        public void ShowWindow()
        {
            if (window == null)
            {
                window = new TimerWindow(this);
                window.Closed += delegate { window = null; };
            }
            if (!window.IsVisible) window.Show();
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
        }

        /// <summary>The window was closed: a running timer keeps working from the tray.</summary>
        public void WindowClosed()
        {
            if (!Core.Active) { Quit(); return; }
            if (!told)
            {
                told = true;
                tray.ShowBalloonTip(5000, Program.AppName,
                    Program.T("Таймер працює далі. Значок у треї — щоб відкрити, поставити на паузу або скасувати.",
                              "The timer keeps running. Use the tray icon to open, pause or cancel it."),
                    System.Windows.Forms.ToolTipIcon.None);
            }
        }

        /// <summary>Exit from the tray menu: without DeskFences running nobody would shut the PC down, so the timer is cancelled.</summary>
        void ExitFromMenu()
        {
            if (Core.Active && FindWindow(null, "DeskFencesMessages") == IntPtr.Zero)
            {
                var r = MessageBox.Show(Program.T("Таймер вимкнення ще працює. Скасувати його й закрити Shutdown Timer?",
                                                  "The shutdown timer is still running. Cancel it and close Shutdown Timer?"),
                                        Program.AppName, MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (r != MessageBoxResult.Yes) return;
                Core.Cancel();
            }
            quitting = true;
            Quit();
        }

        public bool Quitting { get { return quitting; } }

        void Quit()
        {
            quitting = true;
            if (tick != null) tick.Stop();
            if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
            if (window != null) { try { window.Close(); } catch { } }
            Shutdown();
        }

        // ------------------------------------------------------------------ tray
        void UpdateTray()
        {
            if (tray == null) return;
            int state = Core.Paused ? 1 : 0;
            if (state != trayState)
            {
                trayState = state;
                var old = tray.Icon;
                tray.Icon = IconPainter.CreateIcon(System.Windows.Forms.SystemInformation.SmallIconSize.Width, Core.Paused);
                if (old != null) { DestroyIcon(old.Handle); old.Dispose(); }
            }
            string text = !Core.Active ? Program.T("Таймер не запущено", "No timer running")
                : Core.Paused ? Program.T("На паузі · ", "Paused · ") + TimerCore.Format(Core.Left)
                : Program.T("Вимкнення через ", "Shutdown in ") + TimerCore.Format(Core.Left) + Program.T(" (о ", " (at ") + Core.EndLocal.ToString("HH:mm") + ")";
            text = Program.AppName + "\n" + text;
            if (text.Length > 63) text = text.Substring(0, 63);
            if (tray.Text != text) tray.Text = text;
        }

        void ShowTrayMenu()
        {
            var m = new ContextMenu();
            var open = MI(Program.T("Відкрити", "Open"), "", ShowWindow);
            open.FontWeight = FontWeights.SemiBold;
            m.Items.Add(open);
            if (Core.Active)
            {
                m.Items.Add(new Separator());
                if (Core.Paused) m.Items.Add(MI(Program.T("Продовжити", "Resume"), "", () => { Core.Resume(); Changed(); }));
                else m.Items.Add(MI(Program.T("Пауза", "Pause"), "", () => { Core.Pause(); Changed(); }));
                m.Items.Add(MI(Program.T("Скасувати таймер", "Cancel timer"), "", () => { Core.Cancel(); Changed(); }));
            }
            m.Items.Add(new Separator());
            var quick = MI(Program.T("Вимкнути через", "Shut down in"), "", null);
            foreach (int min in new[] { 15, 30, 60, 90, 120, 180 })
            {
                int v = min;
                quick.Items.Add(MI(TimerWindow.PresetText(v), null, () => { Core.Start(TimeSpan.FromMinutes(v)); Changed(); }));
            }
            m.Items.Add(quick);
            m.Items.Add(new Separator());
            m.Items.Add(MI(Program.T("Вийти", "Exit"), null, ExitFromMenu));
            m.Placement = PlacementMode.MousePoint;
            m.Opened += delegate
            {
                var src = PresentationSource.FromVisual(m) as HwndSource;
                if (src != null) SetForegroundWindow(src.Handle); // lets a click elsewhere close the menu
            };
            m.IsOpen = true;
        }

        MenuItem MI(string header, string glyph, Action click)
        {
            var m = new MenuItem { Header = header };
            if (!string.IsNullOrEmpty(glyph)) m.Icon = new TextBlock { Text = glyph, FontFamily = IconFont, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            if (click != null) m.Click += delegate { click(); };
            return m;
        }

        // ------------------------------------------------------------------ theme (the same look as DeskFences)
        void LoadTheme()
        {
            Light = SystemLight();
            Ink = Solid(Light ? 0xE4 : 0xFF, Light ? 0 : 255);
            Ink2 = Solid(Light ? 0x9E : 0xC8, Light ? 0 : 255);
            Ink3 = Solid(Light ? 0x72 : 0x8A, Light ? 0 : 255);
            Card = Frozen(Light ? Color.FromRgb(0xFB, 0xFB, 0xFB) : Color.FromRgb(0x2B, 0x2B, 0x2B));
            Line = Frozen(Light ? Color.FromRgb(0xE5, 0xE5, 0xE5) : Color.FromRgb(0x3A, 0x3A, 0x3A));
            Danger = Frozen(Light ? Color.FromRgb(0xC4, 0x2B, 0x1C) : Color.FromRgb(0xFF, 0x99, 0xA4));

            string xaml;
            using (var s = typeof(TimerApp).Assembly.GetManifestResourceStream("ShutdownTimer.Theme.xaml"))
            using (var r = new StreamReader(s)) xaml = r.ReadToEnd();
            if (Light) xaml = ToLightTheme(xaml);
            var rd = (ResourceDictionary)XamlReader.Parse(xaml);
            Resources.MergedDictionaries.Clear();
            Resources.MergedDictionaries.Add(rd);
            Color c = ReadAccent();
            Resources["AccentBrush"] = Frozen(c);
        }

        static string ToLightTheme(string x)
        {
            x = x.Replace("#FF2C2C2C", "#FFF9F9F9").Replace("#FF2B2B2B", "#FFF9F9F9").Replace("#CC1E1E1E", "@FOCUS_BG@"); // focused text field: white, like Windows (kept out of the overlay swap below)
            x = System.Text.RegularExpressions.Regex.Replace(x, "#([0-9A-Fa-f]{2})FFFFFF\\b", "#${1}000000");
            x = x.Replace("Value=\"Black\"", "Value=\"@INK_ON_ACCENT@\"").Replace("Value=\"White\"", "Value=\"#E4000000\"")
                 .Replace("@INK_ON_ACCENT@", "White").Replace("@FOCUS_BG@", "#FFFFFFFF");
            return x;
        }

        static bool SystemLight()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return k != null && k.GetValue("AppsUseLightTheme") is int && (int)k.GetValue("AppsUseLightTheme") == 1;
            }
            catch { return false; }
        }

        Color ReadAccent()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent"))
                {
                    var pal = k == null ? null : k.GetValue("AccentPalette") as byte[];
                    if (pal != null && pal.Length >= 32) return Light ? Color.FromRgb(pal[16], pal[17], pal[18]) : Color.FromRgb(pal[4], pal[5], pal[6]);
                }
            }
            catch { }
            return Light ? Color.FromRgb(0x00, 0x5F, 0xB8) : Color.FromRgb(0x4C, 0xC2, 0xFF);
        }

        static SolidColorBrush Solid(int a, int v) { return Frozen(Color.FromArgb((byte)a, (byte)v, (byte)v, (byte)v)); }
        static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    }
}
