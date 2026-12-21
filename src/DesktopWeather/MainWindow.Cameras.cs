using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DesktopWeather.Core;

namespace DesktopWeather
{
    /// <summary>Strip of nearby WSDOT traffic cameras under the radar, and a large single-camera view.</summary>
    public partial class MainWindow
    {
        const double CamCardW = 150, CamCardGap = 8, CamImgH = 96;
        // WSDOT updates most pictures every 1 to 5 minutes
        static readonly TimeSpan CamMaxAge = TimeSpan.FromMinutes(2);

        readonly DispatcherTimer camTimer = new() { Interval = TimeSpan.FromMinutes(2) };
        readonly Dictionary<Camera, (Image img, TextBlock when, TextBlock wait)> camCards = new();
        readonly Dictionary<Camera, DateTime> camFetched = new();
        List<Camera> cams = new();
        string camKey = "";
        int camViewIndex = -1;
        bool camBusy;

        void InitCameras()
        {
            CamPrev.Click += (_, __) => ScrollCams(-1);
            CamNext.Click += (_, __) => ScrollCams(1);
            CamScroll.ScrollChanged += (_, __) => { UpdateCamArrows(); LoadVisibleCams(); };
            CamMsg.MouseLeftButtonUp += (_, __) => { if (string.IsNullOrWhiteSpace(S.CameraCode)) OpenSettings(false); };
            CamSignup.Click += (_, __) => App.OpenUrl(CameraService.SignupUrl);
            CamClose.Click += (_, __) => CloseCamView();
            CamViewBack.Click += (_, __) => CloseCamView();
            CamViewPrev.Click += (_, __) => ShowCamView(camViewIndex - 1);
            CamViewNext.Click += (_, __) => ShowCamView(camViewIndex + 1);
            CamViewOpen.Click += (_, __) => { if (camViewIndex >= 0 && camViewIndex < cams.Count) App.OpenUrl(cams[camViewIndex].ImageUrl); };
            PreviewKeyDown += (_, e) =>
            {
                if (CamView.Visibility != Visibility.Visible) return;
                if (e.Key == Key.Escape) { CloseCamView(); e.Handled = true; }
                else if (e.Key == Key.Left) { ShowCamView(camViewIndex - 1); e.Handled = true; }
                else if (e.Key == Key.Right) { ShowCamView(camViewIndex + 1); e.Handled = true; }
            };
            camTimer.Tick += (_, __) =>
            {
                if (!IsVisible) return;
                LoadVisibleCams();
                if (CamView.Visibility == Visibility.Visible) _ = LoadCams(new[] { cams.ElementAtOrDefault(camViewIndex) });
                foreach (var c in camCards.Keys) UpdateCamAge(c);
            };
            camTimer.Start();
            ShowCamSection();
        }

        /// <summary>Shift + wheel over the strip scrolls it sideways; a plain wheel still scrolls the widget.</summary>
        bool CamWheel(MouseWheelEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0 || e.OriginalSource is not DependencyObject src || !IsInside(src, CamScroll)) return false;
            CamScroll.ScrollToHorizontalOffset(CamScroll.HorizontalOffset - e.Delta);
            e.Handled = true;
            return true;
        }

