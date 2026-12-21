using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using DesktopWeather.Core;
using DesktopWeather.Ui;

namespace DesktopWeather
{
    public partial class MainWindow : Window
    {
        readonly Settings S;
        DesktopPin pin;
        WeatherData last;
        readonly DispatcherTimer refreshTimer = new() ;
        readonly DispatcherTimer countdown = new() { Interval = TimeSpan.FromSeconds(15) };
        readonly DispatcherTimer radarTimer = new();
        DateTime nextAt = DateTime.MinValue;
        bool busy;
        string lastSky = "day", lastText = "";
        double lastWind; double? lastTempF;
        List<RadarFrame> mapFrames, nwsFrames;
        bool mapIsHiRes, mapShowsSnow;
        int radarIndex;
        RotateTransform refreshSpin;
        static readonly CultureInfo Cul = CultureInfo.CurrentCulture;

        public MainWindow(Settings settings)
        {
            S = settings;
            if (!S.HiResRadarSeen) { S.RadarMode = "map"; S.HiResRadarSeen = true; S.Save(); }
            InitializeComponent();
            Fx.Mode = "";
            BuildFontTiles();
            ApplyFont(S.Font);
            Fx.ShakeTarget = Main;

            // size and position: first run goes to the top-right of the main screen
            var wa = SystemParameters.WorkArea;
            Width = S.Width ?? 360 * S.Scale;
            Height = S.Height ?? Math.Min(820 * S.Scale, wa.Height - 48);
            Left = S.Left ?? wa.Right - Width - 24;
            Top = S.Top ?? wa.Top + 24;
            EnsureOnScreen();
            Scaler.LayoutTransform = new ScaleTransform(S.Scale, S.Scale);

            refreshSpin = new RotateTransform(0, 12, 12);
            RefreshIcon.RenderTransform = new TransformGroup { Children = { refreshSpin, new ScaleTransform(.75, .75) } };

            CardGrid.SizeChanged += (_, __) => CardGrid.Clip = new RectangleGeometry(new Rect(0, 0, CardGrid.ActualWidth, CardGrid.ActualHeight), 24, 24);
            RadarBox.SizeChanged += (_, e) => { if (Math.Abs(RadarBox.Height - e.NewSize.Width) > 1) RadarBox.Height = e.NewSize.Width; };

            // moving, clicking and menus
            // drag from any empty part of the widget (buttons, tabs and links still click normally)
            MouseLeftButtonDown += (_, e) =>
            {
                if (e.Handled || e.ClickCount != 1 || S.LockPosition || Panel.Visibility == Visibility.Visible) return;
                if (e.OriginalSource is DependencyObject src && (IsInside(src, AlertBox) || IsInside(src, RadarLink) || IsInside(src, CamBox) || IsInside(src, CamView))) return;
                try { DragMove(); } catch { }
                SavePlacement();
            };
            PreviewMouseLeftButtonDown += (_, __) => Animator.Kick();
            MouseRightButtonUp += (_, e) => { if (Panel.Visibility != Visibility.Visible) { BuildMenu().IsOpen = true; e.Handled = true; } };
            BRefresh.Click += (_, __) => RefreshNow();
            BSet.Click += (_, __) => OpenSettings(false);
            BHide.Click += (_, __) => Hide();
            BPin.Click += (_, __) => { var m = BuildMenu(true); m.PlacementTarget = BPin; m.Placement = PlacementMode.Bottom; m.IsOpen = true; };
            SaveBtn.Click += async (_, __) => await SaveSettings();
            CancelBtn.Click += (_, __) =>
            {
                Panel.Visibility = Visibility.Collapsed;
                if (pickedFont != S.Font) { ApplyFont(S.Font); if (last != null) Render(last, false); }
            };
            QuitBtn.Click += (_, __) => ((App)Application.Current).Quit();
            UpdateNowBtn.Click += async (_, __) => { UpdateNowBtn.IsEnabled = false; PanelMsg.Text = "Checking for updates…"; PanelMsg.Text = await ((App)Application.Current).CheckForUpdate(true); UpdateNowBtn.IsEnabled = true; };
            TabMap.Click += (_, __) => { S.RadarMode = "map"; S.Save(); ShowRadar(); };
            TabNws.Click += (_, __) => { S.RadarMode = "nws"; S.Save(); ShowRadar(); };
            RadarLink.MouseLeftButtonUp += (_, __) => App.OpenUrl($"https://radar.weather.gov/station/{(S.Loc?.Radar ?? "").ToLowerInvariant()}/standard");
            AlertBox.MouseLeftButtonUp += (_, __) =>
            {
                bool open = AlertMore.Visibility != Visibility.Visible;
                AlertMore.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                AlertToggle.Text = open ? "▾ Hide details" : "▸ Details";
            };
            Scroll.PreviewMouseWheel += OnSmoothWheel;
            InitCameras();

            // timers
            refreshTimer.Tick += (_, __) => { refreshTimer.Stop(); _ = Refresh(); };
            countdown.Tick += (_, __) => UpdateCountdown();
            countdown.Start();
            radarTimer.Tick += (_, __) => StepRadar();
            Animator.StateChanged += OnAnimState;
            IsVisibleChanged += (_, __) => { Animator.SetVisible(IsVisible); if (IsVisible) Animator.Kick(); };
            SystemEvents.PowerModeChanged += (_, e) =>
            {
                if (e.Mode == PowerModes.Resume)
                    Dispatcher.BeginInvoke(async () => { await Task.Delay(8000); RestoreHome(); _ = Refresh(); });
            };
            // Position is saved only when you move the widget yourself, so Windows shuffling windows
            // between monitors (sleep, monitor off, resolution change) never overwrites your spot.
            SizeChanged += (_, __) => SaveSoon();

            Loaded += OnLoaded;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            pin = new DesktopPin(this);
            pin.Apply(S.Placement);
        }

