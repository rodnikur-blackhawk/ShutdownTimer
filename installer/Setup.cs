using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace ShutdownTimer.Setup
{
    /// <summary>
    /// ShutdownTimerSetup.exe — installs Shutdown Timer for the current user (no administrator rights) and, copied
    /// into the install folder as Uninstall.exe, removes it again. The app itself is embedded as a resource.
    ///   ShutdownTimerSetup.exe            install / update (window)
    ///   ShutdownTimerSetup.exe /S         install silently
    ///   Uninstall.exe /uninstall [/S]     remove (window / silently)
    /// A running timer survives an update; uninstalling leaves the timer to DeskFences, if that is installed.
    /// </summary>
    public static class Program
    {
        public const string AppName = "Shutdown Timer";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ShutdownTimer";

        public static string InstallDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName); } }
        public static string AppExe { get { return Path.Combine(InstallDir, "ShutdownTimer.exe"); } }
        public static string UninstallExe { get { return Path.Combine(InstallDir, "Uninstall.exe"); } }
        static string StartMenuLink { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk"); } }
        static string DesktopLink { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk"); } }
        public static string Version { get { return Assembly.GetExecutingAssembly().GetName().Version.ToString(3); } }

        public static readonly bool En = !new[] { "uk", "ru", "be" }.Contains(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
        public static string T(string uk, string en) { return En ? en : uk; }

        public static bool IsInstalled { get { return File.Exists(AppExe); } }

        [STAThread]
        public static int Main(string[] args)
        {
            bool uninstall = args.Any(a => a.Equals("/uninstall", StringComparison.OrdinalIgnoreCase));
            bool silent = args.Any(a => a.Equals("/S", StringComparison.OrdinalIgnoreCase) || a.Equals("/quiet", StringComparison.OrdinalIgnoreCase));
            try
            {
                if (uninstall && RunFromTempCopy(args)) return 0;
                if (silent)
                {
                    if (uninstall) Uninstall(null); else Install(false, false, null);
                    return 0;
                }
                var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                return app.Run(new SetupWindow(uninstall));
            }
            catch (Exception ex)
            {
                if (!silent) MessageBox.Show(ex.Message, AppName, MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }

        // ================================================================== install
        public static void Install(bool desktopLink, bool launch, Action<string> status)
        {
            Say(status, T("Закриваю Shutdown Timer…", "Closing Shutdown Timer…"));
            bool wasRunning = StopApp();

            Say(status, T("Копіюю файли…", "Copying files…"));
            Directory.CreateDirectory(InstallDir);
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ShutdownTimer.Payload.exe"))
            using (var f = File.Create(AppExe))
                s.CopyTo(f);
            string self = Assembly.GetExecutingAssembly().Location;
            if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(UninstallExe), StringComparison.OrdinalIgnoreCase))
                File.Copy(self, UninstallExe, true);

            Say(status, T("Додаю в меню «Пуск»…", "Adding to Start…"));
            string description = T("Вимкнення комп’ютера за таймером", "Shut the PC down on a timer");
            CreateShortcut(StartMenuLink, AppExe, description);
            if (desktopLink) CreateShortcut(DesktopLink, AppExe, description);

            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", AppName);
                k.SetValue("DisplayVersion", Version);
                k.SetValue("Publisher", "BlackHawk Ltd");
                k.SetValue("DisplayIcon", "\"" + AppExe + "\",0");
                k.SetValue("InstallLocation", InstallDir);
                k.SetValue("UninstallString", "\"" + UninstallExe + "\" /uninstall");
                k.SetValue("QuietUninstallString", "\"" + UninstallExe + "\" /uninstall /S");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                long bytes = new DirectoryInfo(InstallDir).GetFiles().Sum(fi => fi.Length);
                k.SetValue("EstimatedSize", (int)(bytes / 1024), RegistryValueKind.DWord);
            }

            if (launch) Start("");
            else if (wasRunning) Start("--tray"); // a running timer goes on in the tray of the new version
        }

        static void Start(string args)
        {
            Process.Start(new ProcessStartInfo(AppExe, args) { UseShellExecute = true, WorkingDirectory = InstallDir });
        }

        // ================================================================== uninstall
        public static void Uninstall(Action<string> status)
        {
            Say(status, T("Закриваю Shutdown Timer…", "Closing Shutdown Timer…"));
            StopApp();

            Say(status, T("Видаляю програму…", "Removing the app…"));
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
            try { if (File.Exists(StartMenuLink)) File.Delete(StartMenuLink); } catch { }
            try { if (File.Exists(DesktopLink) && LinkPointsInto(DesktopLink)) File.Delete(DesktopLink); } catch { }

            RemoveInstallDir();
        }

        // ================================================================== uninstaller copy in %TEMP%
        // Uninstall.exe cannot delete the folder it runs from. As Inno Setup and NSIS do, it starts a copy of itself
        // from %TEMP% and exits; the copy waits for it, then removes the whole folder. Leftover copies from earlier
        // uninstalls are cleaned up by the next one.
        const string TempPrefix = "ShutdownTimer-uninstall-";

        static bool RunFromTempCopy(string[] args)
        {
            int i = Array.FindIndex(args, a => a.Equals("/waitpid", StringComparison.OrdinalIgnoreCase));
            if (i >= 0)
            {
                int pid;
                if (i + 1 < args.Length && int.TryParse(args[i + 1], out pid))
                    try { using (var p = Process.GetProcessById(pid)) p.WaitForExit(15000); } catch { }
                CleanOldTempCopies();
                return false;
            }
            string self = Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
            if (!self.StartsWith(Path.GetFullPath(InstallDir) + "\\", StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                string copy = Path.Combine(Path.GetTempPath(), TempPrefix + Guid.NewGuid().ToString("N").Substring(0, 8) + ".exe");
                File.Copy(self, copy, true);
                string a = string.Join(" ", args.Select(x => "\"" + x + "\"")) + " /waitpid " + Process.GetCurrentProcess().Id;
                Process.Start(new ProcessStartInfo(copy, a) { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
                return true;
            }
            catch { return false; } // no copy: uninstall from here, the folder stays with Uninstall.exe in it
        }

        static void CleanOldTempCopies()
        {
            string self = Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
            try
            {
                foreach (var f in Directory.GetFiles(Path.GetTempPath(), TempPrefix + "*.exe"))
                    if (!string.Equals(Path.GetFullPath(f), self, StringComparison.OrdinalIgnoreCase)) try { File.Delete(f); } catch { }
            }
            catch { }
        }

        static void RemoveInstallDir()
        {
            if (!Directory.Exists(InstallDir)) return;
            try { Directory.Delete(InstallDir, true); return; } catch { }
            // Fallback when run from the folder itself: everything but the running Uninstall.exe goes.
            foreach (var f in Directory.GetFiles(InstallDir)) try { File.Delete(f); } catch { }
        }

        /// <summary>Asks the running copy to close (the timer itself is kept), then makes sure it is gone. True if it was running.</summary>
        static bool StopApp()
        {
            var running = Process.GetProcessesByName("ShutdownTimer");
            if (running.Length == 0) return false;
            if (File.Exists(AppExe))
            {
                try { using (var p = Process.Start(new ProcessStartInfo(AppExe, "--quit") { UseShellExecute = false })) p.WaitForExit(5000); } catch { }
            }
            var until = DateTime.Now.AddSeconds(6);
            while (DateTime.Now < until && Process.GetProcessesByName("ShutdownTimer").Any(p => !p.HasExited)) Thread.Sleep(150);
            foreach (var p in Process.GetProcessesByName("ShutdownTimer")) { try { p.Kill(); p.WaitForExit(3000); } catch { } }
            return true;
        }

        static void Say(Action<string> status, string text) { if (status != null) status(text); }

        // ================================================================== shell helpers
        static void CreateShortcut(string lnk, string target, string description)
        {
            var link = (IShellLinkW)new CShellLink();
            link.SetPath(target);
            link.SetWorkingDirectory(Path.GetDirectoryName(target));
            link.SetDescription(description);
            link.SetIconLocation(target, 0);
            Directory.CreateDirectory(Path.GetDirectoryName(lnk));
            ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(lnk, true);
        }

        /// <summary>Only our own desktop shortcut is removed, not a file the user happened to name the same.</summary>
        static bool LinkPointsInto(string lnk)
        {
            var link = (IShellLinkW)new CShellLink();
            ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Load(lnk, 0);
            var sb = new StringBuilder(1024);
            link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
            return sb.ToString().StartsWith(InstallDir, StringComparison.OrdinalIgnoreCase);
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class CShellLink { }

        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int cch, IntPtr fd, int flags);
            void GetIDList(out IntPtr pidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int cch);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short hotkey);
            void SetHotkey(short hotkey);
            void GetShowCmd(out int cmd);
            void SetShowCmd(int cmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int cch, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, int reserved);
            void Resolve(IntPtr hwnd, int flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }
    }

    // ====================================================================== window
    internal sealed class SetupWindow : Window
    {
        readonly bool light;
        readonly Brush fg, fg2, card, accent, accentFg, line;
        readonly StackPanel body, buttons;
        readonly TextBlock status;
        bool busy;

        public SetupWindow(bool uninstall)
        {
            light = SystemLight();
            fg = Solid(light ? "#1B1B1B" : "#FFFFFF");
            fg2 = Solid(light ? "#5C5C5C" : "#C5C5C5");
            card = Solid(light ? "#FFFFFF" : "#2B2B2B");
            line = Solid(light ? "#E5E5E5" : "#3A3A3A");
            accent = Solid(light ? "#005FB8" : "#4CC2FF");
            accentFg = Solid(light ? "#FFFFFF" : "#000000");

            Title = uninstall ? Program.T("Видалення Shutdown Timer", "Uninstall Shutdown Timer") : Program.T("Встановлення Shutdown Timer", "Shutdown Timer Setup");
            Width = 520;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Solid(light ? "#F3F3F3" : "#202020");
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            FontSize = 14;
            Foreground = fg;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            Icon = Logo(64);

            var root = new StackPanel { Margin = new Thickness(28, 26, 28, 22) };
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 20) };
            var logo = new Image { Source = Logo(112), Width = 56, Height = 56, Margin = new Thickness(0, 0, 16, 0) };
            DockPanel.SetDock(logo, Dock.Left);
            head.Children.Add(logo);
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            names.Children.Add(new TextBlock { Text = Program.AppName, Foreground = fg, FontSize = 26, FontWeight = FontWeights.SemiBold, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") });
            names.Children.Add(new TextBlock { Text = Program.T("Вимкнення комп’ютера за таймером", "Shut the PC down on a timer") + "  ·  " + Program.T("версія ", "version ") + Program.Version, Foreground = fg2, FontSize = 13 });
            head.Children.Add(names);
            root.Children.Add(head);

            body = new StackPanel();
            root.Children.Add(new Border { Background = card, CornerRadius = new CornerRadius(8), BorderBrush = line, BorderThickness = new Thickness(1), Padding = new Thickness(18, 16, 18, 16), Child = body });

            var foot = new DockPanel { Margin = new Thickness(0, 20, 0, 0) };
            buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(buttons, Dock.Right);
            foot.Children.Add(buttons);
            status = new TextBlock { Foreground = fg2, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13 };
            foot.Children.Add(status);
            root.Children.Add(foot);
            Content = root;

            if (uninstall) ShowUninstall(); else ShowInstall();
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                int v = light ? 0 : 1;
                DwmSetWindowAttribute(h, 20, ref v, 4); // dark title bar in dark mode
            };
            Closing += (s, e) => { if (busy) e.Cancel = true; };
        }

        // ------------------------------------------------------------------ pages
        void ShowInstall()
        {
            body.Children.Clear();
            bool update = Program.IsInstalled;
            body.Children.Add(Text(update
                ? Program.T("Shutdown Timer уже встановлено. Його буде оновлено до цієї версії — запущений таймер не зупиниться.",
                            "Shutdown Timer is already installed. It will be updated to this version — a running timer keeps going.")
                : Program.T("Програму буде встановлено лише для вашого облікового запису, права адміністратора не потрібні.",
                            "Shutdown Timer will be installed for your account only; no administrator rights are needed.")));
            body.Children.Add(Text(Program.T("Папка: ", "Folder: ") + Program.InstallDir, fg2, 12.5, new Thickness(0, 8, 0, 14)));
            Func<bool> desktop = Check(Program.T("Ярлик на робочому столі", "Desktop shortcut"), false);
            Func<bool> launch = Check(Program.T("Запустити Shutdown Timer після встановлення", "Start Shutdown Timer when setup finishes"), true);

            buttons.Children.Clear();
            buttons.Children.Add(Button(Program.T("Скасувати", "Cancel"), false, Close));
            buttons.Children.Add(Button(update ? Program.T("Оновити", "Update") : Program.T("Встановити", "Install"), true, () =>
                Run(s => Program.Install(desktop(), launch(), s), () =>
                {
                    body.Children.Clear();
                    body.Children.Add(Text(Program.T("Готово! Shutdown Timer встановлено.", "Done! Shutdown Timer is installed."), fg, 16, new Thickness(0, 0, 0, 6), FontWeights.SemiBold));
                    body.Children.Add(Text(Program.T("Його можна знайти в меню «Пуск», а видалити — у «Параметри ▸ Програми ▸ Інстальовані програми».",
                                                     "You can find it in Start; to remove it use Settings ▸ Apps ▸ Installed apps.")));
                    buttons.Children.Clear();
                    buttons.Children.Add(Button(Program.T("Готово", "Done"), true, Close));
                })));
        }

        void ShowUninstall()
        {
            body.Children.Clear();
            body.Children.Add(Text(Program.T("Видалити Shutdown Timer з цього комп’ютера?", "Remove Shutdown Timer from this PC?"), fg, 16, new Thickness(0, 0, 0, 8), FontWeights.SemiBold));
            body.Children.Add(Text(Program.T("Якщо таймер запущено, його продовжить годинник DeskFences (якщо DeskFences встановлено).",
                                             "A running timer is carried on by the DeskFences clock (if DeskFences is installed)."), fg2, 13, new Thickness(0)));

            buttons.Children.Clear();
            buttons.Children.Add(Button(Program.T("Скасувати", "Cancel"), false, Close));
            buttons.Children.Add(Button(Program.T("Видалити", "Uninstall"), true, () =>
                Run(s => Program.Uninstall(s), () =>
                {
                    body.Children.Clear();
                    body.Children.Add(Text(Program.T("Shutdown Timer видалено.", "Shutdown Timer has been removed."), fg, 16, new Thickness(0), FontWeights.SemiBold));
                    buttons.Children.Clear();
                    buttons.Children.Add(Button(Program.T("Закрити", "Close"), true, Close));
                })));
        }

        /// <summary>Does the work on a background STA thread while the window stays live.</summary>
        void Run(Action<Action<string>> work, Action done)
        {
            busy = true;
            foreach (UIElement b in buttons.Children) { b.IsEnabled = false; b.Opacity = 0.5; }
            Action<string> report = text => Dispatcher.BeginInvoke(new Action(() => status.Text = text));
            var t = new Thread(() =>
            {
                Exception error = null;
                try { work(report); } catch (Exception ex) { error = ex; }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    busy = false;
                    status.Text = "";
                    if (error == null) { done(); return; }
                    foreach (UIElement b in buttons.Children) { b.IsEnabled = true; b.Opacity = 1; }
                    MessageBox.Show(this, error.Message, Program.AppName, MessageBoxButton.OK, MessageBoxImage.Error);
                }));
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
        }

        // ------------------------------------------------------------------ controls (Windows 11 look)
        TextBlock Text(string s) { return Text(s, fg, 14, new Thickness(0), FontWeights.Normal); }
        TextBlock Text(string s, Brush brush, double size, Thickness margin) { return Text(s, brush, size, margin, FontWeights.Normal); }
        TextBlock Text(string s, Brush brush, double size, Thickness margin, FontWeight weight)
        {
            return new TextBlock { Text = s, Foreground = brush, FontSize = size, Margin = margin, FontWeight = weight, TextWrapping = TextWrapping.Wrap };
        }

        Func<bool> Check(string label, bool initial)
        {
            bool on = initial;
            var box = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top };
            var tick = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = accentFg };
            box.Child = tick;
            Action paint = () =>
            {
                box.Background = on ? accent : Brushes.Transparent;
                box.BorderBrush = on ? accent : fg2;
                tick.Visibility = on ? Visibility.Visible : Visibility.Hidden;
            };
            paint();
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 8), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            row.Children.Add(box);
            row.Children.Add(new TextBlock { Text = label, Foreground = fg, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            row.MouseLeftButtonUp += delegate { if (busy) return; on = !on; paint(); };
            body.Children.Add(row);
            return () => on;
        }

        Border Button(string text, bool primary, Action click)
        {
            var normal = primary ? accent : card;
            var b = new Border
            {
                MinWidth = 120, Height = 34, CornerRadius = new CornerRadius(5), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(16, 0, 16, 0),
                Background = normal, BorderBrush = primary ? accent : line, BorderThickness = new Thickness(1), Cursor = Cursors.Hand,
                Child = new TextBlock { Text = text, Foreground = primary ? accentFg : fg, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal }
            };
            b.MouseEnter += delegate { b.Opacity = b.IsEnabled ? 0.88 : 0.5; };
            b.MouseLeave += delegate { b.Opacity = b.IsEnabled ? 1 : 0.5; };
            b.MouseLeftButtonUp += delegate { if (b.IsEnabled && !busy) click(); };
            return b;
        }

        static SolidColorBrush Solid(string hex) { var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex); b.Freeze(); return b; }

        static bool SystemLight()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return k == null || !(k.GetValue("AppsUseLightTheme") is int) || (int)k.GetValue("AppsUseLightTheme") != 0;
            }
            catch { return true; }
        }

        static BitmapSource Logo(int size)
        {
            using (var bmp = IconPainter.Render(size))
            {
                var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, size, size), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                try
                {
                    var src = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, data.Scan0, data.Stride * size, data.Stride);
                    src.Freeze();
                    return src;
                }
                finally { bmp.UnlockBits(data); }
            }
        }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    }
}