        void ShowCamSection()
        {
            var on = S.CameraRadius > 0;
            CamHead.Visibility = CamBox.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Finds the cameras around the current location (the list itself is cached for hours).</summary>
        async Task RefreshCameras()
        {
            ShowCamSection();
            if (S.CameraRadius <= 0 || S.Loc == null || camBusy) return;
            double.TryParse(S.Loc.Lat, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat);
            double.TryParse(S.Loc.Lon, NumberStyles.Float, CultureInfo.InvariantCulture, out var lon);
            CamH.Text = $"Cameras within {S.CameraRadius} mi";
            if (!CameraService.LooksLikeCode(S.CameraCode))
            {
                ClearCams("Add your free WSDOT camera access code in Settings to see traffic cameras near you. Click here to open Settings.");
                return;
            }
            var key = $"{S.CameraCode}|{lat:F3}|{lon:F3}|{S.CameraRadius}";
            camBusy = true;
            try
            {
                var found = await CameraService.Nearby(S.CameraCode, lat, lon, S.CameraRadius);
                if (found.Count == 0)
                {
                    ClearCams($"No WSDOT cameras within {S.CameraRadius} miles. WSDOT covers Washington State; try a larger distance in Settings.");
                    return;
                }
                if (key != camKey || !found.Select(c => c.Id).SequenceEqual(cams.Select(c => c.Id)))
                {
                    camKey = key;
                    BuildCamCards(found);
                }
            }
            catch (Exception ex)
            {
                App.Log(ex);
                if (cams.Count == 0) ClearCams(ex.Message);
            }
            finally { camBusy = false; }
        }

        void ClearCams(string msg)
        {
            cams = new List<Camera>();
            camKey = "";
            camCards.Clear();
            camFetched.Clear();
            CamRow.Children.Clear();
            CamMsg.Text = msg;
            CamMsg.Cursor = string.IsNullOrWhiteSpace(S.CameraCode) ? Cursors.Hand : null;
            CamMsg.Visibility = Visibility.Visible;
            CamCount.Text = "";
            CamPrev.Visibility = CamNext.Visibility = Visibility.Collapsed;
            if (CamView.Visibility == Visibility.Visible) CloseCamView();
        }

        void BuildCamCards(List<Camera> found)
        {
            cams = found;
            camCards.Clear();
            camFetched.Clear();
            CamRow.Children.Clear();
            CamMsg.Visibility = Visibility.Collapsed;
            CamCount.Text = found.Count == 1 ? "1 camera" : $"{found.Count} cameras";
            for (int i = 0; i < found.Count; i++)
            {
                var c = found[i];
                int index = i;
                var img = new Image { Stretch = Stretch.UniformToFill, Height = CamImgH, Width = CamCardW };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                var wait = new TextBlock { Text = "Loading…", FontSize = 11, Opacity = .7, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var when = new TextBlock { FontSize = 10 };
                var age = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(0xA6, 0, 0, 0)), CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(5, 1, 5, 1), Margin = new Thickness(4),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Child = when,
                };
                var pic = new Border
                {
                    CornerRadius = new CornerRadius(10), ClipToBounds = true, Height = CamImgH,
                    Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
                    Child = new Grid { Children = { wait, img, age } },
                };
                pic.SizeChanged += (_, __) => pic.Clip = new RectangleGeometry(new Rect(0, 0, pic.ActualWidth, pic.ActualHeight), 10, 10);
                var title = new TextBlock
                {
                    Text = ShortCamTitle(c), FontSize = 11.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
                    TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 32, Margin = new Thickness(2, 5, 2, 0), ToolTip = c.Title,
                };
                var where = new TextBlock { Text = $"{FormatMiles(c.Miles)} {c.Bearing}", FontSize = 10.5, Opacity = .75, Margin = new Thickness(2, 1, 2, 0) };
                var card = new Border
                {
                    Width = CamCardW, Margin = new Thickness(0, 0, i == found.Count - 1 ? 0 : CamCardGap, 0),
                    Background = Brushes.Transparent, Cursor = Cursors.Hand,
                    Child = new StackPanel { Children = { pic, title, where } },
                    ToolTip = "Click for a larger view",
                };
                card.MouseLeftButtonUp += (_, e) => { ShowCamView(index); e.Handled = true; };
                CamRow.Children.Add(card);
                camCards[c] = (img, when, wait);
            }
            CamScroll.ScrollToHorizontalOffset(0);
            // first pictures for every card (about 50 KB each) so scrolling never waits; later refreshes are on-screen only
            Dispatcher.BeginInvoke(() => { UpdateCamArrows(); _ = LoadCams(cams); }, DispatcherPriority.Loaded);
            if (CamView.Visibility == Visibility.Visible) CloseCamView();
        }

        static string ShortCamTitle(Camera c)
        {
            // "SR 20 at MP 32.2: E Whidbey Ave" reads better as "SR 20 · E Whidbey Ave"
            var t = c.Title ?? "";
            var m = System.Text.RegularExpressions.Regex.Match(t, @"^(.+?) at MP [\d.]+:\s*(.+)$");
            return m.Success ? $"{m.Groups[1].Value} · {m.Groups[2].Value}" : t;
        }

        static string FormatMiles(double mi) => mi < 10 ? $"{mi.ToString("0.0", CultureInfo.InvariantCulture)} mi" : $"{Math.Round(mi)} mi";

        static string Ago(DateTimeOffset? t)
        {
            if (t is not DateTimeOffset v) return "";
            var m = (DateTimeOffset.Now - v).TotalMinutes;
            if (m < 1) return "just now";
            if (m < 60) return $"{(int)m} min ago";
            if (m < 48 * 60) return $"{(int)(m / 60)} hr ago";
            return v.LocalDateTime.ToString("MMM d", Cul);
        }

