using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace DesktopWeather.Ui
{
    /// <summary>Snow, rain, thunderstorm and fireworks particles drawn behind the widget content.</summary>
    public sealed class FxLayer : FrameworkElement
    {
        sealed class P { public double X, Y, V, R, Ph, Vx, Vy, Life = 1; public Brush C; }

        readonly List<P> parts = new();
        readonly Random rnd = new();
        string mode = "";
        double flash, lastBurst;

        static readonly Brush SnowBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xd9, 255, 255, 255)));
        static readonly Pen RainPen = FrozenPen(new Pen(new SolidColorBrush(Color.FromArgb(0x73, 210, 230, 255)), 1.2));
        static readonly Brush[] Burst = { Hex("#ffd43b"), Hex("#ff6b6b"), Hex("#74c0fc"), Hex("#69db7c"), Hex("#f783ac"), Hex("#ffffff") };

        static Brush Hex(string h) => Frozen(new SolidColorBrush((Color)ColorConverter.ConvertFromString(h)));
        static Brush Frozen(Brush b) { b.Freeze(); return b; }
        static Pen FrozenPen(Pen p) { p.Freeze(); return p; }

        public FxLayer()
        {
            IsHitTestVisible = false;
            Animator.Tick += Step;
            Animator.StateChanged += () => { if (!Animator.IsRunning) { flash = 0; InvalidateVisual(); } };
            SizeChanged += (_, __) => Seed();
        }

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

        void Seed()
        {
            parts.Clear();
            double W = ActualWidth, H = ActualHeight;
            int n = mode == "snow" ? 90 : mode is "rain" or "storm" ? 110 : 0;
            for (int i = 0; i < n; i++)
                parts.Add(new P
                {
                    X = rnd.NextDouble() * W, Y = rnd.NextDouble() * H,
                    V = mode == "snow" ? .8 + rnd.NextDouble() * 1.8 : 14 + rnd.NextDouble() * 10,
                    R = mode == "snow" ? 1 + rnd.NextDouble() * 2.4 : 10 + rnd.NextDouble() * 10,
                    Ph = rnd.NextDouble() * 6.28
                });
            InvalidateVisual();
        }

        void DoBurst()
        {
            double W = ActualWidth, H = ActualHeight;
            double x = W * (.15 + rnd.NextDouble() * .7), y = H * (.08 + rnd.NextDouble() * .3);
            var c = Burst[rnd.Next(Burst.Length)];
            for (int i = 0; i < 46; i++)
            {
                double a = i / 46.0 * 6.283, sp = 2.8 + rnd.NextDouble() * 3.2;
                parts.Add(new P { X = x, Y = y, Vx = Math.Cos(a) * sp, Vy = Math.Sin(a) * sp, C = c });
            }
        }

        // Speeds are per 30 fps frame (the original ran at 60 fps, so steps are doubled).
        void Step(double t)
        {
            if (mode.Length == 0) return;
            double W = ActualWidth, H = ActualHeight;
            if (mode == "snow")
                foreach (var p in parts) { p.Y += p.V; p.Ph += .04; p.X += Math.Sin(p.Ph) * 1; if (p.Y > H) { p.Y = -4; p.X = rnd.NextDouble() * W; } }
            else if (mode is "rain" or "storm")
            {
                foreach (var p in parts) { p.Y += p.V; p.X -= p.V * .18; if (p.Y > H) { p.Y = -p.R; p.X = rnd.NextDouble() * (W + 60); } }
                if (mode == "storm") { if (rnd.NextDouble() < .008) flash = 1; if (flash > 0) flash -= .12; }
            }
            else if (mode == "fireworks")
            {
                if (t - lastBurst > 1.3) { DoBurst(); lastBurst = t; }
                parts.RemoveAll(p => p.Life <= 0);
                foreach (var p in parts) { p.X += p.Vx; p.Y += p.Vy; p.Vy += .1; p.Vx *= .97; p.Life -= .022; }
            }
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (mode.Length == 0) return;
            double W = ActualWidth, H = ActualHeight;
            if (mode == "snow")
                foreach (var p in parts) dc.DrawEllipse(SnowBrush, null, new Point(p.X, p.Y), p.R, p.R);
            else if (mode is "rain" or "storm")
            {
                var g = new StreamGeometry();
                using (var c = g.Open())
                    foreach (var p in parts) { c.BeginFigure(new Point(p.X, p.Y), false, false); c.LineTo(new Point(p.X + p.R * .18, p.Y - p.R), true, false); }
                g.Freeze();
                dc.DrawGeometry(null, RainPen, g);
                if (flash > 0) dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(flash * .35 * 255), 255, 255, 255)), null, new Rect(0, 0, W, H));
            }
            else if (mode == "fireworks")
                foreach (var p in parts)
                {
                    dc.PushOpacity(Math.Max(0, p.Life));
                    dc.DrawEllipse(p.C, null, new Point(p.X, p.Y), 1.8, 1.8);
                    dc.Pop();
                }
        }
    }
}
