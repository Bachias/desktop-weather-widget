using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using Microsoft.Win32;
using DesktopWeather.Core;
using WinForms = System.Windows.Forms;

namespace DesktopWeather
{
    public partial class App : Application
    {
        Mutex single;
        WinForms.NotifyIcon tray;
        MainWindow main;
        EventWaitHandle showSignal, quitSignal;
        System.Windows.Threading.DispatcherTimer updateTimer;
        bool updating;

        /// <summary>Checks GitHub for a newer release and installs it. Returns a short status for the user.</summary>
        public async System.Threading.Tasks.Task<string> CheckForUpdate(bool manual)
        {
            if (updating) return "Already checking for updates…";
            if (!manual && !main.AutoUpdateEnabled) return "";
            updating = true;
            try
            {
                var v = await Updater.CheckAndInstall();
                if (v == null) return $"You have the latest version ({Updater.Current.ToString(3)}).";
                Activity($"Installed update {v.ToString(3)}; restarting");
                tray?.ShowBalloonTip(5000, "Desktop Weather updated", $"Restarting with version {v.ToString(3)}.", WinForms.ToolTipIcon.Info);
                Updater.Relaunch();
                return $"Installing version {v.ToString(3)}…";
            }
            catch (Exception ex)
            {
                Log(ex);
                Updater.CleanUp();
                return "Could not check for updates right now.";
            }
            finally { updating = false; }
        }

        static string BuildStamp
        {
            get
            {
                var v = System.Reflection.Assembly.GetExecutingAssembly()
                    .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false);
                var s = v.Length > 0 ? ((System.Reflection.AssemblyInformationalVersionAttribute)v[0]).InformationalVersion : "";
                var i = s.IndexOf('+');
                return i >= 0 ? s[(i + 1)..] : "";
            }
        }

