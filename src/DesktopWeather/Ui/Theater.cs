using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DesktopWeather.Ui
{
    /// <summary>
    /// Shared stage effects: lightning brightness that lights the clouds, the temperature count-up,
    /// and the entrance animations that play when new weather arrives.
    /// </summary>
    public static class Theater
    {
        /// <summary>Lightning brightness right now, 0..1. Set by the storm effect, read by the clouds.</summary>
        public static double Flash;

        static Color A(Color c, double a) => Color.FromArgb((byte)Math.Clamp(a * 255, 0, 255), c.R, c.G, c.B);
        internal static Color Lerp(Color a, Color b, double k)
        {
            k = Math.Clamp(k, 0, 1);
            return Color.FromArgb((byte)(a.A + (b.A - a.A) * k), (byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));
        }

        /// <summary>Counts a temperature up (or down) from the last value shown to the new one.</summary>
        public static void CountTo(TextBlock tb, double? target)
        {
            if (target == null) { tb.Tag = null; tb.Text = "--°"; return; }
            double to = Math.Round(target.Value);
            double from = tb.Tag is double d ? d : to - 14;
            tb.Tag = to;
            if (!Animator.Enabled || from == to) { tb.Text = to + "°"; return; }
            var start = DateTime.Now;
            const double dur = 1.3;
            var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
            tb.Text = from + "°";
            timer.Tick += (_, __) =>
            {
                double k = Math.Min(1, (DateTime.Now - start).TotalSeconds / dur);
                double e = 1 - Math.Pow(1 - k, 3);
                tb.Text = Math.Round(from + (to - from) * e) + "°";
                if (k >= 1 || !Equals(tb.Tag, to)) { timer.Stop(); if (Equals(tb.Tag, to)) tb.Text = to + "°"; }
            };
            timer.Start();
        }

        /// <summary>Springs an element in: grows from small with a little overshoot and fades up.</summary>
        public static void Pop(FrameworkElement el, double delay = 0)
        {
            if (!Animator.Enabled) return;
            var st = new ScaleTransform(1, 1);
            el.RenderTransformOrigin = new Point(.5, .5);
            el.RenderTransform = st;
            var begin = TimeSpan.FromSeconds(delay);
            var grow = new DoubleAnimation(.55, 1, TimeSpan.FromMilliseconds(800)) { BeginTime = begin, EasingFunction = new ElasticEase { Oscillations = 2, Springiness = 5, EasingMode = EasingMode.EaseOut } };
            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(350)) { BeginTime = begin };
            st.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            el.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        /// <summary>Slides and fades a panel's children in one after another.</summary>
        public static void Cascade(Panel panel, double delay = .15, double step = .045)
        {
            if (!Animator.Enabled) return;
            int i = 0;
            foreach (UIElement child in panel.Children)
            {
                var tr = new TranslateTransform();
                child.RenderTransform = tr;
                var begin = TimeSpan.FromSeconds(delay + step * i++);
                child.Opacity = 0;
                child.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(420)) { BeginTime = begin });
                tr.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(520)) { BeginTime = begin, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            }
        }

        /// <summary>Renders a soft, blurred blob (cloud or mist) into a bitmap once, so drawing it each frame is cheap.</summary>
        internal static BitmapSource Soft(Geometry shape, Brush fill, double blur, double w, double h)
        {
            const double dpi = 144;
            var dv = new DrawingVisual { Effect = new BlurEffect { Radius = blur, KernelType = KernelType.Gaussian } };
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
                dc.DrawGeometry(fill, null, shape);
            }
            var rtb = new RenderTargetBitmap((int)Math.Ceiling(w * dpi / 96), (int)Math.Ceiling(h * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }
    }

    /// <summary>
    /// Layers of soft clouds drifting across the sky with the wind, darker for rain and storms,
    /// lit from inside when lightning strikes. Fog adds low banks of mist rolling past.
    /// </summary>
    public sealed class CloudDeck : FrameworkElement
    {
        sealed class Cl { public double X, Y, W, H, Speed, Alpha; public BitmapSource Img, Lit; }

        readonly List<Cl> clouds = new();
        readonly List<Cl> mist = new();
        double cover = -1, dark, night, wind;
        bool fog;
        double lastT = -1;
        string key = "";

        public CloudDeck()
        {
            IsHitTestVisible = false;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
            Animator.Tick += Step;
            SizeChanged += (_, e) => { if (Math.Abs(e.PreviousSize.Width - e.NewSize.Width) > 30 || e.PreviousSize.Height < 10) Build(); else InvalidateVisual(); };
        }

        /// <summary>cover 0..1, dark 0 (white clouds) to 1 (storm), night 0..1, wind in mph, fog on or off.</summary>
        public void Set(double cover, double dark, double night, double windMph, bool fog)
        {
            string k = $"{Math.Round(cover, 1)}|{Math.Round(dark, 1)}|{Math.Round(night, 1)}|{fog}";
            this.wind = windMph;
            if (k == key) return;
            key = k;
            this.cover = cover; this.dark = dark; this.night = night; this.fog = fog;
            Build();
        }

        static Geometry Puffs(Random r, double w, double h, out double baseY)
        {
            var g = new GeometryGroup { FillRule = FillRule.Nonzero };
            baseY = h * .72;
            int n = 5 + r.Next(4);
            for (int i = 0; i < n; i++)
            {
                double k = (i + .5) / n;
                double cx = w * (.12 + .76 * k);
                double hump = Math.Sin(k * Math.PI); // tallest in the middle
                double rr = h * (.18 + .22 * hump) * (.8 + r.NextDouble() * .4);
                g.Children.Add(new EllipseGeometry(new Point(cx, baseY - rr * .55 - hump * h * .12), rr * 1.15, rr));
            }
            g.Children.Add(new RectangleGeometry(new Rect(w * .1, baseY - h * .14, w * .8, h * .16), h * .08, h * .08));
            g.Freeze();
            return g;
        }

        void Build()
        {
            clouds.Clear(); mist.Clear();
            double W = ActualWidth, H = ActualHeight;
            if (W < 10 || H < 10 || cover < 0) { InvalidateVisual(); return; }
            var r = new Random(42);

            // cloud colours: white puffs by day, slate for rain, bruised purple-grey for storms, deep blue at night
            var top = Theater.Lerp(Color.FromArgb(235, 255, 255, 255), Color.FromArgb(240, 0x6d, 0x73, 0x88), dark);
            var bot = Theater.Lerp(Color.FromArgb(220, 0xc8, 0xd2, 0xe0), Color.FromArgb(245, 0x24, 0x27, 0x38), dark);
            top = Theater.Lerp(top, Color.FromArgb(top.A, 0x3c, 0x47, 0x66), night * .8);
            bot = Theater.Lerp(bot, Color.FromArgb(bot.A, 0x16, 0x1b, 0x2e), night * .8);

            int n = cover < .12 ? 0 : (int)Math.Round(2 + cover * 7);
            for (int i = 0; i < n; i++)
            {
                double depth = (double)i / Math.Max(1, n - 1);              // 0 far .. 1 near
                double cw = W * (.45 + depth * .55) * (.85 + r.NextDouble() * .3);
                double ch = cw * (.42 + r.NextDouble() * .12);
                var shape = Puffs(r, cw, ch, out var baseY);
                var fill = new LinearGradientBrush(top, bot, new Point(0, 0), new Point(0, baseY)) { MappingMode = BrushMappingMode.Absolute };
                var lit = new LinearGradientBrush(Color.FromArgb(255, 255, 255, 255), Color.FromArgb(230, 0xc4, 0xd4, 0xff), new Point(0, baseY), new Point(0, 0)) { MappingMode = BrushMappingMode.Absolute };
                double blur = 6 + (1 - depth) * 6;
                clouds.Add(new Cl
                {
                    W = cw, H = ch,
                    X = r.NextDouble() * (W + cw) - cw,
                    Y = -ch * .35 + depth * H * (.10 + cover * .22) + r.NextDouble() * 30,
                    Speed = (.35 + depth * .65),
                    Alpha = (.55 + depth * .4) * Math.Min(1, .5 + cover),
                    Img = Theater.Soft(shape, fill, blur, cw, ch),
                    Lit = dark > .5 ? Theater.Soft(shape, lit, blur * 1.6, cw, ch) : null,
                });
            }

            if (fog)
            {
                var mc = Theater.Lerp(Color.FromArgb(200, 0xe9, 0xee, 0xf4), Color.FromArgb(200, 0x8a, 0x95, 0xab), night);
                for (int i = 0; i < 5; i++)
                {
                    double mw = W * 1.6, mh = 70 + r.NextDouble() * 70;
                    var g = new GeometryGroup();
                    for (int j = 0; j < 7; j++)
                        g.Children.Add(new EllipseGeometry(new Point(mw * (.08 + j * .14), mh * .55), mw * .11, mh * (.22 + r.NextDouble() * .18)));
                    g.Freeze();
                    mist.Add(new Cl
                    {
                        W = mw, H = mh, X = -r.NextDouble() * mw * .4, Y = H * (.2 + i * .17) - mh / 2,
                        Speed = (i % 2 == 0 ? 1 : -1) * (.5 + r.NextDouble() * .5), Alpha = .35 + r.NextDouble() * .25,
                        Img = Theater.Soft(g, new SolidColorBrush(mc), 14, mw, mh),
                    });
                }
            }
            InvalidateVisual();
        }

        void Step(double t)
        {
            if (clouds.Count == 0 && mist.Count == 0) { lastT = t; return; }
            double dt = lastT < 0 ? 0 : Math.Min(.2, t - lastT);
            lastT = t;
            double W = ActualWidth;
            double px = 5 + Math.Min(wind, 40) * .55;   // pixels per second for the nearest layer
            foreach (var c in clouds)
            {
                c.X += px * c.Speed * dt;
                if (c.X > W + 10) c.X = -c.W - 10;
            }
            foreach (var m in mist)
            {
                m.X += 6 * m.Speed * dt;
                if (m.X > 0) m.Speed = -Math.Abs(m.Speed);
                if (m.X < W - m.W) m.Speed = Math.Abs(m.Speed);
            }
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double flash = Theater.Flash;
            foreach (var c in clouds)
            {
                var rect = new Rect(c.X, c.Y, c.W, c.H);
                dc.PushOpacity(c.Alpha);
                dc.DrawImage(c.Img, rect);
                dc.Pop();
                if (c.Lit != null && flash > .02)
                {
                    dc.PushOpacity(Math.Min(1, flash * 1.1) * c.Alpha);
                    dc.DrawImage(c.Lit, rect);
                    dc.Pop();
                }
            }
            double t = Animator.Now;
            foreach (var m in mist)
            {
                double breathe = Animator.IsRunning ? .85 + .15 * Math.Sin(t * .3 + m.Y) : 1;
                dc.PushOpacity(m.Alpha * breathe);
                dc.DrawImage(m.Img, new Rect(m.X, m.Y, m.W, m.H));
                dc.Pop();
            }
        }
    }

    /// <summary>
    /// The widget's "window pane": raindrops that bead up and run down the glass in rain and storms,
    /// and frost creeping in from the corners in snow and hard cold.
    /// </summary>
    public sealed class GlassLayer : FrameworkElement
    {
        sealed class Bead { public double X, Y, R, V, Pause, Wob; public bool Runner; }

        readonly List<Bead> beads = new();
        readonly List<Bead> runners = new();
        readonly Random rnd = new();
        string mode = "";
        double lastT = -1;
        DrawingGroup frost;
        readonly List<Point> sparkles = new();

        static readonly Brush DropBody, DropHi, DropShade, Trail;
        static GlassLayer()
        {
            var body = new RadialGradientBrush { GradientOrigin = new Point(.35, .3) };
            body.GradientStops.Add(new GradientStop(Color.FromArgb(70, 255, 255, 255), 0));
            body.GradientStops.Add(new GradientStop(Color.FromArgb(18, 220, 235, 255), .55));
            body.GradientStops.Add(new GradientStop(Color.FromArgb(80, 20, 35, 60), 1));
            body.Freeze(); DropBody = body;
            DropHi = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)); DropHi.Freeze();
            DropShade = new SolidColorBrush(Color.FromArgb(40, 10, 20, 40)); DropShade.Freeze();
            Trail = new SolidColorBrush(Color.FromArgb(30, 220, 235, 255)); Trail.Freeze();
        }

        public GlassLayer()
        {
            IsHitTestVisible = false;
            Animator.Tick += Step;
            SizeChanged += (_, __) => Seed();
        }

        /// <summary>"rain", "storm", "frost" or "" for a clear pane.</summary>
        public string Mode
        {
            get => mode;
            set { value ??= ""; if (value == mode) return; mode = value; Seed(); }
        }

        void Seed()
        {
            beads.Clear(); runners.Clear(); frost = null; sparkles.Clear();
            double W = ActualWidth, H = ActualHeight;
            if (W < 10 || H < 10) return;
            if (mode is "rain" or "storm")
                for (int i = 0; i < (mode == "storm" ? 55 : 38); i++) beads.Add(NewBead(W, H));
            if (mode == "frost") BuildFrost(W, H);
            InvalidateVisual();
        }

        Bead NewBead(double W, double H) => new()
        {
            X = rnd.NextDouble() * W, Y = rnd.NextDouble() * H,
            R = .8 + Math.Pow(rnd.NextDouble(), 2.5) * 2.6,
        };

        void BuildFrost(double W, double H)
        {
            var g = new DrawingGroup();
            var r = new Random(11);
            using (var dc = g.Open())
            {
                foreach (var (cx, cy) in new[] { (0.0, 0.0), (W, 0.0), (0.0, H), (W, H) })
                {
                    var rg = new RadialGradientBrush { Center = new Point(cx, cy), GradientOrigin = new Point(cx, cy), RadiusX = W * .55, RadiusY = W * .55, MappingMode = BrushMappingMode.Absolute };
                    rg.GradientStops.Add(new GradientStop(Color.FromArgb(95, 235, 245, 255), 0));
                    rg.GradientStops.Add(new GradientStop(Color.FromArgb(30, 220, 235, 255), .45));
                    rg.GradientStops.Add(new GradientStop(Color.FromArgb(0, 220, 235, 255), 1));
                    dc.DrawRectangle(rg, null, new Rect(0, 0, W, H));
                    // feathery ice crystals growing in from the corner
                    var pen = new Pen(new SolidColorBrush(Color.FromArgb(70, 245, 250, 255)), .8);
                    for (int i = 0; i < 9; i++)
                    {
                        double ang = Math.Atan2(H / 2 - cy, W / 2 - cx) + (r.NextDouble() - .5) * 1.4;
                        Fern(dc, pen, new Point(cx, cy), ang, 40 + r.NextDouble() * 70, 3, r);
                    }
                    for (int i = 0; i < 6; i++)
                        sparkles.Add(new Point(cx + (W / 2 - cx) * r.NextDouble() * .35, cy + (H / 2 - cy) * r.NextDouble() * .18));
                }
            }
            g.Freeze();
            frost = g;
        }

        static void Fern(DrawingContext dc, Pen pen, Point p, double ang, double len, int depth, Random r)
        {
            var q = new Point(p.X + Math.Cos(ang) * len, p.Y + Math.Sin(ang) * len);
            dc.DrawLine(pen, p, q);
            if (depth == 0) return;
            for (int i = 1; i <= 3; i++)
            {
                var m = new Point(p.X + (q.X - p.X) * i / 4, p.Y + (q.Y - p.Y) * i / 4);
                Fern(dc, pen, m, ang + .7, len * .38, depth - 1, r);
                Fern(dc, pen, m, ang - .7, len * .38, depth - 1, r);
            }
        }

        void Step(double t)
        {
            if (mode.Length == 0) { lastT = t; return; }
            double dt = lastT < 0 ? 0 : Math.Min(.2, t - lastT);
            lastT = t;
            double W = ActualWidth, H = ActualHeight;
            if (mode is "rain" or "storm")
            {
                // new beads land on the glass
                if (rnd.NextDouble() < (mode == "storm" ? .5 : .3) && beads.Count < 90) beads.Add(NewBead(W, H));
                // now and then a big bead gets heavy and starts to run
                if (runners.Count < (mode == "storm" ? 5 : 3) && rnd.NextDouble() < .02)
                    runners.Add(new Bead { X = rnd.NextDouble() * W, Y = -6 + rnd.NextDouble() * H * .4, R = 2.6 + rnd.NextDouble() * 1.8, V = 0, Runner = true, Wob = rnd.NextDouble() * 6 });
                for (int i = runners.Count - 1; i >= 0; i--)
                {
                    var d = runners[i];
                    // stick and slip: drops pause, then lurch down
                    if (d.Pause > 0) { d.Pause -= dt; continue; }
                    d.V = Math.Min(260, d.V + 420 * dt);
                    double dy = d.V * dt;
                    d.Y += dy; d.X += Math.Sin(d.Y * .05 + d.Wob) * .4;
                    if (rnd.NextDouble() < .025) { d.Pause = .15 + rnd.NextDouble() * .5; d.V = 0; }
                    // leave a little bead behind now and then, and swallow beads in the way
                    if (rnd.NextDouble() < .12) beads.Add(new Bead { X = d.X + (rnd.NextDouble() - .5) * 2, Y = d.Y - d.R * 2, R = .6 + rnd.NextDouble() * .7 });
                    beads.RemoveAll(b => Math.Abs(b.X - d.X) < d.R + b.R && Math.Abs(b.Y - d.Y) < d.R + b.R && b.Y > d.Y - d.R * 3);
                    if (d.Y > H + 10) runners.RemoveAt(i);
                }
                if (beads.Count > 80) beads.RemoveAt(0);
            }
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (mode.Length == 0) return;
            if (frost != null)
            {
                dc.DrawDrawing(frost);
                double t = Animator.Now;
                if (Animator.IsRunning)
                    for (int i = 0; i < sparkles.Count; i++)
                    {
                        double a = Math.Pow(Math.Max(0, Math.Sin(t * 1.7 + i * 2.3)), 8);
                        if (a < .05) continue;
                        var p = sparkles[i];
                        var pen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(a * 220), 255, 255, 255)), .8);
                        dc.DrawLine(pen, new Point(p.X - 4 * a, p.Y), new Point(p.X + 4 * a, p.Y));
                        dc.DrawLine(pen, new Point(p.X, p.Y - 4 * a), new Point(p.X, p.Y + 4 * a));
                    }
                return;
            }
            foreach (var b in beads) DrawDrop(dc, b);
            foreach (var d in runners)
            {
                // a faint wet trail above a running drop
                dc.DrawRectangle(Trail, null, new Rect(d.X - d.R * .45, d.Y - 60, d.R * .9, 60));
                DrawDrop(dc, d);
            }
        }

        static void DrawDrop(DrawingContext dc, Bead d)
        {
            var c = new Point(d.X, d.Y);
            double ry = d.Runner ? d.R * 1.25 : d.R;
            dc.DrawEllipse(DropShade, null, new Point(c.X + .6, c.Y + .9), d.R, ry);
            dc.DrawEllipse(DropBody, null, c, d.R, ry);
            if (d.R > 1.2) dc.DrawEllipse(DropHi, null, new Point(c.X - d.R * .35, c.Y - ry * .4), d.R * .22, d.R * .22);
        }
    }
}