        /// <summary>Keep the whole widget on the screen it is on (it can hang below the taskbar after a resolution or monitor change).</summary>
        void FitToScreen()
        {
            if (WindowState != WindowState.Normal) return;
            var wa = ScreenWorkArea();
            if (wa.Width <= 0 || wa.Height <= 0) return;
            if (Height > wa.Height - 16) Height = wa.Height - 16;
            if (Width > wa.Width - 16) Width = wa.Width - 16;
            if (Top + Height > wa.Bottom - 8) Top = Math.Max(wa.Top + 8, wa.Bottom - Height - 8);
            if (Top < wa.Top) Top = wa.Top + 8;
            if (Left + Width > wa.Right) Left = Math.Max(wa.Left + 8, wa.Right - Width - 8);
            if (Left < wa.Left) Left = wa.Left + 8;
        }

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            FitToScreen();
            SystemEvents.DisplaySettingsChanged += (_, __) => Dispatcher.BeginInvoke(async () => { await Task.Delay(3000); RestoreHome(); EnsureOnScreen(); FitToScreen(); });
            homeTimer.Tick += (_, __) => RestoreHome();
            homeTimer.Start();
            if (string.IsNullOrEmpty(S.Monitor) && S.Left != null) { S.Monitor = CurrentScreen()?.DeviceName; S.Save(); }
            else RestoreHome();
            Animator.Configure(S.Animate, S.AnimateMinutes);
            last = WeatherData.LoadCache();
            if (last != null) Render(last, false); else ApplyLook(null, null);
            TabMap.IsChecked = S.RadarMode != "nws";
            TabNws.IsChecked = S.RadarMode == "nws";
            ShowRadar();
            if (S.Loc == null) OpenSettings(true);
            else if (last == null || (DateTime.Now - last.FetchedAt).TotalMinutes > 1) _ = Refresh();
            else { Schedule(); _ = RefreshRadar(); _ = RefreshCameras(); }
        }

        void EnsureOnScreen()
        {
            double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;
            double vw = SystemParameters.VirtualScreenWidth, vh = SystemParameters.VirtualScreenHeight;
            if (Left > vl + vw - 60 || Left + Width < vl + 60 || Top > vt + vh - 60 || Top < vt - 10)
            {
                var wa = SystemParameters.WorkArea;
                Left = wa.Right - Width - 24; Top = wa.Top + 24;
            }
        }

        static bool IsInside(DependencyObject d, DependencyObject parent)
        {
            for (; d != null; d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
                if (d == parent) return true;
            return false;
        }

        /// <summary>Snap to a corner of the screen the widget is on.</summary>
        void MoveToCorner(bool right, bool bottom)
        {
            var wa = ScreenWorkArea();
            const double m = 24;
            Left = right ? wa.Right - ActualWidth - m : wa.Left + m;
            Top = bottom ? wa.Bottom - ActualHeight - m : wa.Top + m;
            SavePlacement();
        }

        Rect ScreenWorkArea()
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            var scr = System.Windows.Forms.Screen.FromHandle(hwnd);
            var src = PresentationSource.FromVisual(this);
            double sx = 1, sy = 1;
            if (src?.CompositionTarget != null) { sx = src.CompositionTarget.TransformFromDevice.M11; sy = src.CompositionTarget.TransformFromDevice.M22; }
            var w = scr.WorkingArea;
            return new Rect(w.Left * sx, w.Top * sy, w.Width * sx, w.Height * sy);
        }

        // ---------- smooth scrolling ----------
        double scrollTarget = -1;
        bool scrollHooked;

        void OnSmoothWheel(object sender, MouseWheelEventArgs e)
        {
            if (CamWheel(e)) return;
            e.Handled = true;
            if (scrollTarget < 0 || !scrollHooked) scrollTarget = Scroll.VerticalOffset;
            // one notch (120) moves about 90 px; touchpads send smaller steps and scroll proportionally
            scrollTarget = Math.Clamp(scrollTarget - e.Delta * 0.75, 0, Scroll.ScrollableHeight);
            if (!scrollHooked) { scrollHooked = true; CompositionTarget.Rendering += ScrollFrame; }
        }

        void ScrollFrame(object sender, EventArgs e)
        {
            double cur = Scroll.VerticalOffset, diff = scrollTarget - cur;
            if (Math.Abs(diff) < 0.5)
            {
                Scroll.ScrollToVerticalOffset(scrollTarget);
                CompositionTarget.Rendering -= ScrollFrame;
                scrollHooked = false;
                return;
            }
            Scroll.ScrollToVerticalOffset(cur + diff * 0.22); // ease out toward the target
        }

