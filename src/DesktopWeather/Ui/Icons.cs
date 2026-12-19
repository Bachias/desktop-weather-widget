using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using SPath = System.Windows.Shapes.Path;

namespace DesktopWeather.Ui
{
    /// <summary>Animated vector weather icons drawn on a 64x64 canvas.</summary>
    public static class Icons
    {
        public const string Group = "weather";

        static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        static SolidColorBrush B(string hex, double op = 1) { var b = new SolidColorBrush(C(hex)) { Opacity = op }; b.Freeze(); return b; }

        /// <summary>WPF's path parser is stricter than SVG's, so put a space before every minus sign.</summary>
        static Geometry G(string d)
        {
            d = Regex.Replace(d, @"(?<=[0-9.])-", " -");
            var g = Geometry.Parse(d);
            g.Freeze();
            return g;
        }

        static LinearGradientBrush Lin(params (double o, string c)[] stops)
        {
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            foreach (var (o, c) in stops) b.GradientStops.Add(new GradientStop(C(c), o));
            b.Freeze();
            return b;
        }

        static readonly Brush CloudFill = Lin((0, "#ffffff"), (.55, "#f1f5fa"), (1, "#c5d2e2"));
        static readonly Brush CloudDark = Lin((0, "#dee2e6"), (1, "#6c7a91"));
        static readonly Brush DropFill = Lin((0, "#d0ebff"), (1, "#1c7ed6"));
        static readonly Brush BoltFill = Lin((0, "#fff3bf"), (.5, "#ffd43b"), (1, "#f76707"));
        static readonly Brush SunFill = Radial(.38, .32, .72, (0, "#fff9db"), (.4, "#ffd43b"), (1, "#f08c00"));
        static readonly Brush MoonFill = Radial(.35, .30, .80, (0, "#ffffff"), (1, "#bfc8d6"));
        static readonly Brush GlowFill = Radial(.5, .5, .5, (0, "#ccffd43b"), (.6, "#55ffd43b"), (1, "#00ffd43b"));

        static Brush Radial(double cx, double cy, double r, params (double o, string c)[] stops)
        {
            var b = new RadialGradientBrush { Center = new Point(cx, cy), GradientOrigin = new Point(cx, cy), RadiusX = r, RadiusY = r };
            foreach (var (o, c) in stops) b.GradientStops.Add(new GradientStop(C(c), o));
            b.Freeze();
            return b;
        }

        static readonly Geometry CloudGeo = G("M20 48h28a10 10 0 0 0 0-20 14 14 0 0 0-27-3 11 11 0 0 0-1 23z");
        static readonly Geometry DropGeo = G("M0 0c-3 4.5-4.2 6.5-4.2 8.4a4.2 4.2 0 0 0 8.4 0C4.2 6.5 3 4.5 0 0z");
        static readonly Geometry FlakeGeo = MakeFlake(6.5);
        static readonly Brush SnowCloudFill = Lin((0, "#ffffff"), (.55, "#e3ebf5"), (1, "#a9bad1"));
        static readonly Brush FlakeEdge = B("#1d4f91");

        /// <summary>A six-armed snowflake with little V branches, centred on 0,0.</summary>
        static Geometry MakeFlake(double r)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
                for (int a = 0; a < 6; a++)
                {
                    double th = a * Math.PI / 3, co = Math.Cos(th), si = Math.Sin(th);
                    c.BeginFigure(new Point(0, 0), false, false);
                    c.LineTo(new Point(co * r, si * r), true, true);
                    var p = new Point(co * r * .58, si * r * .58);
                    foreach (var side in new[] { -1, 1 })
                    {
                        double b = th + side * Math.PI / 3.6;
                        c.BeginFigure(p, false, false);
                        c.LineTo(new Point(p.X + Math.Cos(b) * r * .38, p.Y + Math.Sin(b) * r * .38), true, true);
                    }
                }
            g.Freeze();
            return g;
        }
        static readonly Geometry MoonGeo = G("M40 10a20 20 0 1 0 14 30A16 16 0 0 1 40 10z");
        static readonly Geometry StarGeo = G("M50 14l1.2 2.8 2.8 1.2-2.8 1.2L50 22l-1.2-2.8-2.8-1.2 2.8-1.2z");
        static readonly Geometry BoltGeo = G("M35 33l-9 14h7.5l-4 13 13-17.5H35l5-9.5z");
        static readonly Geometry FogGeo = G("M12 44h40M18 52h34M12 60h28");
        static readonly Geometry TreeGeo = G("M0-30L-11-4h5L-14 12h28L6-4h5z");

