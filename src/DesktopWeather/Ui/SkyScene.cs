using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopWeather.Ui
{
    /// <summary>Real sun position and moon phase for a place and time.</summary>
    public static class Astro
    {
        static readonly DateTime J2000 = new(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        static readonly DateTime KnownNewMoon = new(2000, 1, 6, 18, 14, 0, DateTimeKind.Utc);
        const double Synodic = 29.530588853;
        static double Rad(double d) => d * Math.PI / 180;
        static double Deg(double r) => r * 180 / Math.PI;

        /// <summary>Sun altitude (degrees above horizon) and hour angle (degrees, negative = morning).</summary>
        public static (double alt, double hourAngle) Sun(DateTime utc, double lat, double lon)
        {
            double d = (utc - J2000).TotalDays;
            double g = Rad((357.529 + 0.98560028 * d) % 360);
            double q = (280.459 + 0.98564736 * d) % 360;
            double L = Rad(q + 1.915 * Math.Sin(g) + 0.020 * Math.Sin(2 * g));
            double e = Rad(23.439 - 0.00000036 * d);
            double ra = Deg(Math.Atan2(Math.Cos(e) * Math.Sin(L), Math.Cos(L)));
            double dec = Math.Asin(Math.Sin(e) * Math.Sin(L));
            double gmst = (18.697374558 + 24.06570982441908 * d) % 24;
            double h = ((gmst * 15 + lon - ra) % 360 + 540) % 360 - 180;
            double alt = Math.Asin(Math.Sin(Rad(lat)) * Math.Sin(dec) + Math.Cos(Rad(lat)) * Math.Cos(dec) * Math.Cos(Rad(h)));
            return (Deg(alt), h);
        }

        /// <summary>Moon phase 0..1 (0 new, 0.5 full) and illuminated fraction 0..1.</summary>
        public static (double phase, double illum) Moon(DateTime utc)
        {
            double age = ((utc - KnownNewMoon).TotalDays % Synodic + Synodic) % Synodic;
            double p = age / Synodic;
            return (p, (1 - Math.Cos(2 * Math.PI * p)) / 2);
        }

        public static string PhaseName(double p) =>
            p < .0339 ? "New moon" : p < .216 ? "Waxing crescent" : p < .284 ? "First quarter" : p < .466 ? "Waxing gibbous" :
            p < .534 ? "Full moon" : p < .716 ? "Waning gibbous" : p < .784 ? "Last quarter" : p < .966 ? "Waning crescent" : "New moon";
    }

    /// <summary>
    /// The sky behind the widget: a sun that moves with the real time of day and lights the card,
    /// golden-hour glow at sunrise and sunset, and at night twinkling stars and the moon in its real phase.
    /// Clouds dim all of it.
    /// </summary>
    public sealed class SkyScene : FrameworkElement
    {
        sealed class Star { public double X, Y, R, Base, Speed, Phase; public bool Sparkle; }

        readonly List<Star> stars = new();
        readonly DispatcherTimer minute = new() { Interval = TimeSpan.FromMinutes(1) };
        double lat = 39.8, lon = -98.6, cloud;
        string preview = "auto";
        double t;
        double shootStart = -100, shootX, shootY;
        readonly Random rnd = new(7);

        public SkyScene()
        {
            IsHitTestVisible = false;
            var r = new Random(1234);
            for (int i = 0; i < 90; i++)
                stars.Add(new Star
                {
                    X = r.NextDouble(), Y = Math.Pow(r.NextDouble(), 1.4) * .75,
                    R = .5 + Math.Pow(r.NextDouble(), 3) * 1.4, Base = .45 + r.NextDouble() * .55,
                    Speed = .6 + r.NextDouble() * 2.2, Phase = r.NextDouble() * 6.28, Sparkle = r.NextDouble() < .08
                });
            minute.Tick += (_, __) => InvalidateVisual();
            minute.Start();
            Animator.Tick += OnTick;
            Animator.StateChanged += InvalidateVisual;
        }

        public void SetLocation(double latitude, double longitude) { lat = latitude; lon = longitude; InvalidateVisual(); }
        /// <summary>0 = clear, 1 = overcast.</summary>
        public double Cloud { get => cloud; set { cloud = Math.Clamp(value, 0, 1); InvalidateVisual(); } }
        /// <summary>"auto", or "day", "night", "dusk" to preview a look.</summary>
        public string Preview { get => preview; set { preview = value ?? "auto"; InvalidateVisual(); } }

        /// <summary>Night amount 0 (full day) to 1 (full night), from the real sun position unless previewing.</summary>
        public double NightAmount => State().night;

        (double alt, double ha, double night, double golden) State()
        {
            double alt, ha;
            switch (preview)
            {
                case "day": alt = 40; ha = 25; break;
                case "night": alt = -30; ha = 160; break;
                case "dusk": alt = 1; ha = 85; break;
                default: (alt, ha) = Astro.Sun(DateTime.UtcNow, lat, lon); break;
            }
            double night = Math.Clamp((6 - alt) / 18, 0, 1);               // fades from +6° to -12°
            double golden = Math.Clamp(1 - Math.Abs(alt - 1) / 9, 0, 1);    // strongest just around sunrise/sunset
            return (alt, ha, night, golden);
        }

        void OnTick(double now)
        {
            t = now;
            var (_, _, night, _) = State();
            if (night > .3 && cloud < .7 && now - shootStart > 9 && rnd.NextDouble() < .004)
            {
                shootStart = now; shootX = .15 + rnd.NextDouble() * .5; shootY = .05 + rnd.NextDouble() * .2;
            }
            InvalidateVisual();
        }

        static Color A(Color c, double a) => Color.FromArgb((byte)Math.Clamp(a * 255, 0, 255), c.R, c.G, c.B);
        static readonly Color White = Colors.White;
        static readonly Color SunCore = Color.FromRgb(0xff, 0xf4, 0xc2);
        static readonly Color SunGlow = Color.FromRgb(0xff, 0xd8, 0x6b);
        static readonly Color Gold = Color.FromRgb(0xff, 0x9a, 0x3c);
        static readonly Color Rose = Color.FromRgb(0xe8, 0x5d, 0x8c);
        static readonly (double k, double r, Color c, double a)[] Flares =
        {
            (.38, 10, Color.FromRgb(0xff, 0xe0, 0x8a), .22), (.62, 22, Color.FromRgb(0x9b, 0xe8, 0xff), .12),
            (.85, 7, Color.FromRgb(0xd0, 0xbf, 0xff), .25), (1.05, 40, Color.FromRgb(0xff, 0xc0, 0x78), .08), (1.5, 15, Color.FromRgb(0x8c, 0xe9, 0x9a), .14),
        };
        static readonly Color NightBlue = Color.FromRgb(0x05, 0x0a, 0x24);

        static RadialGradientBrush Glow(Color c, double a0, double a1 = 0, double mid = .45)
        {
            var b = new RadialGradientBrush();
            b.GradientStops.Add(new GradientStop(A(c, a0), 0));
            b.GradientStops.Add(new GradientStop(A(c, a0 * .35 + a1), mid));
            b.GradientStops.Add(new GradientStop(A(c, a1), 1));
            return b;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double W = ActualWidth, H = ActualHeight;
            if (W < 10 || H < 10) return;
            var (alt, ha, night, golden) = State();
            double clear = 1 - cloud * .85;
            double animT = Animator.IsRunning ? t : 0;

            // night deepens the sky colour from the top down
            if (night > 0)
            {
                var deep = new LinearGradientBrush(A(NightBlue, .55 * night), A(NightBlue, .15 * night), 90);
                dc.DrawRectangle(deep, null, new Rect(0, 0, W, H));
            }

            // golden hour: warm glow rising from the bottom of the card
            if (golden > 0)
            {
                var warm = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                warm.GradientStops.Add(new GradientStop(A(Rose, 0), .25));
                warm.GradientStops.Add(new GradientStop(A(Rose, .28 * golden * clear), .65));
                warm.GradientStops.Add(new GradientStop(A(Gold, .45 * golden * clear), 1));
                dc.DrawRectangle(warm, null, new Rect(0, 0, W, H));
            }

            // stars
            double starAmt = Math.Clamp((night - .35) / .5, 0, 1) * (1 - cloud * .95);
            if (starAmt > .02)
            {
                foreach (var s in stars)
                {
                    double tw = Animator.IsRunning ? .6 + .4 * Math.Sin(animT * s.Speed + s.Phase) : .85;
                    double a = s.Base * tw * starAmt;
                    var p = new Point(s.X * W, s.Y * H);
                    var br = new SolidColorBrush(A(White, a));
                    dc.DrawEllipse(br, null, p, s.R, s.R);
                    if (s.Sparkle)
                    {
                        var pen = new Pen(new SolidColorBrush(A(White, a * .6)), .7);
                        double L = 3.5 + 2.5 * tw;
                        dc.DrawLine(pen, new Point(p.X - L, p.Y), new Point(p.X + L, p.Y));
                        dc.DrawLine(pen, new Point(p.X, p.Y - L), new Point(p.X, p.Y + L));
                        dc.DrawEllipse(Glow(White, a * .35), null, p, 6, 6);
                    }
                }
                // shooting star
                double st = animT - shootStart;
                if (Animator.IsRunning && st >= 0 && st < .9)
                {
                    double k = st / .9, x0 = shootX * W + k * 120, y0 = shootY * H + k * 55;
                    var tail = new LinearGradientBrush(A(White, 0), A(White, .9 * (1 - k) * starAmt), new Point(0, 0), new Point(1, 0));
                    dc.DrawLine(new Pen(tail, 1.6), new Point(x0 - 46, y0 - 21), new Point(x0, y0));
                }
            }

            // sun: crosses the top of the card from left (morning) to right (evening)
            if (alt > -4)
            {
                double x = W * (.5 + Math.Clamp(ha / 200, -.42, .42));
                double y = 175 - 150 * Math.Sin(Math.Clamp(alt, -4, 70) * Math.PI / 180);
                double vis = Math.Clamp((alt + 4) / 8, 0, 1) * clear;
                var c = new Point(x, y);
                // light washing over the card from the sun
                dc.DrawEllipse(Glow(golden > .3 ? Gold : SunCore, .30 * vis), null, c, W * 1.1, W * 1.1);
                // slow rotating rays
                if (vis > .1)
                {
                    double rot = animT * 4;
                    var rayBrush = new SolidColorBrush(A(SunCore, .10 * vis));
                    for (int i = 0; i < 12; i++)
                    {
                        double a0 = (rot + i * 30) * Math.PI / 180, a1 = a0 + .07;
                        var g = new StreamGeometry();
                        using (var ctx = g.Open())
                        {
                            ctx.BeginFigure(c, true, true);
                            ctx.LineTo(new Point(x + Math.Cos(a0) * 170, y + Math.Sin(a0) * 170), false, false);
                            ctx.LineTo(new Point(x + Math.Cos(a1) * 170, y + Math.Sin(a1) * 170), false, false);
                        }
                        dc.DrawGeometry(rayBrush, null, g);
                    }
                }
                double pulse = Animator.IsRunning ? 1 + .06 * Math.Sin(animT * 1.4) : 1;
                dc.DrawEllipse(Glow(SunGlow, .55 * vis), null, c, 62 * pulse, 62 * pulse);
                var core = new RadialGradientBrush(A(White, vis), A(golden > .3 ? Gold : SunGlow, vis)) { GradientOrigin = new Point(.4, .35) };
                dc.DrawEllipse(core, null, c, 20, 20);

                // lens flare: a soft horizontal streak through the sun and ghost rings along the line to the card centre
                if (vis > .35 && alt > 2)
                {
                    double fl = (vis - .35) / .65 * pulse;
                    var streak = new LinearGradientBrush { StartPoint = new Point(0, .5), EndPoint = new Point(1, .5) };
                    streak.GradientStops.Add(new GradientStop(A(SunCore, 0), 0));
                    streak.GradientStops.Add(new GradientStop(A(White, .35 * fl), .5));
                    streak.GradientStops.Add(new GradientStop(A(SunCore, 0), 1));
                    dc.DrawRectangle(streak, null, new Rect(x - W * .55, y - 1, W * 1.1, 2));
                    var axis = new Vector(W * .5 - x, H * .42 - y);
                    double sway = Animator.IsRunning ? Math.Sin(animT * .5) * .03 : 0;
                    foreach (var (k, r, col, a) in Flares)
                    {
                        var p = c + axis * (k + sway * k);
                        dc.DrawEllipse(Glow(col, a * fl, 0, .7), null, p, r, r);
                    }
                    dc.DrawEllipse(null, new Pen(new SolidColorBrush(A(Color.FromRgb(0xb2, 0xf2, 0xbb), .10 * fl)), 1.5), c + axis * 1.25, 34, 34);
                }
            }

            // moon, in its real phase, at the top right
            if (night > .25)
            {
                var (phase, illum) = preview == "night" || preview == "auto" ? Astro.Moon(DateTime.UtcNow) : (.5, 1.0);
                double vis = Math.Clamp((night - .25) / .5, 0, 1) * (1 - cloud * .7);
                DrawMoon(dc, new Point(W * .56, 58), 24, phase, illum, vis);
            }
        }

        /// <summary>The lit part of the moon's disc for a phase (northern hemisphere view).</summary>
        public static Geometry MoonLit(Point c, double r, double phase, double illum)
        {
            bool waxing = phase < .5;
            double rx = Math.Max(.01, r * Math.Abs(1 - 2 * illum));
            bool gibbous = illum > .5;
            var top = new Point(c.X, c.Y - r);
            var bottom = new Point(c.X, c.Y + r);
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(top, true, true);
                // bright limb: right side while waxing, left side while waning
                ctx.ArcTo(bottom, new Size(r, r), 0, false, waxing ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true, false);
                // terminator back to the top
                bool viaRight = waxing ? !gibbous : gibbous;
                ctx.ArcTo(top, new Size(rx, r), 0, false, viaRight ? SweepDirection.Counterclockwise : SweepDirection.Clockwise, true, false);
            }
            g.Freeze();
            return g;
        }

        static void DrawMoon(DrawingContext dc, Point c, double r, double phase, double illum, double vis)
        {
            if (vis < .02) return;
            // halo grows with the lit fraction
            dc.DrawEllipse(Glow(Color.FromRgb(0xdc, 0xe6, 0xff), (.18 + .32 * illum) * vis), null, c, r * 3.2, r * 3.2);
            // the unlit disc is faintly visible (earthshine)
            dc.DrawEllipse(new SolidColorBrush(A(Color.FromRgb(0x9a, 0xa8, 0xc8), .16 * vis)), null, c, r, r);
            if (illum < .02) return;

            var g = MoonLit(c, r, phase, illum);

            var lit = new RadialGradientBrush(A(Color.FromRgb(0xff, 0xff, 0xf6), vis), A(Color.FromRgb(0xc9, 0xcf, 0xdc), vis))
            { GradientOrigin = new Point(.38, .32), Center = new Point(.45, .4), RadiusX = .75, RadiusY = .75 };
            dc.PushClip(new EllipseGeometry(c, r, r));
            dc.DrawGeometry(lit, null, g);
            // the moon's "face": its dark seas, shown on the lit part only
            dc.PushClip(g);
            var sea = new SolidColorBrush(A(Color.FromRgb(0x8d, 0x96, 0xab), .45 * vis));
            foreach (var (dx, dy, er, ry) in new[] { (-.30, -.28, .26, .20), (.12, -.38, .20, .16), (.30, -.02, .22, .26), (-.12, .12, .30, .22), (-.38, .30, .16, .14), (.18, .40, .14, .10) })
                dc.DrawEllipse(sea, null, new Point(c.X + dx * r, c.Y + dy * r), er * r, ry * r);
            var crater = new Pen(new SolidColorBrush(A(Color.FromRgb(0xa9, 0xb1, 0xc2), .55 * vis)), .8);
            foreach (var (dx, dy, cr) in new[] { (.05, .62, .09), (.55, .38, .06), (-.55, -.05, .07), (.42, -.55, .05) })
                dc.DrawEllipse(null, crater, new Point(c.X + dx * r, c.Y + dy * r), cr * r, cr * r);
            dc.Pop();
            dc.Pop();
        }
    }
}