        readonly DispatcherTimer homeTimer = new() { Interval = TimeSpan.FromMinutes(1) };
        DispatcherTimer saveTimer;
        void SaveSoon()
        {
            if (!IsLoaded) return;
            saveTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, __) => { saveTimer.Stop(); SaveSize(); }, Dispatcher);
            saveTimer.Stop(); saveTimer.Start();
        }

        public void SavePlacement()
        {
            if (WindowState != WindowState.Normal) return;
            S.Left = Left; S.Top = Top; S.Width = Width; S.Height = Height;
            S.Monitor = CurrentScreen()?.DeviceName;
            S.Save();
        }

        public void SaveSize()
        {
            if (WindowState != WindowState.Normal || !IsLoaded) return;
            S.Width = Width; S.Height = Height;
            S.Save();
        }

        System.Windows.Forms.Screen CurrentScreen()
        {
            var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            return h == IntPtr.Zero ? null : System.Windows.Forms.Screen.FromHandle(h);
        }

        /// <summary>If Windows moved the widget to another monitor and its own monitor is back, put it back.</summary>
        void RestoreHome()
        {
            if (S.Left == null || S.Top == null || string.IsNullOrEmpty(S.Monitor) || WindowState != WindowState.Normal) return;
            if (!System.Windows.Forms.Screen.AllScreens.Any(sc => sc.DeviceName == S.Monitor)) return; // home monitor is off: stay put for now
            if (CurrentScreen()?.DeviceName == S.Monitor && Math.Abs(Left - S.Left.Value) < 2 && Math.Abs(Top - S.Top.Value) < 2) return;
            Left = S.Left.Value; Top = S.Top.Value;
            FitToScreen();
            App.Activity($"Moved widget back to its monitor {S.Monitor}");
        }

        ContextMenu BuildMenu(bool placementOnly = false)
        {
            var m = new ContextMenu();
            MenuItem Item(string text, Action a, bool isChecked = false)
            {
                var i = new MenuItem { Header = text, IsCheckable = isChecked, IsChecked = isChecked };
                i.Click += (_, __) => a();
                m.Items.Add(i);
                return i;
            }
            void Place(Placement p) { S.Placement = p; S.Save(); pin.Apply(p); }
            Item("On the desktop (behind windows)", () => Place(Placement.Desktop), S.Placement == Placement.Desktop).IsCheckable = false;
            Item("Normal window", () => Place(Placement.Normal), S.Placement == Placement.Normal).IsCheckable = false;
            Item("Always on top", () => Place(Placement.OnTop), S.Placement == Placement.OnTop).IsCheckable = false;
            m.Items.Add(new Separator());
            Item("Lock position", () => { S.LockPosition = !S.LockPosition; S.Save(); }, S.LockPosition).IsCheckable = false;
            var corner = new MenuItem { Header = "Move to corner" };
            foreach (var (label, r, b) in new[] { ("Top right", true, false), ("Top left", false, false), ("Bottom right", true, true), ("Bottom left", false, true) })
            {
                var ci = new MenuItem { Header = label };
                ci.Click += (_, __) => MoveToCorner(r, b);
                corner.Items.Add(ci);
            }
            m.Items.Add(corner);
            if (placementOnly) return m;
            m.Items.Add(new Separator());
            Item("Refresh now", RefreshNow);
            Item("Play animations", Animator.Kick);
            Item("Settings", () => OpenSettings(false));
            Item("Check for updates", async () => { var msg = await ((App)Application.Current).CheckForUpdate(true); ((App)Application.Current).Notify("Desktop Weather", msg); });
            Item("Hide to tray", Hide);
            Item("Quit", () => ((App)Application.Current).Quit());
            return m;
        }

        // ---------- refresh loop ----------
        public void RefreshNow() => _ = Refresh();
        public bool AutoUpdateEnabled => S.AutoUpdate;

        async Task Refresh()
        {
            if (busy || S.Loc == null) return;
            busy = true;
            var spin = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever };
            refreshSpin.BeginAnimation(RotateTransform.AngleProperty, spin);
            try
            {
                var d = await WeatherService.LoadAll(S.Loc);
                last = d;
                d.SaveCache();
                Render(d, true);
                _ = RefreshRadar();
                _ = RefreshBanner();
                _ = RefreshCameras();
            }
            catch (Exception ex)
            {
                UpdText.Text = "Could not update: " + ex.Message;
            }
            finally
            {
                busy = false;
                refreshSpin.BeginAnimation(RotateTransform.AngleProperty, null);
                Schedule();
            }
        }

        void Schedule()
        {
            refreshTimer.Stop();
            refreshTimer.Interval = TimeSpan.FromMinutes(Math.Max(5, S.RefreshMinutes));
            nextAt = DateTime.Now + refreshTimer.Interval;
            refreshTimer.Start();
            UpdateCountdown();
        }

        void UpdateCountdown()
        {
            if (nextAt == DateTime.MinValue) return;
            // catch up after the PC sleeps (DispatcherTimer does not fire during sleep)
            if (DateTime.Now > nextAt.AddMinutes(1) && !busy) { _ = Refresh(); return; }
            var m = Math.Max(0, (int)Math.Ceiling((nextAt - DateTime.Now).TotalMinutes));
            NextText.Text = $"next in {m} min";
        }

        void OnAnimState()
        {
            PausedText.Visibility = S.Animate && !Animator.IsRunning && IsVisible ? Visibility.Visible : Visibility.Collapsed;
            if (Animator.IsRunning) { if (!radarTimer.IsEnabled) StepRadar(); }
        }

        // ---------- render ----------
        static string R(double? v) => v == null || double.IsNaN(v.Value) ? "--" : Math.Round(v.Value).ToString(CultureInfo.InvariantCulture);
        static double? CToF(double? c) => c == null ? null : c * 9 / 5 + 32;
        static double? KmhToMph(double? k) => k == null ? null : k / 1.609344;
        static readonly string[] Dirs = { "N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE", "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW" };
        static string Compass(double? d) => d == null ? "" : Dirs[(int)Math.Round(d.Value / 22.5) % 16];
        static string HourLabel(DateTimeOffset t) => t.ToString("h tt", Cul);

        Border Glass(double radius = 14)
        {
            var b = new Border { Style = (Style)FindResource("Glass") };
            b.CornerRadius = new CornerRadius(radius);
            return b;
        }

        void Render(WeatherData d, bool live)
        {
            Animator.Clear(Icons.Group);
            var h0 = d.Hourly.FirstOrDefault();
            var p0 = d.Daily.FirstOrDefault();
            var o = d.Obs;
            double? tF = o != null ? CToF(o.TempC) : h0?.Temp;
            string text = !string.IsNullOrEmpty(o?.Text) ? o.Text : h0?.Short ?? p0?.Short ?? "";
            bool? isDay = h0?.IsDay ?? p0?.IsDay;
            var (ic, sky) = Icons.Kind(!string.IsNullOrEmpty(o?.Icon) ? o.Icon : h0?.Icon ?? p0?.Icon, text, isDay);

            LocText.Text = S.Loc?.Name ?? "Weather";
            TempText.Text = R(tF) + "°";
            CondText.Text = text.Length > 0 ? text : "—";
            var today = d.Daily.Take(2).ToList();
            var hi = today.FirstOrDefault(x => x.IsDay);
            var lo = today.FirstOrDefault(x => !x.IsDay);
            HlText.Text = string.Join("   ", new[] { hi != null ? $"H {R(hi.Temp)}°" : null, lo != null ? $"L {R(lo.Temp)}°" : null }.Where(x => x != null));
            BigIcon.Content = Icons.Make(ic, 110);
            ((App)Application.Current).UpdateTrayText($"{S.Loc?.Name}: {R(tF)}° {text}");

            // stats tiles
            double? feels = o != null ? (o.HeatIndexC ?? o.WindChillC) : null;
            double? wind = o != null ? KmhToMph(o.WindKmh) : null;
            string windTxt = o != null ? (wind == null ? "--" : R(wind) == "0" ? "Calm" : $"{Compass(o.WindDir)} {R(wind)}") : (string.IsNullOrEmpty(h0?.Wind) ? "--" : h0.Wind);
            double? hum = o?.Humidity ?? h0?.Humidity;
            double? gust = o != null ? KmhToMph(o.GustKmh) : null;
            var stats = new List<(string k, string v, string tip, Color? dot)>
            {
                ("Feels like", feels != null ? R(CToF(feels)) + "°" : tF != null ? R(tF) + "°" : "--", null, null),
                ("Wind mph", windTxt, null, null),
                ("Gusts mph", gust != null ? R(gust) : "--", null, null),
                ("Humidity", hum != null ? R(hum) + "%" : "--", null, null),
                ("Rain chance", h0?.Pop != null ? R(h0.Pop) + "%" : "--", null, null),
                ("Dew point", o?.DewC != null ? R(CToF(o.DewC)) + "°" : "--", null, null),
                ("Pressure", o?.PressurePa != null ? (o.PressurePa.Value / 3386.389).ToString("0.00", Cul) + "\"" : "--", null, null),
                ("Visibility", o?.VisibilityM != null ? R(o.VisibilityM / 1609.344) + " mi" : "--", null, null),
            };
            string UvCat(double v) => v < 3 ? "Low" : v < 6 ? "Moderate" : v < 8 ? "High" : v < 11 ? "Very high" : "Extreme";
            (string, Color) AqCat(double v) => v <= 50 ? ("Good", Paint.C("#51cf66")) : v <= 100 ? ("Moderate", Paint.C("#ffd43b")) : v <= 150 ? ("Sensitive", Paint.C("#ff922b")) : v <= 200 ? ("Unhealthy", Paint.C("#fa5252")) : v <= 300 ? ("Very unhealthy", Paint.C("#be4bdb")) : ("Hazardous", Paint.C("#862e9c"));
            stats.Add(("UV index", d.UvNow != null ? $"{R(d.UvNow)} {UvCat(d.UvNow.Value)}" : "--", d.UvMax != null ? $"Peak today {R(d.UvMax)}" : null, null));
            if (d.Aqi != null) { var (cat, col) = AqCat(d.Aqi.Value); stats.Add(("Air quality", $"{R(d.Aqi)} {cat}", "US AQI (Open-Meteo)", col)); }
            else stats.Add(("Air quality", "--", null, null));
            stats.Add(("Sunrise", Hm(d.Sunrise), null, null));
            stats.Add(("Sunset", Hm(d.Sunset), null, null));
            string daylight = "--";
            if (DateTime.TryParse(d.Sunrise, CultureInfo.InvariantCulture, DateTimeStyles.None, out var sr) && DateTime.TryParse(d.Sunset, CultureInfo.InvariantCulture, DateTimeStyles.None, out var ss) && ss > sr)
                daylight = $"{(int)(ss - sr).TotalHours}h {(ss - sr).Minutes}m";
            stats.Add(("Daylight", daylight, null, null));
            var (mPhase, mIllum) = Astro.Moon(DateTime.UtcNow);
            var mName = Astro.PhaseName(mPhase);
            stats.Add(("Moon", mName.Replace(" moon", "").Replace("Waxing ", "Wax. ").Replace("Waning ", "Wan. "), $"{mName}, {Math.Round(mIllum * 100)}% lit", null));
            stats.Add(("Cloud cover", d.CloudCover != null ? R(d.CloudCover) + "%" : "--", null, null));
            var rainToday = d.Daily.Take(2).Select(p => p.Pop ?? 0).DefaultIfEmpty(0).Max();
            stats.Add(("Rain today", R(rainToday) + "%", "Highest chance today or tonight (NWS)", null));
            Stats.Children.Clear();
            foreach (var (k, v, tip, dot) in stats)
            {
                var b = Glass(14);
                b.Margin = new Thickness(3);
                b.Padding = new Thickness(7, 5, 5, 5);
                if (tip != null) b.ToolTip = tip;
                var sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = k, FontSize = 11, Opacity = .95, TextTrimming = TextTrimming.CharacterEllipsis });
                var val = new TextBlock { FontSize = 14, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis };
                if (dot is Color dc && v != "--")
                    val.Inlines.Add(new System.Windows.Documents.InlineUIContainer(new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(dc), Margin = new Thickness(0, 0, 4, 1) }) { BaselineAlignment = BaselineAlignment.Center });
                val.Inlines.Add(v);
                val.ToolTip = v;
                sp.Children.Add(val);
                b.Child = sp;
                Stats.Children.Add(b);
            }
            Stats.Margin = new Thickness(-3, 0, -3, 0);

            // hourly strip
            Hours.Children.Clear();
            int idx = 0;
            foreach (var h in d.Hourly.Take(12))
            {
                var (k, _) = Icons.Kind(h.Icon, h.Short, h.IsDay);
                var b = new Border
                {
                    Margin = new Thickness(2, 0, 2, 4), Padding = new Thickness(0, 6, 0, 6), CornerRadius = new CornerRadius(16),
                    Background = (Brush)FindResource(idx == 0 ? "GlassFillHi" : "GlassFill"), BorderBrush = (Brush)FindResource("GlassLine"), BorderThickness = new Thickness(1),
                    ToolTip = h.Short
                };
                var sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = idx == 0 ? "Now" : HourLabel(h.Start), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center });
                var icon = Icons.Make(k, 32); icon.Margin = new Thickness(0, 2, 0, 2);
                sp.Children.Add(icon);
                sp.Children.Add(new TextBlock { Text = R(h.Temp) + "°", FontSize = 14, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center });
                if (h.Pop is double pop && pop > 0)
                    sp.Children.Add(new TextBlock { Text = R(pop) + "%", FontSize = 11, Foreground = Paint.B("#d0ebff"), HorizontalAlignment = HorizontalAlignment.Center });
                b.Child = sp;
                Hours.Children.Add(b);
                idx++;
            }

            Chart.Data = d.Hourly.Take(24).ToList();

            // 7-day: pair day/night periods
            var rows = new List<(string name, Period k, Period n, double? hi, double? lo, double pop)>();
            for (int i = 0; i < d.Daily.Count && rows.Count < 7; i++)
            {
                var a = d.Daily[i];
                double Pop(Period p) => p?.Pop ?? 0;
                if (!a.IsDay) { rows.Add(("Tonight", a, null, null, a.Temp, Pop(a))); continue; }
                var b = i + 1 < d.Daily.Count && !d.Daily[i + 1].IsDay ? d.Daily[i + 1] : null;
                rows.Add((i == 0 ? "Today" : a.Name.Length >= 3 ? a.Name[..3] : a.Name, a, b, a.Temp, b?.Temp, Math.Max(Pop(a), Pop(b))));
                if (b != null) i++;
            }
            var temps = rows.SelectMany(x => new[] { x.hi, x.lo }).Where(v => v != null).Select(v => v.Value).ToList();
            double tMin = temps.Count > 0 ? temps.Min() : 0, tMax = temps.Count > 0 ? temps.Max() : 1;
            Days.Children.Clear();
            for (int i = 0; i < rows.Count; i++)
            {
                var x = rows[i];
                var (k, _) = Icons.Kind(x.k.Icon, x.k.Short, x.k.IsDay);
                var g = new Grid { Margin = new Thickness(0, 3, 0, 3), MinHeight = 36, Background = Brushes.Transparent };
                foreach (var w in new[] { new GridLength(42), new GridLength(40), new GridLength(36), new GridLength(34), new GridLength(1, GridUnitType.Star), new GridLength(36) })
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
                var tip = x.k.Name + ": " + x.k.Detailed + (x.n != null ? "\n\n" + x.n.Name + ": " + x.n.Detailed : "");
                g.ToolTip = new ToolTip { Content = new TextBlock { Text = tip, TextWrapping = TextWrapping.Wrap, MaxWidth = 320 } };
                void Add(UIElement e, int col) { Grid.SetColumn(e, col); g.Children.Add(e); }
                Add(new TextBlock { Text = x.name, FontSize = 14, VerticalAlignment = VerticalAlignment.Center }, 0);
                Add(Icons.Make(k, 36), 1);
                Add(new TextBlock { Text = x.pop >= 10 ? R(x.pop) + "%" : "", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Paint.B("#e7f5ff"), VerticalAlignment = VerticalAlignment.Center }, 2);
                Add(new TextBlock { Text = x.lo != null ? R(x.lo) + "°" : "", FontSize = 14, FontWeight = FontWeights.SemiBold, Opacity = .7, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }, 3);
                double lo2 = x.lo ?? x.hi ?? 0, hi2 = x.hi ?? x.lo ?? 0;
                Add(new RangeBar { Lo = lo2, Hi = hi2, Min = tMin, Max = tMax }, 4);
                Add(new TextBlock { Text = x.hi != null ? R(x.hi) + "°" : "", FontSize = 14, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center }, 5);
                if (i > 0) Days.Children.Add(new Border { Height = 1, Background = Paint.B("#ffffff", .12) });
                Days.Children.Add(g);
            }

            RenderModels(d, rows.Select(x => (x.k, x.hi)).ToList());
            lastWind = wind ?? MaxNumber(h0?.Wind);
            lastTempF = tF;
            // a little show each time fresh weather arrives
            Theater.CountTo(TempText, tF);
            Theater.Pop(BigIcon, .1);
            Theater.Cascade(Hours, .2, .04);
            Theater.Cascade(Days, .45, .035);
            ApplyLook(sky, text);
            RenderAlerts(d.Alerts, live);
            var when = o?.Time?.LocalDateTime ?? d.FetchedAt;
            UpdText.Text = $"NWS{(o != null ? " " + o.Station : "")} · observed {when.ToString("h:mm tt", Cul)}";
            UpdText.ToolTip = $"Updated {d.FetchedAt.ToString("h:mm tt", Cul)}. Source: National Weather Service (weather.gov), Open-Meteo.";
        }

        /// <summary>Largest number in a forecast wind string such as "5 to 15 mph".</summary>
        static double MaxNumber(string s)
        {
            double best = 0;
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(s ?? "", @"\d+"))
                best = Math.Max(best, double.Parse(m.Value, CultureInfo.InvariantCulture));
            return best;
        }

        static string Hm(string t)
        {
            if (string.IsNullOrEmpty(t)) return "--";
            return DateTime.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt.ToString("h:mm tt", Cul) : "--";
        }

        static readonly (string id, string label, string color)[] ModelList =
        {
            ("nws", "NWS", "#ffffff"), ("gfs_seamless", "GFS (US)", "#ffa94d"), ("ecmwf_ifs025", "ECMWF (Euro)", "#b197fc"), ("icon_seamless", "ICON (German)", "#63e6be")
        };

        void RenderModels(WeatherData d, List<(Period k, double? hi)> rows)
        {
            Models.Children.Clear();
            var m = d.Models;
            if (m == null || m.Dates.Count == 0)
            {
                Models.Children.Add(new TextBlock { Text = "Model comparison appears once Open-Meteo data loads.", FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                return;
            }
            var nwsByDate = new Dictionary<string, double>();
            foreach (var (k, hi) in rows)
                if (hi != null) nwsByDate[k.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)] = hi.Value;
            var days = m.Dates.Take(7).Select((date, i) =>
            {
                var v = new Dictionary<string, double?> { ["nws"] = nwsByDate.TryGetValue(date, out var n) ? n : null };
                foreach (var (id, _, _) in ModelList.Skip(1))
                    v[id] = m.Highs.TryGetValue(id, out var arr) && i < arr.Count ? arr[i] : null;
                return (date, v);
            }).ToList();
            var all = days.SelectMany(x => x.v.Values).Where(x => x != null).Select(x => x.Value).ToList();
            if (all.Count == 0) return;
            double lo = all.Min() - 2, hi2 = all.Max() + 2;
            (int spr, string name)? worst = null;
            var rowEls = new List<UIElement>();
            foreach (var (date, v) in days)
            {
                var vals = v.Values.Where(x => x != null).Select(x => x.Value).ToList();
                int spr = vals.Count > 1 ? (int)Math.Round(vals.Max() - vals.Min()) : 0;
                var name = DateTime.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt.ToString("ddd", Cul) : date;
                if (worst == null || spr > worst.Value.spr) worst = (spr, name);
                var g = new Grid { MinHeight = 22, Background = Brushes.Transparent };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
                var scale = new ModelScale { Lo = lo, Hi = hi2, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
                foreach (var (id, label, col) in ModelList)
                    if (v[id] is double val) scale.Dots.Add((val, Paint.C(col), label));
                g.ToolTip = string.Join("\n", ModelList.Where(x => v[x.id] != null).Select(x => $"{x.label}: {R(v[x.id])}°"));
                var t1 = new TextBlock { Text = name, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(scale, 1);
                var t2 = new TextBlock { Text = spr > 0 ? "±" + Math.Round(spr / 2.0) + "°" : "same", FontSize = 11, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Opacity = spr >= 6 ? 1 : .85 };
                if (spr >= 6) { t2.Foreground = Paint.B("#ffe066"); t2.FontWeight = FontWeights.Bold; }
                Grid.SetColumn(t2, 2);
                g.Children.Add(t1); g.Children.Add(scale); g.Children.Add(t2);
                rowEls.Add(g);
            }
            string sum = worst == null || worst.Value.spr < 4 ? "Models agree closely all week. High confidence."
                : worst.Value.spr < 7 ? $"Mostly in agreement. Most spread on {worst.Value.name} ({worst.Value.spr}°)."
                : $"Models split by {worst.Value.spr}° on {worst.Value.name}. Lower confidence that far out.";
            Models.Children.Add(new TextBlock { Text = sum, FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            var key = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
            foreach (var (_, label, col) in ModelList)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 10, 0) };
                sp.Children.Add(new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Fill = Paint.B(col), Stroke = Paint.B("#000000", .25), StrokeThickness = 1.5, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center });
                sp.Children.Add(new TextBlock { Text = label, FontSize = 11, Opacity = .9 });
                key.Children.Add(sp);
            }
            Models.Children.Add(key);
            foreach (var e in rowEls) Models.Children.Add(e);
        }

        void RenderAlerts(List<WeatherAlert> list, bool live)
        {
            if (list == null || list.Count == 0) { AlertBox.Visibility = Visibility.Collapsed; return; }
            var rank = new Dictionary<string, int> { ["Extreme"] = 0, ["Severe"] = 1, ["Moderate"] = 2, ["Minor"] = 3, ["Unknown"] = 4 };
            var al = list.OrderBy(a => rank.TryGetValue(a.Severity ?? "", out var r) ? r : 5).ToList();
            var top = al[0];
            AlertBox.Visibility = Visibility.Visible;
            AlertBox.Background = Paint.B(top.Severity is "Minor" or "Unknown" ? "#d9822b" : "#ff5a4e");
            AlertTitle.Text = "⚠ " + top.Event + (al.Count > 1 ? $" +{al.Count - 1} more" : "");
            AlertHead.Text = top.Headline;
            AlertBody.Text = string.Join("\n\n", al.Select(a => a.Event.ToUpperInvariant() + "\n" + a.Description + (string.IsNullOrEmpty(a.Instruction) ? "" : "\n\n" + a.Instruction)));
            if (live && S.NotifyAlerts)
            {
                foreach (var a in al.Where(a => !S.SeenAlerts.Contains(a.Id)))
                {
                    ((App)Application.Current).Notify(a.Event, a.Headline);
                    S.SeenAlerts.Add(a.Id);
                }
                if (S.SeenAlerts.Count > 50) S.SeenAlerts = S.SeenAlerts.Skip(S.SeenAlerts.Count - 50).ToList();
                S.Save();
            }
        }

        // ---------- seasons, scenes, holidays ----------
        void ApplyLook(string sky, string text)
        {
            if (sky != null) { lastSky = sky; lastText = text ?? ""; }
            var now = DateTime.Now;
            string season = Looks.SeasonOf(now), skyNow = lastSky, holiday = S.Holidays ? Looks.HolidayOf(now) : "";
            var pv = S.Scene ?? "auto";
            if (pv is "winter" or "spring" or "summer" or "fall") { season = pv; holiday = ""; if (skyNow is not ("day" or "night")) skyNow = "day"; }
            if (pv is "snow" or "rain" or "storm" or "fog" or "hot") skyNow = pv;
            if (pv == "hot") season = "summer";
            if (pv == "windy") { season = "fall"; holiday = ""; skyNow = "day"; }
            if (pv == "fireflies") { season = "summer"; holiday = ""; skyNow = "night"; }
            if (pv == "christmas") { holiday = "christmas"; season = "winter"; }
            if (pv == "newyear") { holiday = "newyear"; season = "winter"; skyNow = "night"; }

            // day / night scene: real sun position and moon phase, dimmed by clouds
            Sky.Preview = pv is "day" or "night" or "dusk" ? pv : pv == "fireflies" ? "night" : pv is "windy" or "hot" ? "day" : "auto";
            if (pv == "day") skyNow = "day";
            if (pv is "night" or "dusk") skyNow = "night";
            if (pv == "dusk") { Sky.Preview = "dusk"; skyNow = "day"; }
            if (S.Loc != null && double.TryParse(S.Loc.Lat, NumberStyles.Float, CultureInfo.InvariantCulture, out var la) && double.TryParse(S.Loc.Lon, NumberStyles.Float, CultureInfo.InvariantCulture, out var lo2))
                Sky.SetLocation(la, lo2);
            Sky.Cloud = pv is "day" or "night" or "dusk" or "fireflies" or "hot" ? 0
                : pv == "windy" ? .45
                : skyNow is "rain" or "storm" or "snow" or "fog" ? 1
                : last?.CloudCover is double cc ? cc / 100
                : skyNow == "cloud" ? .9 : .2;
            Shine.Opacity = 1 - Sky.NightAmount;

            Card.Background = Looks.SkyBrush(season, skyNow);
            Animator.Clear(Looks.DecoGroup);
            DecoHost.Children.Clear();
            if (skyNow == "snow") DecoHost.Children.Add(Looks.Hills());
            if (holiday == "christmas") DecoHost.Children.Add(Looks.Lights());
            Main.Margin = new Thickness(16, holiday == "christmas" ? 24 : 12, 16, skyNow == "snow" ? 60 : 14);

            string greet = holiday == "christmas" && (pv == "christmas" || (now.Month == 12 && now.Day >= 24)) ? "Merry Christmas"
                : holiday == "newyear" ? $"Happy New Year {(now.Month == 1 ? now.Year : now.Year + 1)}!" : "";
            GreetText.Text = greet;
            GreetText.Visibility = greet.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            Fx.Mode = !S.Animate ? "" : holiday == "newyear" ? "fireworks" : skyNow is "snow" or "rain" or "storm" ? skyNow : "";

            // clouds, mist, leaves, petals, fireflies, heat, and rain or frost on the glass
            double night = Sky.NightAmount;
            double windNow = pv == "windy" ? 28 : pv == "auto" ? lastWind : 6;
            bool precip = skyNow is "rain" or "storm" or "snow";
            string amb = !S.Animate || precip || holiday == "newyear" ? ""
                : skyNow == "hot" || (pv == "auto" && lastTempF >= 95) ? "heat"
                : season == "fall" && night < .5 ? "leaves"
                : season == "spring" && night < .5 ? "petals"
                : season == "summer" && night > .6 && Sky.Cloud < .7 && (pv == "fireflies" || (lastTempF ?? 70) >= 60) ? "fireflies"
                : "";
            Fx.SetAmbient(amb, S.Animate ? windNow : 0);
            double dark = skyNow == "storm" ? 1 : skyNow == "rain" ? .65 : skyNow == "snow" ? .3 : skyNow == "cloud" ? .25 : 0;
            Clouds.Set(skyNow == "fog" ? .3 : Sky.Cloud, dark, night, windNow, skyNow == "fog");
            Pane.Mode = !S.Animate ? "" : skyNow is "rain" or "storm" ? skyNow
                : skyNow == "snow" || (pv == "auto" && lastTempF <= 20) ? "frost" : "";
        }

        // ---------- radar ----------
        async Task RefreshRadar()
        {
            if (S.Loc == null) return;
            double.TryParse(S.Loc.Lat, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat);
            double.TryParse(S.Loc.Lon, NumberStyles.Float, CultureInfo.InvariantCulture, out var lon);
            // snow colours only when it is cold enough near the ground for snow to reach it
            bool snowPossible = lastTempF is double tf ? tf <= 36 : lastSky == "snow";
            if (lastSky == "snow") snowPossible = true;
            RadarService.HiResResult hi = null;
            try { hi = await RadarService.FetchHiRes(lat, lon, S.Loc.Radar, snowPossible); } catch (Exception ex) { App.Log(ex); }
            var nwsT = SafeRadar(() => RadarService.FetchNwsLoop(S.Loc.Radar));
            if (hi != null) { mapFrames = hi.Frames; mapIsHiRes = true; mapShowsSnow = hi.ShowsSnow; }
            else
            {
                var m = await SafeRadar(() => RadarService.FetchMap(lat, lon));
                if (m != null) { mapFrames = m; mapIsHiRes = false; mapShowsSnow = false; }
            }
            var n = await nwsT;
            if (n != null) nwsFrames = n;
            ShowRadar();
        }

        async Task RefreshBanner()
        {
            try { Banner.SetItems(await Statements.Load(S.Loc)); }
            catch (Exception ex) { App.Log(ex); }
        }

        static async Task<List<RadarFrame>> SafeRadar(Func<Task<List<RadarFrame>>> f)
        {
            try { return await f(); } catch { return null; }
        }

        void ShowRadar()
        {
            radarTimer.Stop();
            bool nws = UsingNws;
            TabMap.IsChecked = !nws; TabNws.IsChecked = nws;
            var id = (S.Loc?.Radar ?? "").ToUpperInvariant();
            RadarH.Text = id.Length > 0 && (nws || mapIsHiRes) ? $"Radar {id}" : "Radar";
            RadarCreditText.Text = mapIsHiRes ? "NWS · Map © Esri" : "RainViewer · Map © Esri";
            BuildRadarKey();
            var frames = nws ? nwsFrames : mapFrames;
            RadarKey.Visibility = !nws && mapIsHiRes && frames != null ? Visibility.Visible : Visibility.Collapsed;
            RadarCredit.Visibility = !nws && frames != null ? Visibility.Visible : Visibility.Collapsed;
            RadarLink.Visibility = nws && frames != null ? Visibility.Visible : Visibility.Collapsed;
            RadarTsBox.Visibility = !nws && frames != null ? Visibility.Visible : Visibility.Collapsed;
            if (frames == null || frames.Count == 0)
            {
                RadarImg.Source = null;
                RadarMsg.Text = S.Loc == null ? "Radar shows here once a location is set" : nws ? "Loading NWS radar loop…" : "Loading radar map…";
                return;
            }
            RadarMsg.Text = "";
            // Start on the latest frame; the loop plays only while animations are running
            radarIndex = frames.Count - 1;
            DrawRadarFrame();
            if (Animator.IsRunning) { radarIndex = 0; StepRadar(); }
        }

        /// <summary>The NWS loop shows when picked, or while the map has nothing to show yet.</summary>
        bool UsingNws => S.RadarMode == "nws" || (mapFrames == null && nwsFrames != null);

        void BuildRadarKey()
        {
            RadarKeyRow.Children.Clear();
            void Item(string label, params string[] cols)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 0) };
                foreach (var c in cols) sp.Children.Add(new Border { Width = 7, Height = 9, Background = Paint.B(c), Margin = new Thickness(0, 0, 1, 0) });
                sp.Children.Add(new TextBlock { Text = label, FontSize = 10, Margin = new Thickness(3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                RadarKeyRow.Children.Add(sp);
            }
            Item("Rain", "#38b34f", "#f2dd3c", "#e8452c");
            if (mapShowsSnow) { Item("Mix", "#ff94cb", "#e0479e"); Item("Snow", "#8cc8ff", "#2563eb"); }
        }

        void DrawRadarFrame()
        {
            var frames = UsingNws ? nwsFrames : mapFrames;
            if (frames == null || frames.Count == 0) return;
            radarIndex = Math.Clamp(radarIndex, 0, frames.Count - 1);
            var f = frames[radarIndex];
            RadarImg.Source = f.Image;
            RadarTs.Text = f.Time is DateTime t ? t.ToString("h:mm tt", Cul) + (radarIndex == frames.Count - 1 ? " (latest)" : "") : "";
        }

        void StepRadar()
        {
            radarTimer.Stop();
            var frames = UsingNws ? nwsFrames : mapFrames;
            if (frames == null || frames.Count == 0) return;
            if (!Animator.IsRunning)
            {
                radarIndex = frames.Count - 1; // pause on the newest picture
                DrawRadarFrame();
                return;
            }
            DrawRadarFrame();
            bool lastFrame = radarIndex == frames.Count - 1;
            radarTimer.Interval = UsingNws ? frames[radarIndex].Delay : TimeSpan.FromMilliseconds(lastFrame ? 1800 : 450);
            radarIndex = (radarIndex + 1) % frames.Count;
            radarTimer.Start();
        }

        // ---------- settings ----------
        static void Select(ComboBox box, string tag)
        {
            foreach (ComboBoxItem i in box.Items)
                if ((string)i.Tag == tag) { box.SelectedItem = i; return; }
            box.SelectedIndex = 0;
        }
        static string TagOf(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string ?? "";

        // ---------- fonts ----------
        string pickedFont = "segoe";

        void BuildFontTiles()
        {
            foreach (var c in FontChoices.All)
            {
                var face = FontChoices.Display(c.Key);
                var body = FontChoices.Body(c.Key);
                var sp = new StackPanel();
                var big = new TextBlock { FontFamily = face, FontSize = 30, FontWeight = FontWeights.ExtraBold };
                big.Inlines.Add("72°");
                big.Inlines.Add(new System.Windows.Documents.Run(" Sunny") { FontSize = 13, FontWeight = FontWeights.SemiBold });
                sp.Children.Add(big);
                sp.Children.Add(new TextBlock { Text = c.Name, FontFamily = body, FontSize = 13, FontWeight = FontWeights.Bold });
                sp.Children.Add(new TextBlock { Text = c.Blurb, FontFamily = body, FontSize = 11, Opacity = .8, TextWrapping = TextWrapping.Wrap });
                var tile = new RadioButton { Content = sp, Tag = c.Key, GroupName = "font", Style = (Style)FindResource("FontTile") };
                tile.Checked += (_, __) =>
                {
                    var key = (string)tile.Tag;
                    if (key == pickedFont) return;
                    ApplyFont(key);
                    if (last != null) Render(last, false);
                };
                FontGrid.Children.Add(tile);
            }
        }

        void CheckFontTile(string key)
        {
            key = FontChoices.Get(key).Key;
            foreach (RadioButton r in FontGrid.Children)
                if ((string)r.Tag == key) r.IsChecked = true;
        }

        /// <summary>Switch the whole widget (text, big temperature and chart labels) to a font choice.</summary>
        void ApplyFont(string key)
        {
            pickedFont = FontChoices.Get(key).Key;
            FontFamily = FontChoices.Body(pickedFont);
            TempText.FontFamily = FontChoices.Display(pickedFont);
            Paint.SetFont(FontFamily);
            CheckFontTile(pickedFont);
        }

        public void OpenSettings(bool first)
        {
            Panel.Visibility = Visibility.Visible;
            PanelTitle.Text = first ? "Set up your widget" : "Settings";
            PanelIntro.Visibility = first ? Visibility.Visible : Visibility.Collapsed;
            CancelBtn.Visibility = first ? Visibility.Collapsed : Visibility.Visible;
            WhereBox.Text = S.Loc?.Where ?? "";
            Select(EveryBox, S.RefreshMinutes.ToString(CultureInfo.InvariantCulture));
            Select(PlaceBox, S.Placement.ToString());
            Select(SizeBox, S.Scale.ToString(CultureInfo.InvariantCulture));
            Select(AnimForBox, S.AnimateMinutes.ToString(CultureInfo.InvariantCulture));
            Select(SceneBox, S.Scene ?? "auto");
            CheckFontTile(S.Font);
            AnimBox.IsChecked = S.Animate;
            HoliBox.IsChecked = S.Holidays;
            NotifyBox.IsChecked = S.NotifyAlerts;
            LockBox.IsChecked = S.LockPosition;
            StartBox.IsChecked = S.StartWithWindows;
            UpdateBox.IsChecked = S.AutoUpdate;
            Select(CamRadiusBox, S.CameraRadius.ToString(CultureInfo.InvariantCulture));
            CamCodeBox.Text = S.CameraCode ?? "";
            VersionText.Text = $"Version {Updater.Current.ToString(3)}";
            PanelMsg.Text = "";
            if (S.Placement == Placement.Desktop) Activate();
            WhereBox.Focus();
        }

        async Task SaveSettings()
        {
            S.RefreshMinutes = int.Parse(TagOf(EveryBox), CultureInfo.InvariantCulture);
            S.Animate = AnimBox.IsChecked == true;
            S.AnimateMinutes = int.Parse(TagOf(AnimForBox), CultureInfo.InvariantCulture);
            S.Holidays = HoliBox.IsChecked == true;
            S.NotifyAlerts = NotifyBox.IsChecked == true;
            S.LockPosition = LockBox.IsChecked == true;
            S.StartWithWindows = StartBox.IsChecked == true;
            S.AutoUpdate = UpdateBox.IsChecked == true;
            S.Scene = TagOf(SceneBox);
            S.Font = pickedFont;
            S.CameraRadius = int.TryParse(TagOf(CamRadiusBox), NumberStyles.Integer, CultureInfo.InvariantCulture, out var camMiles) ? camMiles : 15;
            var camCode = CamCodeBox.Text.Trim();
            if (camCode.Length > 0 && !CameraService.LooksLikeCode(camCode)) { PanelMsg.Text = "That camera access code doesn't look right. Paste the code from the WSDOT page (letters, numbers and dashes)."; return; }
            S.CameraCode = camCode;
            ShowCamSection();
            App.SetStartWithWindows(S.StartWithWindows);
            if (Enum.TryParse<Placement>(TagOf(PlaceBox), out var p) && p != S.Placement) { S.Placement = p; pin.Apply(p); }
            var scale = double.Parse(TagOf(SizeBox), CultureInfo.InvariantCulture);
            if (Math.Abs(scale - S.Scale) > .01)
            {
                var ratio = scale / S.Scale;
                S.Scale = scale;
                Scaler.LayoutTransform = new ScaleTransform(scale, scale);
                Width *= ratio;
                Height = Math.Min(Height * ratio, SystemParameters.WorkArea.Height);
            }
            Animator.Configure(S.Animate, S.AnimateMinutes);
            ApplyLook(null, null);
            if (last != null) Render(last, false);

            var where = WhereBox.Text.Trim();
            try
            {
                if (where.Length > 0 && where != S.Loc?.Where)
                {
                    PanelMsg.Text = "Finding that place on weather.gov…";
                    SaveBtn.IsEnabled = false;
                    S.Loc = await WeatherService.Setup(where);
                    mapFrames = nwsFrames = null;
                    ShowRadar();
                }
                if (S.Loc == null) { PanelMsg.Text = "Enter a location first."; return; }
                S.Save();
                Panel.Visibility = Visibility.Collapsed;
                await Refresh();
            }
            catch (Exception ex)
            {
                PanelMsg.Text = ex.Message;
            }
            finally { SaveBtn.IsEnabled = true; }
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            // Alt+F4 hides to the tray instead of quitting
            if (!App.Quitting) { e.Cancel = true; Hide(); }
            base.OnClosing(e);
        }
    }
}