        static double Ease(double p) => 0.5 - 0.5 * Math.Cos(p * Math.PI); // ease-in-out 0..1
        /// <summary>Eased 0 to 1 and back over one period.</summary>
        static double PingPong(double t, double period)
        {
            var f = (t % period) / period;
            return Ease(f < .5 ? f * 2 : 2 - f * 2);
        }

        // ---------- parts ----------
        static UIElement Cloud(double tx, double ty, double s, bool dark, bool snowy = false)
        {
            var inner = new Canvas { RenderTransform = new TransformGroup { Children = { new ScaleTransform(s, s), new TranslateTransform(tx, ty) } } };
            inner.Children.Add(new SPath { Data = CloudGeo, Fill = dark ? CloudDark : snowy ? SnowCloudFill : CloudFill });
            inner.Children.Add(new SPath { Data = CloudGeo, Stroke = B("#ffffff", .7), StrokeThickness = .8 });
            var bob = new TranslateTransform();
            var outer = new Canvas { RenderTransform = bob };
            outer.Children.Add(inner);
            Animator.Register(Group, t => bob.Y = -1.8 * PingPong(t, 4.5));
            return outer;
        }

        static UIElement Sun(double cx, double cy, double r)
        {
            var c = new Canvas();
            double gr = r * 1.6 * 1.6;
            var pulse = new ScaleTransform(1, 1, gr, gr);
            var glow = new Ellipse { Width = gr * 2, Height = gr * 2, Fill = GlowFill, Opacity = .55, RenderTransform = pulse };
            Canvas.SetLeft(glow, cx - gr); Canvas.SetTop(glow, cy - gr);
            c.Children.Add(glow);
            Animator.Register(Group, t => { var p = PingPong(t, 3); pulse.ScaleX = pulse.ScaleY = 1 + .15 * p; glow.Opacity = .55 * (1 - .45 * p); });

            var spin = new RotateTransform(0, cx, cy);
            var rays = new Canvas { RenderTransform = spin };
            double r1 = r * 1.45, r2 = r * 2.05;
            var raysGeo = new StreamGeometry();
            using (var g = raysGeo.Open())
                for (int a = 0; a < 360; a += 45)
                {
                    double th = a * Math.PI / 180, co = Math.Cos(th), si = Math.Sin(th);
                    g.BeginFigure(new Point(cx + co * r1, cy + si * r1), false, false);
                    g.LineTo(new Point(cx + co * r2, cy + si * r2), true, false);
                }
            raysGeo.Freeze();
            rays.Children.Add(new SPath { Data = raysGeo, Stroke = B("#fcc419"), StrokeThickness = r * .32, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            c.Children.Add(rays);
            Animator.Register(Group, t => spin.Angle = (t % 30) / 30 * 360);

            var disc = new Ellipse { Width = r * 2, Height = r * 2, Fill = SunFill };
            Canvas.SetLeft(disc, cx - r); Canvas.SetTop(disc, cy - r);
            c.Children.Add(disc);
            return c;
        }

        static UIElement Moon(double tx, double ty, double s)
        {
            // The moon icon shows tonight's real phase
            var (phase, illum) = Astro.Moon(DateTime.UtcNow);
            var c = new Canvas { RenderTransform = new TransformGroup { Children = { new ScaleTransform(s, s), new TranslateTransform(tx, ty) } } };
            var center = new Point(30, 30);
            const double r = 20;
            var dark = new Ellipse { Width = r * 2, Height = r * 2, Fill = B("#9aa8c8", .28) };
            Canvas.SetLeft(dark, center.X - r); Canvas.SetTop(dark, center.Y - r);
            c.Children.Add(dark);
            if (illum > .02)
            {
                var lit = SkyScene.MoonLit(center, r, phase, illum);
                c.Children.Add(new SPath { Data = lit, Fill = MoonFill });
                var seas = new Canvas { Clip = lit };
                foreach (var (dx, dy, er, ry) in new[] { (-.30, -.28, .26, .20), (.12, -.38, .20, .16), (.30, -.02, .22, .26), (-.12, .12, .30, .22), (-.38, .30, .16, .14) })
                {
                    var e = new Ellipse { Width = er * r * 2, Height = ry * r * 2, Fill = B("#8d96ab", .45) };
                    Canvas.SetLeft(e, center.X + dx * r - er * r); Canvas.SetTop(e, center.Y + dy * r - ry * r);
                    seas.Children.Add(e);
                }
                c.Children.Add(seas);
            }
            return c;
        }

        static UIElement Drop(double x, double y, double delay)
        {
            var tr = new TranslateTransform();
            var g = new Canvas { RenderTransform = tr };
            var p = new SPath { Data = DropGeo, Fill = DropFill };
            Canvas.SetLeft(p, x); Canvas.SetTop(p, y);
            g.Children.Add(p);
            Animator.Register(Group, t =>
            {
                var q = ((t + delay) % 1.15) / 1.15;
                tr.Y = -7 + 18 * q;
                g.Opacity = q < .25 ? q / .25 : 1 - (q - .25) / .75;
            });
            return g;
        }

        /// <summary>A bold snowflake (white with a dark blue edge so it reads at small sizes) that drifts down and slowly turns.</summary>
        static UIElement Flake(double x, double y, double delay, double scale = 1)
        {
            var tr = new TranslateTransform();
            var spin = new RotateTransform();
            var flake = new Canvas { RenderTransform = new TransformGroup { Children = { spin, new ScaleTransform(scale, scale), new TranslateTransform(x, y) } } };
            flake.Children.Add(new SPath { Data = FlakeGeo, Stroke = FlakeEdge, StrokeThickness = 4.2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round });
            flake.Children.Add(new SPath { Data = FlakeGeo, Stroke = Brushes.White, StrokeThickness = 2.2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round });
            var g = new Canvas { RenderTransform = tr };
            g.Children.Add(flake);
            Animator.Register(Group, t =>
            {
                var q = ((t + delay) % 3.2) / 3.2;
                tr.Y = -4 + 8 * q;
                tr.X = 1.6 * Math.Sin(q * Math.PI * 2);
                spin.Angle = (t + delay) * 25 % 360;
                g.Opacity = q < .15 ? .45 + .55 * q / .15 : q > .8 ? 1 - .55 * (q - .8) / .2 : 1;
            });
            return g;
        }

        // ---------- full icons ----------
        public static FrameworkElement Make(string kind, double size)
        {
            var c = new Canvas { Width = 64, Height = 64 };
            int dn = 0;
            double Dd() => -(dn++ % 3) * .38;
            double Fd() => -(dn++ % 3) * .9;
            switch (kind)
            {
                case "sun": c.Children.Add(Sun(32, 32, 12)); break;
                case "moon":
                    c.Children.Add(Moon(2, 2, 1));
                    c.Children.Add(new SPath { Data = StarGeo, Fill = Brushes.White });
                    break;
                case "part": c.Children.Add(Sun(24, 22, 9)); c.Children.Add(Cloud(6, 9, .86, false)); break;
                case "partn": c.Children.Add(Moon(-4, -4, .7)); c.Children.Add(Cloud(6, 9, .86, false)); break;
                case "rain":
                    c.Children.Add(Cloud(0, -9, 1, false));
                    c.Children.Add(Drop(21, 43, Dd())); c.Children.Add(Drop(33, 48, Dd())); c.Children.Add(Drop(45, 43, Dd()));
                    break;
                case "snow":
                    c.Children.Add(Cloud(1, -12, .96, false, true));
                    c.Children.Add(Flake(19, 47, Fd())); c.Children.Add(Flake(45, 47, Fd())); c.Children.Add(Flake(32, 55, Fd(), 1.1));
                    break;
                case "mix":
                    c.Children.Add(Cloud(1, -12, .96, false, true));
                    c.Children.Add(Flake(19, 48, Fd())); c.Children.Add(Drop(29, 41, Dd())); c.Children.Add(Flake(45, 48, Fd()));
                    break;
                case "storm":
                {
                    c.Children.Add(Cloud(0, -10, 1, true));
                    var bolt = new SPath { Data = BoltGeo, Fill = BoltFill };
                    c.Children.Add(bolt);
                    Animator.Register(Group, t =>
                    {
                        var q = (t % 3.2) / 3.2;
                        bolt.Opacity = q < .84 ? 1 : q < .86 ? 1 - .85 * (q - .84) / .02 : q < .88 ? .15 + .85 * (q - .86) / .02 : q < .90 ? 1 - .8 * (q - .88) / .02 : .2 + .8 * Math.Min(1, (q - .90) / .10);
                    });
                    break;
                }
                case "fog":
                {
                    c.Children.Add(Cloud(0, -10, 1, false));
                    var tr = new TranslateTransform();
                    c.Children.Add(new SPath { Data = FogGeo, Stroke = Brushes.White, StrokeThickness = 4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Opacity = .85, RenderTransform = tr });
                    Animator.Register(Group, t => tr.X = 4 * PingPong(t, 7));
                    break;
                }
                case "wind":
                {
                    foreach (var d in new[] { "M8 26h32a7 7 0 1 0-7-7", "M8 38h42a7 7 0 1 1-7 7", "M8 32h20" })
                    {
                        var p = new SPath
                        {
                            Data = G(d), Stroke = Brushes.White, StrokeThickness = 4.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                            StrokeDashCap = PenLineCap.Round, StrokeDashArray = new DoubleCollection { 62 / 4.5, 14 / 4.5 }
                        };
                        c.Children.Add(p);
                        Animator.Register(Group, t => p.StrokeDashOffset = -((t % 1.8) / 1.8) * 76 / 4.5);
                    }
                    break;
                }
                default: c.Children.Add(Cloud(-1, 2, 1.04, false)); break;
            }
            c.Effect = new DropShadowEffect { Color = C("#0b1a33"), Opacity = .32, BlurRadius = 5, ShadowDepth = 2.5, Direction = 270, RenderingBias = RenderingBias.Performance };
            return new Viewbox { Width = size, Height = size, Child = c };
        }

        /// <summary>Maps an NWS icon URL and text to (icon kind, sky).</summary>
        public static (string icon, string sky) Kind(string iconUrl, string text, bool? isDay)
        {
            var m = Regex.Match(iconUrl ?? "", @"/icons/land/(day|night)/([a-z_]+)");
            bool day = m.Success ? m.Groups[1].Value == "day" : isDay != false;
            string c = m.Success ? m.Groups[2].Value : "";
            string t = (text ?? "").ToLowerInvariant();
            bool Has(params string[] w) => w.Any(x => (c.Length > 0 && c.StartsWith(x)) || t.Contains(x));
            if (Has("tsra", "thunder")) return ("storm", "storm");
            bool wintry = Has("snow", "sleet", "blizzard", "fzra", "freezing", "ice", "flurr");
            if (wintry && (Has("rain_", "ra_", "sleet", "fzra", "freezing", "mix", "wintry") || (t.Contains("rain") && t.Contains("snow")))) return ("mix", "snow");
            if (wintry) return ("snow", "snow");
            if (Has("rain", "shower", "drizzle", "hi_shwrs")) return ("rain", "rain");
            if (Has("fog", "haze", "smoke", "dust")) return ("fog", "fog");
            if (Has("ovc", "overcast", "cloudy") && !Has("partly", "mostly sunny", "mostly clear")) return ("cloud", day ? "cloud" : "night");
            if (Has("bkn", "sct", "few", "partly", "mostly")) return (day ? "part" : "partn", day ? "day" : "night");
            if (Has("wind", "breezy", "blustery")) return ("wind", day ? "day" : "night");
            if (Has("hot")) return ("sun", "hot");
            return (day ? "sun" : "moon", day ? "day" : "night");
        }

        public static Geometry Tree => TreeGeo;
        public static Geometry Parse(string d) => G(d);
    }
}