        static string RunningStamp()
        {
            try { return System.IO.File.ReadAllText(System.IO.Path.Combine(Settings.Folder, "running.txt")).Trim(); } catch { return ""; }
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "DesktopWeatherWidget";

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            DispatcherUnhandledException += (_, a) => { Log(a.Exception); a.Handled = true; };
            AppDomain.CurrentDomain.UnhandledException += (_, a) => Log(a.ExceptionObject as Exception);
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, a) => { Log(a.Exception); a.SetObserved(); };
            int snap = Array.IndexOf(e.Args, "--snapshot");
            if (snap >= 0) { RunSnapshots(e.Args, snap); return; }
            single = new Mutex(true, "DesktopWeatherWidget.SingleInstance", out bool first);
            showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "DesktopWeatherWidget.Show");
            quitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "DesktopWeatherWidget.Quit");
            if (!first)
            {
                if (string.CompareOrdinal(BuildStamp, RunningStamp()) > 0)
                {
                    // A newer build was opened: close the older copy and take over.
                    quitSignal.Set();
                    Activity($"Newer build {BuildStamp} asking running build {RunningStamp()} to close");
                    try { first = single.WaitOne(TimeSpan.FromSeconds(30)); } catch (AbandonedMutexException) { first = true; }
                    if (!first) Activity("Older build did not close in time; showing it instead");
                }
                if (!first)
                {
                    // Same or older build: just show the copy that is already running.
                    showSignal.Set();
                    Shutdown();
                    return;
                }
            }
            try { System.IO.File.WriteAllText(System.IO.Path.Combine(Settings.Folder, "running.txt"), BuildStamp); } catch { }
            Activity($"Started version {Updater.Current.ToString(3)} (build {BuildStamp}) from {Environment.ProcessPath}");
            new Thread(() => { if (quitSignal.WaitOne()) Dispatcher.BeginInvoke(new Action(Quit)); }) { IsBackground = true }.Start();
            var t = new Thread(() =>
            {
                while (showSignal.WaitOne()) Dispatcher.BeginInvoke(new Action(ShowWidget));
            }) { IsBackground = true };
            t.Start();

            var s = Settings.Load();
            main = new MainWindow(s);
            BuildTray();
            SetStartWithWindows(s.StartWithWindows);
            EnsureStartMenuShortcut();
            Updater.CleanUp();
            updateTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromHours(6) };
            updateTimer.Tick += async (_, __) => await CheckForUpdate(false);
            updateTimer.Start();
            Dispatcher.BeginInvoke(new Action(async () => { await System.Threading.Tasks.Task.Delay(TimeSpan.FromMinutes(1)); await CheckForUpdate(false); }));
            main.Show();
        }

        /// <summary>
        /// DesktopWeather.exe --snapshot &lt;folder&gt; [--where "lat,lon"]: renders README screenshots
        /// with live data in a throwaway profile, then quits. No tray, autostart, updates or alerts.
        /// </summary>
        async void RunSnapshots(string[] args, int at)
        {
            string Arg(int i) => i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
            var dir = System.IO.Path.GetFullPath(Arg(at) ?? "screenshots");
            var where = Arg(Array.IndexOf(args, "--where")) ?? "47.6062,-122.3321";
            System.IO.Directory.CreateDirectory(dir);
            Settings.FolderOverride = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DesktopWeatherSnapshot");
            var s = new Settings
            {
                Placement = Placement.Normal, AutoUpdate = false, StartWithWindows = false, NotifyAlerts = false,
                AnimateMinutes = 0, Holidays = false, Left = 40, Top = 20, Height = 720,
            };
            try
            {
                s.Loc = await WeatherService.Setup(where);
                main = new MainWindow(s);
                main.Show();
                await main.TakeSnapshots(dir);
            }
            catch (Exception ex) { Log(ex); Console.Error.WriteLine(ex); }
            Shutdown();
        }

        void BuildTray()
        {
            System.Drawing.Icon icon = null;
            try { icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath); } catch { }
            tray = new WinForms.NotifyIcon { Icon = icon ?? System.Drawing.SystemIcons.Application, Text = "Desktop Weather " + Updater.Current.ToString(3), Visible = true };
            var menu = new WinForms.ContextMenuStrip();
            menu.Items.Add("Show widget", null, (_, __) => ShowWidget());
            menu.Items.Add("Hide widget", null, (_, __) => main.Hide());
            menu.Items.Add("Refresh now", null, (_, __) => main.RefreshNow());
            menu.Items.Add("Settings", null, (_, __) => { ShowWidget(); main.OpenSettings(false); });
            menu.Items.Add("Check for updates", null, async (_, __) => { var msg = await CheckForUpdate(true); tray.ShowBalloonTip(4000, "Desktop Weather", msg, WinForms.ToolTipIcon.Info); });
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("Quit", null, (_, __) => Quit());
            tray.ContextMenuStrip = menu;
            tray.MouseClick += (_, a) => { if (a.Button == WinForms.MouseButtons.Left) ToggleWidget(); };
            tray.BalloonTipClicked += (_, __) => ShowWidget();
        }

        public void UpdateTrayText(string text)
        {
            if (tray == null) return;
            tray.Text = text.Length > 63 ? text[..63] : text;
        }

        public void Notify(string title, string body)
        {
            try { tray?.ShowBalloonTip(10000, title, body.Length > 250 ? body[..250] : body, WinForms.ToolTipIcon.Warning); } catch { }
        }

        void ToggleWidget()
        {
            if (main.IsVisible) main.Hide(); else ShowWidget();
        }

        void ShowWidget()
        {
            main.Show();
            main.Activate();
        }

        /// <summary>Keeps a "Desktop Weather" Start menu entry pointing at this exe, so search finds the right copy.</summary>
        static void EnsureStartMenuShortcut()
        {
            try
            {
                var dir = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                var lnk = System.IO.Path.Combine(dir, "Desktop Weather.lnk");
                var type = Type.GetTypeFromProgID("WScript.Shell");
                if (type == null) return;
                dynamic shell = Activator.CreateInstance(type);
                dynamic sc = shell.CreateShortcut(lnk);
                if (System.IO.File.Exists(lnk) && string.Equals((string)sc.TargetPath, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) return;
                sc.TargetPath = Environment.ProcessPath;
                sc.WorkingDirectory = System.IO.Path.GetDirectoryName(Environment.ProcessPath);
                sc.Description = "Desktop weather widget (National Weather Service)";
                sc.IconLocation = Environment.ProcessPath + ",0";
                sc.Save();
            }
            catch (Exception ex) { Log(ex); }
        }

        public static void SetStartWithWindows(bool on)
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
                if (on) k.SetValue(RunName, $"\"{Environment.ProcessPath}\"");
                else if (k.GetValue(RunName) != null) k.DeleteValue(RunName);
            }
            catch { }
        }

        public static bool Quitting { get; private set; }

        public void Quit()
        {
            Quitting = true;
            Activity("Quit");
            try { single?.ReleaseMutex(); } catch { }
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            main?.SaveSize();
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
            base.OnExit(e);
        }

        /// <summary>Errors go to %APPDATA%\DesktopWeatherWidget\error.log instead of closing the widget.</summary>
        public static void Log(Exception ex)
        {
            try
            {
                var f = System.IO.Path.Combine(Settings.Folder, "error.log");
                if (System.IO.File.Exists(f) && new System.IO.FileInfo(f).Length > 200_000) System.IO.File.Delete(f);
                System.IO.File.AppendAllText(f, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
            }
            catch { }
        }

        /// <summary>A short history of starts, updates and quits in activity.log, to diagnose problems later.</summary>
        public static void Activity(string line)
        {
            try
            {
                var f = System.IO.Path.Combine(Settings.Folder, "activity.log");
                if (System.IO.File.Exists(f) && new System.IO.FileInfo(f).Length > 100_000) System.IO.File.Delete(f);
                System.IO.File.AppendAllText(f, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {line}\n");
            }
            catch { }
        }

        public static void OpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }
    }
}
