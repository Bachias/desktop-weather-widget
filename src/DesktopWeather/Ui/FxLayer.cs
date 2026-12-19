using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace DesktopWeather.Ui
{
    /// <summary>
    /// Weather particles drawn behind the widget content: rain in layers with splashes, snow with drifting
    /// gusts, thunderstorms with real forked lightning and a thunder rumble, New Year fireworks with rockets,
    /// and gentle extras: falling leaves in fall, blossom petals in spring, fireflies on summer nights,
    /// wind streaks on blustery days and heat shimmer when it's hot.
    /// </summary>
    public sealed class FxLayer : FrameworkElement
    {
        sealed class P
        {
            public double X, Y, Z, V, R, Ph, Vx, Vy, Life = 1, Decay, Spin, Ang, Px, Py;
            public int Kind; public Brush C; public Color Col;
        }

        readonly List<P> parts = new();     // rain / snow
        readonly List<P> amb = new();       // leaves, petals, fireflies, wind streaks, heat lines
        readonly List<P> splash = new();
        readonly List<P> rockets = new();
        readonly List<P> sparks = new();
        readonly List<(double x, double y, Color c, double t0)> glows = new();
        readonly Random rnd = new();
        string mode = "", ambient = "";
        double wind;
        double lastT = -1, lastBurst, nextStrike = 4, strikeAt = -100, thunderAt = -1, gustStart = -100, gustDir = 1;
        bool sheet;
        List<List<Point>> bolt;
        TranslateTransform shake;

        static readonly Brush[] SnowB = { Frozen(new SolidColorBrush(Color.FromArgb(0x70, 255, 255, 255))), Frozen(new SolidColorBrush(Color.FromArgb(0xb0, 255, 255, 255))), Frozen(new SolidColorBrush(Color.FromArgb(0xee, 255, 255, 255))) };
        static readonly Pen[] RainPens =
        {
            FrozenPen(new Pen(new SolidColorBrush(Color.FromArgb(0x38, 200, 220, 255)), .8)),
            FrozenPen(new Pen(new SolidColorBrush(Color.FromArgb(0x60, 210, 230, 255)), 1.1)),
            FrozenPen(new Pen(new SolidColorBrush(Color.FromArgb(0x90, 225, 238, 255)), 1.6)),
        };
        static readonly Pen SplashPen = FrozenPen(new Pen(new SolidColorBrush(Color.FromArgb(0x90, 225, 238, 255)), .9));
        static readonly Brush Bokeh = MakeGlow(Colors.White, .45, 0);
        static readonly Brush FireflyGlow = MakeGlow(Color.FromRgb(0xd8, 0xff, 0x7a), .9, 0);
        static readonly Brush FireflyCore = Frozen(new SolidColorBrush(Color.FromRgb(0xf4, 0xff, 0xc8)));
        static readonly Color[] BurstCols = { C("#ffd43b"), C("#ff6b6b"), C("#74c0fc"), C("#69db7c"), C("#f783ac"), C("#ffffff"), C("#b197fc"), C("#ffa94d") };
        static readonly Color[] LeafCols = { C("#d9480f"), C("#e67700"), C("#f08c00"), C("#c92a2a"), C("#a0522d"), C("#fab005") };
        static readonly Color[] PetalCols = { C("#ffdeeb"), C("#fcc2d7"), C("#fff0f6"), C("#ffffff"), C("#faa2c1") };
        static readonly Geometry LeafGeo = Geo("M0,-7 C5,-5 6,2 0,8 C-6,2 -5,-5 0,-7 Z M0,-7 L0,8");
        static readonly Geometry PetalGeo = Geo("M0,-4 C3,-3 3,3 0,4 C-3,3 -3,-3 0,-4 Z");

        static Color C(string h) => (Color)ColorConverter.ConvertFromString(h);
        static Brush Frozen(Brush b) { b.Freeze(); return b; }
        static Pen FrozenPen(Pen p) { p.Freeze(); return p; }
        static Geometry Geo(string d) { var g = Geometry.Parse(d); g.Freeze(); return g; }
        static Color A(Color c, double a) => Color.FromArgb((byte)Math.Clamp(a * 255, 0, 255), c.R, c.G, c.B);
        static Brush MakeGlow(Color c, double a0, double a1)
        {
            var b = new RadialGradientBrush();
            b.GradientStops.Add(new GradientStop(A(c, a0), 0));
            b.GradientStops.Add(new GradientStop(A(c, a0 * .3), .4));
            b.GradientStops.Add(new GradientStop(A(c, a1), 1));
            b.Freeze();
            return b;
        }

        public FxLayer()
        {
            IsHitTestVisible = false;
            Animator.Tick += Step;
            Animator.StateChanged += () =>
            {
                if (Animator.IsRunning) return;
                Theater.Flash = 0; bolt = null;
                if (shake != null) { shake.X = 0; shake.Y = 0; }
                InvalidateVisual();
            };
            SizeChanged += (_, __) => { Seed(); SeedAmbient(); };
        }

        /// <summary>The content that shudders when thunder rolls.</summary>
        public FrameworkElement ShakeTarget
        {
            set { shake = new TranslateTransform(); value.RenderTransform = shake; }
        }

        /// <summary>"snow", "rain", "storm", "fireworks" or "".</summary>
        public string Mode
        {
            get => mode;
            set
            {
                if (value == mode) return;
                mode = value ?? "";
                Seed();
            }
        }

        /// <summary>"leaves", "petals", "fireflies", "heat" or "", plus the wind in mph (adds streaks when blustery).</summary>
        public void SetAmbient(string kind, double windMph)
        {
            kind ??= "";
            bool windyChanged = (windMph >= 18) != (wind >= 18);
            wind = windMph;
            if (kind == ambient && !windyChanged) return;
            ambient = kind;
            SeedAmbient();
        }

        void Seed()
        {
            parts.Clear(); splash.Clear(); rockets.Clear(); sparks.Clear(); glows.Clear(); bolt = null; Theater.Flash = 0;
            double W = ActualWidth, H = ActualHeight;
            int n = mode == "snow" ? 120 : mode == "rain" ? 140 : mode == "storm" ? 190 : 0;
            for (int i = 0; i < n; i++)
            {
                double z = Math.Pow(rnd.NextDouble(), .7); // more near particles than far ones
                var p = new P { X = rnd.NextDouble() * W, Y = rnd.NextDouble() * H, Z = z, Ph = rnd.NextDouble() * 6.28 };
                if (mode == "snow")
                {
                    p.V = .4 + z * 1.9; p.R = .7 + z * 2.4;
                    if (i < 7) { p.Kind = 1; p.Z = 1.2; p.R = 6 + rnd.NextDouble() * 6; p.V = 2.2 + rnd.NextDouble(); } // big soft flakes right in front
                }
                else { p.V = 10 + z * 16; p.R = 7 + z * 16; }
                parts.Add(p);
            }
            nextStrike = Animator.Now + 2 + rnd.NextDouble() * 3;
            InvalidateVisual();
        }

        void SeedAmbient()
        {
            amb.Clear();
            double W = ActualWidth, H = ActualHeight;
            if (W < 10) return;
            int n = ambient switch { "leaves" => 9 + (int)Math.Min(16, wind * .6), "petals" => 14 + (int)Math.Min(10, wind * .4), "fireflies" => 18, "heat" => 7, _ => 0 };
            for (int i = 0; i < n; i++) amb.Add(NewAmbient(W, H, true));
            if (wind >= 18) for (int i = 0; i < 7; i++) amb.Add(NewStreak(W, H, true));
            InvalidateVisual();
        }

        P NewAmbient(double W, double H, bool anywhere)
        {
            var p = new P { Ph = rnd.NextDouble() * 6.28, Z = .5 + rnd.NextDouble() * .5 };
            switch (ambient)
            {
                case "leaves":
                case "petals":
                    p.Kind = ambient == "leaves" ? 1 : 2;
                    p.X = anywhere ? rnd.NextDouble() * W : -20 - rnd.NextDouble() * 40;
                    p.Y = anywhere ? rnd.NextDouble() * H : rnd.NextDouble() * H * .6 - 20;
                    if (!anywhere && rnd.NextDouble() < .5) { p.X = rnd.NextDouble() * W; p.Y = -20; }
                    p.V = (p.Kind == 1 ? .9 : .55) + rnd.NextDouble() * .7;
                    p.Spin = (rnd.NextDouble() - .5) * .12; p.Ang = rnd.NextDouble() * 360;
                    p.R = p.Kind == 1 ? .9 + rnd.NextDouble() * .7 : .8 + rnd.NextDouble() * .5;
                    var cols = p.Kind == 1 ? LeafCols : PetalCols;
                    p.C = Frozen(new SolidColorBrush(A(cols[rnd.Next(cols.Length)], .9)));
                    break;
                case "fireflies":
                    p.Kind = 3; p.X = rnd.NextDouble() * W; p.Y = H * (.35 + rnd.NextDouble() * .6);
                    p.Vx = .2 + rnd.NextDouble() * .5; p.Vy = .2 + rnd.NextDouble() * .5; p.R = 2 + rnd.NextDouble() * 1.5;
                    break;
                case "heat":
                    p.Kind = 4; p.X = rnd.NextDouble() * W; p.Y = anywhere ? rnd.NextDouble() * H : H + 20;
                    p.V = .5 + rnd.NextDouble() * .6; p.R = 50 + rnd.NextDouble() * 90;
                    break;
            }
            return p;
        }

        P NewStreak(double W, double H, bool anywhere) => new()
        {
            Kind = 5, X = anywhere ? rnd.NextDouble() * W : -160 - rnd.NextDouble() * W, Y = rnd.NextDouble() * H,
            V = 9 + rnd.NextDouble() * 9 + wind * .15, R = 50 + rnd.NextDouble() * 90, Ph = rnd.NextDouble() * 6.28, Z = .4 + rnd.NextDouble() * .6
        };

        // ---------- lightning ----------
        List<Point> Jag(Point a, Point b, double spread, int gens)
        {
            var pts = new List<Point> { a, b };
            for (int g = 0; g < gens; g++)
            {
                var next = new List<Point> { pts[0] };
                for (int i = 1; i < pts.Count; i++)
                {
                    var p0 = pts[i - 1]; var p1 = pts[i];
                    var m = new Point((p0.X + p1.X) / 2 + (rnd.NextDouble() - .5) * spread, (p0.Y + p1.Y) / 2 + (rnd.NextDouble() - .5) * spread * .3);
                    next.Add(m); next.Add(p1);
                }
                pts = next; spread *= .55;
            }
            return pts;
        }

        void Strike(double t)
        {
            double W = ActualWidth, H = ActualHeight;
            strikeAt = t;
            sheet = rnd.NextDouble() < .35; // sometimes it's just the clouds lighting up
            bolt = null;
            if (!sheet)
            {
                var start = new Point(W * (.15 + rnd.NextDouble() * .7), -10);
                var end = new Point(start.X + (rnd.NextDouble() - .5) * W * .5, H * (.45 + rnd.NextDouble() * .4));
                var main = Jag(start, end, W * .35, 6);
                bolt = new List<List<Point>> { main };
                for (int b = 0; b < 3 + rnd.Next(3); b++)
                {
                    var from = main[4 + rnd.Next(Math.Max(1, main.Count / 2))];
                    double dir = rnd.NextDouble() < .5 ? -1 : 1;
                    var to = new Point(from.X + dir * (30 + rnd.NextDouble() * 70), from.Y + 40 + rnd.NextDouble() * 90);
                    bolt.Add(Jag(from, to, 40, 4));
                }
            }
            thunderAt = t + .35 + rnd.NextDouble() * 1.1;
            nextStrike = t + 3.5 + rnd.NextDouble() * 6;
        }

        // brightness over the first ~0.6 s of a strike: a bright flash, a flicker and a fading afterglow
        static double FlashCurve(double s)
        {
            double[] ts = { 0, .05, .09, .14, .2, .27, .34, .6 };
            double[] vs = { 1, .25, .95, .15, .55, .08, .25, 0 };
            if (s < 0 || s >= ts[^1]) return 0;
            for (int i = 1; i < ts.Length; i++)
                if (s < ts[i]) return vs[i - 1] + (vs[i] - vs[i - 1]) * (s - ts[i - 1]) / (ts[i] - ts[i - 1]);
            return 0;
        }

        // ---------- fireworks ----------
        void Launch()
        {
            double W = ActualWidth, H = ActualHeight;
            rockets.Add(new P { X = W * (.15 + rnd.NextDouble() * .7), Y = H + 5, Vx = (rnd.NextDouble() - .5) * 1.2, Vy = -(10 + rnd.NextDouble() * 4), Py = H * (.08 + rnd.NextDouble() * .3), Col = BurstCols[rnd.Next(BurstCols.Length)] });
        }

        void Burst(P r, double t)
        {
            int kind = rnd.Next(4); // 0 peony, 1 ring, 2 willow, 3 crackle
            var col = r.Col;
            int n = kind == 1 ? 40 : kind == 2 ? 55 : 64;
            for (int i = 0; i < n; i++)
            {
                double a = kind == 1 ? i / (double)n * 6.283 : rnd.NextDouble() * 6.283;
                double sp = kind == 1 ? 4.2 : kind == 2 ? 2 + rnd.NextDouble() * 2.6 : 1.5 + rnd.NextDouble() * 4;
                sparks.Add(new P
                {
                    X = r.X, Y = r.Y, Px = r.X, Py = r.Y, Vx = Math.Cos(a) * sp, Vy = Math.Sin(a) * sp, Kind = kind,
                    Col = kind == 2 ? C("#ffd8a8") : (rnd.NextDouble() < .15 ? Colors.White : col),
                    Decay = kind == 2 ? .011 : .02 + rnd.NextDouble() * .01,
                });
            }
            glows.Add((r.X, r.Y, col, t));
        }

        // ---------- per frame ----------
        void Step(double t)
        {
            double dt = lastT < 0 ? 1 / Animator.Fps : Math.Clamp(t - lastT, 0, .2);
            lastT = t;
            double f = dt * 30; // speeds below are per 30 fps frame
            if (mode.Length == 0 && amb.Count == 0) return;
            double W = ActualWidth, H = ActualHeight;
            double slant = Math.Clamp(.08 + wind * .012, .08, .55);

            if (mode == "snow")
            {
                double g = t - gustStart;
                if (g > 6 && rnd.NextDouble() < .004 + wind * .0002) { gustStart = t; gustDir = rnd.NextDouble() < .75 ? 1 : -1; g = 0; }
                double gust = g < 3 ? Math.Sin(g / 3 * Math.PI) * (2.5 + wind * .06) * gustDir : 0;
                double drift = Math.Min(wind, 30) * .03;
                foreach (var p in parts)
                {
                    p.Y += p.V * f; p.Ph += .04 * f;
                    p.X += (Math.Sin(p.Ph) * (.5 + p.Z * .6) + (drift + gust) * (.4 + p.Z)) * f;
                    if (p.Y > H + p.R) { p.Y = -p.R * 2; p.X = rnd.NextDouble() * W; }
                    if (p.X > W + 12) p.X = -10; else if (p.X < -12) p.X = W + 10;
                }
            }
            else if (mode is "rain" or "storm")
            {
                foreach (var p in parts)
                {
                    p.Y += p.V * f; p.X += p.V * slant * f;
                    if (p.Y > H)
                    {
                        if (p.Z > .6 && splash.Count < 40) splash.Add(new P { X = p.X, Y = H - 4 - rnd.NextDouble() * 26, Life = 1, R = 2 + p.Z * 3 });
                        p.Y = -p.R - rnd.NextDouble() * 40; p.X = rnd.NextDouble() * (W + H * slant) - H * slant;
                    }
                }
                for (int i = splash.Count - 1; i >= 0; i--) { splash[i].Life -= .12 * f; if (splash[i].Life <= 0) splash.RemoveAt(i); }
                if (mode == "storm")
                {
                    if (t >= nextStrike) Strike(t);
                    Theater.Flash = FlashCurve(t - strikeAt) * (sheet ? .7 : 1);
                    if (shake != null)
                    {
                        double s = t - thunderAt;
                        if (s >= 0 && s < .8)
                        {
                            double amp = 2.6 * (1 - s / .8);
                            shake.X = Math.Sin(s * 63) * amp; shake.Y = Math.Sin(s * 47 + 1) * amp * .6;
                        }
                        else if (shake.X != 0 || shake.Y != 0) { shake.X = 0; shake.Y = 0; }
                    }
                }
            }
            else if (mode == "fireworks")
            {
                if (t - lastBurst > .8 + rnd.NextDouble() * .9) { Launch(); lastBurst = t; }
                for (int i = rockets.Count - 1; i >= 0; i--)
                {
                    var r = rockets[i];
                    r.X += r.Vx * f; r.Y += r.Vy * f; r.Vy += .16 * f;
                    if (rnd.NextDouble() < .8)
                        sparks.Add(new P { X = r.X, Y = r.Y, Px = r.X, Py = r.Y, Vx = (rnd.NextDouble() - .5) * .6, Vy = .6 + rnd.NextDouble(), Col = C("#ffe8a3"), Decay = .07, Kind = 9 });
                    if (r.Y <= r.Py || r.Vy >= -.8) { Burst(r, t); rockets.RemoveAt(i); }
                }
                for (int i = sparks.Count - 1; i >= 0; i--)
                {
                    var p = sparks[i];
                    p.Px = p.X; p.Py = p.Y;
                    double drag = p.Kind == 2 ? .955 : .965;
                    p.X += p.Vx * f; p.Y += p.Vy * f;
                    p.Vx *= Math.Pow(drag, f); p.Vy = p.Vy * Math.Pow(drag, f) + (p.Kind == 2 ? .07 : .09) * f;
                    p.Life -= p.Decay * f;
                    if (p.Life <= 0) sparks.RemoveAt(i);
                }
                glows.RemoveAll(g => t - g.t0 > .5);
            }

            // ambient extras
            for (int i = 0; i < amb.Count; i++)
            {
                var p = amb[i];
                switch (p.Kind)
                {
                    case 1:
                    case 2:
                        p.Ph += .05 * f;
                        p.X += (Math.Min(wind, 35) * .07 + .3 + Math.Sin(p.Ph) * 1.1) * f;
                        p.Y += (p.V + Math.Cos(p.Ph * .7) * .35) * f;
                        p.Ang += p.Spin * 57 * f;
                        if (p.Y > H + 20 || p.X > W + 25) amb[i] = NewAmbient(W, H, false);
                        break;
                    case 3:
                        p.Ph += .02 * f;
                        p.X += Math.Sin(p.Ph * 1.3 + p.Vx * 9) * p.Vx * f;
                        p.Y += Math.Cos(p.Ph * 1.1 + p.Vy * 7) * p.Vy * .7 * f;
                        if (p.X < -10 || p.X > W + 10 || p.Y < H * .25 || p.Y > H + 10) amb[i] = NewAmbient(W, H, true);
                        break;
                    case 4:
                        p.Y -= p.V * f; p.Ph += .06 * f;
                        if (p.Y < -p.R) amb[i] = NewAmbient(W, H, false);
                        break;
                    case 5:
                        p.X += p.V * f; p.Ph += .1 * f;
                        if (p.X > W + 20) amb[i] = NewStreak(W, H, false);
                        break;
                }
            }
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double W = ActualWidth, H = ActualHeight;
            double t = Animator.Now;
            bool live = Animator.IsRunning;

            // ambient extras sit furthest back
            foreach (var p in amb)
            {
                switch (p.Kind)
                {
                    case 1:
                    case 2:
                    {
                        double flip = Math.Cos(p.Ph * 1.7); // tumbling: the leaf turns edge-on and back
                        var m = new Matrix();
                        m.Scale(p.R * (Math.Abs(flip) * .85 + .15), p.R);
                        m.Rotate(p.Ang);
                        m.Translate(p.X, p.Y);
                        dc.PushTransform(new MatrixTransform(m));
                        dc.DrawGeometry(p.C, null, p.Kind == 1 ? LeafGeo : PetalGeo);
                        dc.Pop();
                        break;
                    }
                    case 3:
                    {
                        double blink = live ? Math.Pow(Math.Max(0, Math.Sin(t * (1.1 + p.Vx) + p.Ph)), 3) : .5;
                        if (blink < .03) break;
                        dc.PushOpacity(blink);
                        dc.DrawEllipse(FireflyGlow, null, new Point(p.X, p.Y), p.R * 5, p.R * 5);
                        dc.DrawEllipse(FireflyCore, null, new Point(p.X, p.Y), p.R * .55, p.R * .55);
                        dc.Pop();
                        break;
                    }
                    case 4:
                    {
                        // a wobbling column of rising warm air
                        var g = new StreamGeometry();
                        using (var c = g.Open())
                        {
                            c.BeginFigure(new Point(p.X, p.Y), false, false);
                            for (int k = 1; k <= 8; k++)
                            {
                                double y = p.Y - p.R * k / 8;
                                c.LineTo(new Point(p.X + Math.Sin(p.Ph + k * .9) * 5, y), true, true);
                            }
                        }
                        double a = .10 * Math.Clamp(p.Y / H, 0, 1);
                        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb((byte)(a * 255), 255, 240, 210)), 3), g);
                        break;
                    }
                    case 5:
                    {
                        var lg = new LinearGradientBrush(Color.FromArgb(0, 255, 255, 255), Color.FromArgb((byte)(70 * p.Z), 255, 255, 255), 0);
                        var g = new StreamGeometry();
                        using (var c = g.Open())
                        {
                            c.BeginFigure(new Point(p.X - p.R, p.Y), false, false);
                            c.QuadraticBezierTo(new Point(p.X - p.R / 2, p.Y + Math.Sin(p.Ph) * 4 + 6), new Point(p.X, p.Y), true, true);
                        }
                        dc.DrawGeometry(null, new Pen(lg, 1.2), g);
                        break;
                    }
                }
            }

            if (mode.Length == 0) return;
            if (mode == "snow")
            {
                foreach (var p in parts)
                {
                    if (p.Kind == 1) dc.DrawEllipse(Bokeh, null, new Point(p.X, p.Y), p.R, p.R);
                    else dc.DrawEllipse(SnowB[p.Z < .35 ? 0 : p.Z < .7 ? 1 : 2], null, new Point(p.X, p.Y), p.R, p.R);
                }
            }
            else if (mode is "rain" or "storm")
            {
                double slant = Math.Clamp(.08 + wind * .012, .08, .55);
                for (int layer = 0; layer < 3; layer++)
                {
                    var g = new StreamGeometry();
                    using (var c = g.Open())
                        foreach (var p in parts)
                        {
                            int l = p.Z < .4 ? 0 : p.Z < .75 ? 1 : 2;
                            if (l != layer) continue;
                            c.BeginFigure(new Point(p.X, p.Y), false, false);
                            c.LineTo(new Point(p.X - p.R * slant, p.Y - p.R), true, false);
                        }
                    g.Freeze();
                    dc.DrawGeometry(null, RainPens[layer], g);
                }
                foreach (var s in splash)
                {
                    double k = 1 - s.Life;
                    dc.PushOpacity(s.Life);
                    dc.DrawEllipse(null, SplashPen, new Point(s.X, s.Y), s.R * (.6 + k * 1.6), s.R * (.2 + k * .4));
                    dc.DrawEllipse(SnowB[1], null, new Point(s.X - s.R * k, s.Y - 5 * Math.Sin(k * Math.PI)), .8, .8);
                    dc.DrawEllipse(SnowB[1], null, new Point(s.X + s.R * k, s.Y - 5 * Math.Sin(k * Math.PI)), .8, .8);
                    dc.Pop();
                }
                double fl = Theater.Flash;
                if (fl > 0)
                {
                    dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(fl * .32 * 255), 225, 232, 255)), null, new Rect(0, 0, W, H));
                    if (bolt != null && fl > .12)
                    {
                        var glow = new Pen(new SolidColorBrush(Color.FromArgb((byte)(fl * 70), 170, 190, 255)), 9) { LineJoin = PenLineJoin.Round };
                        var mid = new Pen(new SolidColorBrush(Color.FromArgb((byte)(fl * 140), 200, 215, 255)), 3.5) { LineJoin = PenLineJoin.Round };
                        var core = new Pen(new SolidColorBrush(Color.FromArgb((byte)(fl * 255), 255, 255, 255)), 1.5) { LineJoin = PenLineJoin.Round };
                        for (int b = 0; b < bolt.Count; b++)
                        {
                            var g = new StreamGeometry();
                            using (var c = g.Open())
                            {
                                c.BeginFigure(bolt[b][0], false, false);
                                for (int i = 1; i < bolt[b].Count; i++) c.LineTo(bolt[b][i], true, true);
                            }
                            g.Freeze();
                            if (b == 0) dc.DrawGeometry(null, glow, g);
                            dc.DrawGeometry(null, mid, g);
                            dc.DrawGeometry(null, b == 0 ? core : new Pen(core.Brush, .8), g);
                        }
                    }
                }
            }
            else if (mode == "fireworks")
            {
                foreach (var g in glows)
                {
                    double k = (t - g.t0) / .5;
                    if (k < 0 || k > 1) continue;
                    var br = new RadialGradientBrush(A(g.c, .45 * (1 - k)), A(g.c, 0));
                    dc.DrawEllipse(br, null, new Point(g.x, g.y), 70 + k * 40, 70 + k * 40);
                }
                foreach (var r in rockets)
                    dc.DrawEllipse(SnowB[2], null, new Point(r.X, r.Y), 1.6, 1.6);
                foreach (var p in sparks)
                {
                    double a = Math.Max(0, p.Life);
                    if (p.Kind == 3 && p.Life < .25)
                    {
                        // crackle: glitter flashes as the spark burns out
                        if (((int)(t * 30 + p.X)) % 3 != 0) continue;
                        dc.DrawEllipse(SnowB[2], null, new Point(p.X, p.Y), 1.4, 1.4);
                        continue;
                    }
                    var col = A(p.Col, a);
                    var br = new SolidColorBrush(col);
                    if (p.Kind != 9) dc.DrawLine(new Pen(br, p.Kind == 2 ? 1.2 : 1.6), new Point(p.Px - (p.X - p.Px) * 1.5, p.Py - (p.Y - p.Py) * 1.5), new Point(p.X, p.Y));
                    dc.DrawEllipse(br, null, new Point(p.X, p.Y), p.Kind == 9 ? 1 : 1.5, p.Kind == 9 ? 1 : 1.5);
                }
            }
        }
    }
}