        void UpdateCamAge(Camera c)
        {
            if (!camCards.TryGetValue(c, out var parts)) return;
            parts.when.Text = Ago(c.Taken);
            ((FrameworkElement)parts.when.Parent).Visibility = parts.when.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Only the cards on screen (and the next one each side) download pictures, to keep traffic small.</summary>
        void LoadVisibleCams()
        {
            if (cams.Count == 0 || !IsVisible) return;
            double step = CamCardW + CamCardGap;
            int first = Math.Max(0, (int)Math.Floor(CamScroll.HorizontalOffset / step) - 1);
            int last = Math.Min(cams.Count - 1, (int)Math.Ceiling((CamScroll.HorizontalOffset + Math.Max(CamScroll.ViewportWidth, step)) / step));
            _ = LoadCams(cams.Skip(first).Take(last - first + 1));
        }

        async Task LoadCams(IEnumerable<Camera> which)
        {
            var due = which.Where(c => c != null && (!camFetched.TryGetValue(c, out var at) || DateTime.UtcNow - at > CamMaxAge)).ToList();
            if (due.Count == 0) return;
            foreach (var c in due) camFetched[c] = DateTime.UtcNow;
            await CameraService.LoadImages(due, c => Dispatcher.BeginInvoke(() => OnCamLoaded(c)));
            foreach (var c in due.Where(c => c.Image == null))
                if (camCards.TryGetValue(c, out var p)) p.wait.Text = "No picture";
        }

        void OnCamLoaded(Camera c)
        {
            if (camCards.TryGetValue(c, out var parts))
            {
                bool first = parts.img.Source == null;
                parts.img.Source = c.Image;
                parts.wait.Visibility = Visibility.Collapsed;
                if (first) parts.img.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(350)));
                UpdateCamAge(c);
            }
            if (CamView.Visibility == Visibility.Visible && cams.ElementAtOrDefault(camViewIndex) == c) FillCamView(c);
        }

        void ScrollCams(int dir)
        {
            double step = CamCardW + CamCardGap;
            int perPage = Math.Max(1, (int)Math.Floor((CamScroll.ViewportWidth + CamCardGap) / step));
            double target = Math.Clamp((Math.Round(CamScroll.HorizontalOffset / step) + dir * perPage) * step, 0, CamScroll.ScrollableWidth);
            AnimateCamScroll(target);
        }

        double camScrollFrom, camScrollTo;
        DateTime camScrollStart;
        bool camScrollHooked;
        void AnimateCamScroll(double target)
        {
            camScrollFrom = CamScroll.HorizontalOffset;
            camScrollTo = target;
            camScrollStart = DateTime.UtcNow;
            if (!camScrollHooked) { camScrollHooked = true; CompositionTarget.Rendering += CamScrollFrame; }
        }

        void CamScrollFrame(object sender, EventArgs e)
        {
            var t = Math.Min(1, (DateTime.UtcNow - camScrollStart).TotalMilliseconds / 320);
            var ease = 1 - Math.Pow(1 - t, 3);
            CamScroll.ScrollToHorizontalOffset(camScrollFrom + (camScrollTo - camScrollFrom) * ease);
            if (t >= 1) { CompositionTarget.Rendering -= CamScrollFrame; camScrollHooked = false; }
        }

        void UpdateCamArrows()
        {
            bool more = cams.Count > 0 && CamScroll.ScrollableWidth > 1;
            CamPrev.Visibility = more && CamScroll.HorizontalOffset > 1 ? Visibility.Visible : Visibility.Collapsed;
            CamNext.Visibility = more && CamScroll.HorizontalOffset < CamScroll.ScrollableWidth - 1 ? Visibility.Visible : Visibility.Collapsed;
        }

        // ---------- large view ----------
        void ShowCamView(int index)
        {
            if (cams.Count == 0) return;
            index = (index % cams.Count + cams.Count) % cams.Count; // wraps around at the ends
            camViewIndex = index;
            var c = cams[index];
            CamView.Visibility = Visibility.Visible;
            if (S.Placement == Placement.Desktop) Activate();
            Focus();
            FillCamView(c);
            _ = LoadCams(new[] { c });
            // keep the strip in step, so closing the view lands on the same camera
            double step = CamCardW + CamCardGap;
            if (index * step < CamScroll.HorizontalOffset || (index + 1) * step > CamScroll.HorizontalOffset + CamScroll.ViewportWidth)
                CamScroll.ScrollToHorizontalOffset(Math.Clamp(index * step, 0, CamScroll.ScrollableWidth));
        }

        void FillCamView(Camera c)
        {
            CamViewTitle.Text = c.Title;
            CamViewImg.Source = c.Image;
            CamViewMsg.Visibility = c.Image == null ? Visibility.Visible : Visibility.Collapsed;
            var bits = new List<string> { $"{FormatMiles(c.Miles)} {c.Bearing} of you" };
            if (!string.IsNullOrEmpty(c.Road)) bits.Add(c.Road);
            if (c.Taken != null) bits.Add($"picture taken {Ago(c.Taken)} ({c.Taken.Value.LocalDateTime.ToString("h:mm tt", Cul)})");
            bits.Add($"{camViewIndex + 1} of {cams.Count}");
            CamViewInfo.Text = string.Join(" · ", bits);
            CamViewPrev.Visibility = CamViewNext.Visibility = cams.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        }

        void CloseCamView()
        {
            CamView.Visibility = Visibility.Collapsed;
            CamViewImg.Source = null;
            camViewIndex = -1;
        }
    }
}
