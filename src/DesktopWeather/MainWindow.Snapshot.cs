using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopWeather
{
    /// <summary>
    /// Screenshot mode for the README: DesktopWeather.exe --snapshot &lt;folder&gt; [--where "lat,lon"].
    /// Loads live NWS data, renders the widget in several looks to PNG files, then quits.
    /// Used by the "Screenshots" GitHub Actions workflow; never runs in normal use.
    /// </summary>
    public partial class MainWindow
    {
        public async Task TakeSnapshots(string dir)
        {
            for (int i = 0; i < 240 && last == null; i++) await Task.Delay(500);
            // give the radar, statements banner and entrance animations time to finish
            await Task.Delay(TimeSpan.FromSeconds(35));

            Scroll.ScrollToTop();
            await Look("auto", 4);
            Shoot(dir, "widget.png");
            ShootFull(dir, "widget-full.png");

            // the lower half: hourly graph, 7-day and radar
            Scroll.ScrollToVerticalOffset(Scroll.ScrollableHeight);
            await Task.Delay(1500);
            Shoot(dir, "widget-lower.png");
            Scroll.ScrollToTop();

            foreach (var scene in new[] { "snow", "storm", "rain", "night", "christmas", "newyear", "windy", "fireflies" })
            {
                await Look(scene, 6);
                Shoot(dir, $"scene-{scene}.png");
            }
            await Look("auto", 1);

            foreach (var font in new[] { "segoe", "rounded", "modern", "station" })
            {
                ApplyFont(font);
                if (last != null) Render(last, false);
                await Task.Delay(3000);
                Shoot(dir, $"font-{font}.png");
            }
            ApplyFont("segoe");

            OpenSettings(false);
            await Task.Delay(1500);
            Shoot(dir, "settings.png");
        }

        async Task Look(string scene, int seconds)
        {
            S.Scene = scene;
            ApplyLook(null, null);
            await Task.Delay(TimeSpan.FromSeconds(seconds));
        }

        /// <summary>The widget exactly as it looks in its window, at 2x for sharp README images.</summary>
        void Shoot(string dir, string name)
        {
            try
            {
                UpdateLayout();
                var el = Scaler;
                var bmp = new RenderTargetBitmap((int)Math.Ceiling(el.ActualWidth * 2), (int)Math.Ceiling(el.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
                bmp.Render(el);
                Save(bmp, Path.Combine(dir, name));
            }
            catch (Exception ex) { App.Log(ex); }
        }

        /// <summary>Everything in the scrolling body on one tall card (no window height limit).</summary>
        void ShootFull(string dir, string name)
        {
            try
            {
                UpdateLayout();
                var m = Main.Margin;
                double w = Card.ActualWidth, barH = Bar.ActualHeight + Bar.Margin.Bottom;
                double h = m.Top + barH + Body.ActualHeight + m.Bottom;
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), 24, 24));
                    dc.DrawRectangle(Card.Background, null, new Rect(0, 0, w, h));
                    dc.DrawRectangle(Copy(Bar), null, new Rect(m.Left, m.Top, Bar.ActualWidth, Bar.ActualHeight));
                    dc.DrawRectangle(Copy(Body), null, new Rect(m.Left, m.Top + barH, Body.ActualWidth, Body.ActualHeight));
                    dc.Pop();
                }
                var bmp = new RenderTargetBitmap((int)Math.Ceiling(w * 2), (int)Math.Ceiling(h * 2), 192, 192, PixelFormats.Pbgra32);
                bmp.Render(dv);
                Save(bmp, Path.Combine(dir, name));
            }
            catch (Exception ex) { App.Log(ex); }
        }

        static VisualBrush Copy(FrameworkElement e) => new(e)
        {
            Stretch = Stretch.Fill,
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, e.ActualWidth, e.ActualHeight),
        };

        static void Save(BitmapSource bmp, string file)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = File.Create(file);
            enc.Save(fs);
        }
    }
}
