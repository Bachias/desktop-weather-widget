using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using SPath = System.Windows.Shapes.Path;

namespace DesktopWeather.Ui
{
    /// <summary>Seasonal sky colours, holiday touches and scene decorations.</summary>
    public static class Looks
    {
        public const string DecoGroup = "deco";

        public static string SeasonOf(DateTime d)
        {
            int m = d.Month;
            return m == 12 || m < 3 ? "winter" : m < 6 ? "spring" : m < 9 ? "summer" : "fall";
        }

        public static string HolidayOf(DateTime d)
        {
            if ((d.Month == 12 && d.Day == 31 && d.Hour >= 17) || (d.Month == 1 && d.Day == 1)) return "newyear";
            if (d.Month == 12 && d.Day <= 26) return "christmas";
            return "";
        }

        static readonly Dictionary<string, (string a, string b)> Skies = new()
        {
            ["day"] = ("#2f80ed", "#56ccf2"),
            ["night"] = ("#0f1b3d", "#2b3a6b"),
            ["cloud"] = ("#5b6b80", "#9aa9bb"),
            ["rain"] = ("#2c3e55", "#5d7590"),
            ["storm"] = ("#1d2033", "#4a4e6e"),
            ["snow"] = ("#4f6f98", "#9fb6d0"),
            ["fog"] = ("#7a8494", "#b8bfc9"),
            ["hot"] = ("#e8590c", "#fab005"),
            ["winter/day"] = ("#2c5cc5", "#9cc8f5"),
            ["winter/night"] = ("#0a1330", "#24386e"),
            ["spring/day"] = ("#178f95", "#d9739f"),
            ["spring/night"] = ("#14284a", "#4a3b6e"),
            ["summer/day"] = ("#0f7fe0", "#3fd5f0"),
            ["summer/night"] = ("#0b1d3f", "#1f4f7a"),
            ["fall/day"] = ("#b4482a", "#f1a543"),
            ["fall/night"] = ("#26142e", "#5b2b3b"),
        };

        public static Brush SkyBrush(string season, string sky)
        {
            if (!Skies.TryGetValue(season + "/" + sky, out var c) && !Skies.TryGetValue(sky, out c)) c = Skies["day"];
            // CSS linear-gradient(165deg, ...): mostly top to bottom, leaning right
            var b = new LinearGradientBrush(Paint.C(c.a), Paint.C(c.b), new Point(.37, 0), new Point(.63, 1));
            b.Freeze();
            return b;
        }

        /// <summary>Snowy hills with pine trees along the bottom (viewBox 360x150, stretched).</summary>
        public static FrameworkElement Hills()
        {
            var c = new Canvas { Width = 360, Height = 150 };
            c.Children.Add(new SPath { Data = Icons.Parse("M0 92C60 62 120 70 180 88s120 8 180-18v80H0z"), Fill = Brushes.White, Opacity = .35 });
            c.Children.Add(new SPath { Data = Icons.Parse("M0 112c70-30 140-26 200-6s110 10 160-12v56H0z"), Fill = Paint.B("#f8fbff"), Opacity = .7 });
            foreach (var (x, y) in new[] { (40, 96), (62, 100), (300, 92), (322, 98), (280, 100) })
            {
                var g = new Canvas();
                Canvas.SetLeft(g, x); Canvas.SetTop(g, y);
                g.Children.Add(new SPath { Data = Icons.Tree, Fill = Paint.B("#2b5e4f"), Opacity = .75 });
                g.Children.Add(new SPath { Data = Icons.Parse("M0-30L-6-16h12zM-4-4h8l-2-4h-4z"), Fill = Brushes.White, Opacity = .9 });
                var trunk = new Rectangle { Width = 4, Height = 5, Fill = Paint.B("#5c4033"), Opacity = .7 };
                Canvas.SetLeft(trunk, -2); Canvas.SetTop(trunk, 12);
                g.Children.Add(trunk);
                c.Children.Add(g);
            }
            return new Viewbox { Child = c, Stretch = Stretch.Fill, Height = 150, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
        }

        /// <summary>A string of twinkling Christmas lights across the top (viewBox 360x26, stretched).</summary>
        public static FrameworkElement Lights()
        {
            var cols = new[] { "#ff6b6b", "#ffd43b", "#69db7c", "#74c0fc", "#f783ac" };
            var c = new Canvas { Width = 360, Height = 26 };
            var wire = "M0 10";
            for (int i = 0; i <= 18; i++)
            {
                double x = 10 + i * 20;
                wire += FormattableString.Invariant($" Q{x - 10} 18 {x} {8 + 6 * Math.Sin(i * 1.15 + .5):0.##}");
            }
            c.Children.Add(new SPath { Data = Icons.Parse(wire), Stroke = Paint.B("#1e3a2a"), StrokeThickness = 1.2, Opacity = .8 });
            for (int i = 0; i < 18; i++)
            {
                double x = 10 + i * 20, y = 8 + 6 * Math.Sin(i * 1.15 + .5) + 4;
                var col = Paint.B(cols[i % 5]);
                var bulb = new Canvas();
                var cap = new Rectangle { Width = 3, Height = 3, Fill = Paint.B("#2b2b2b") };
                Canvas.SetLeft(cap, x - 1.5); Canvas.SetTop(cap, y - 4);
                var e = new Ellipse { Width = 6.4, Height = 9, Fill = col };
                Canvas.SetLeft(e, x - 3.2); Canvas.SetTop(e, y + 2 - 4.5);
                var halo = new Ellipse { Width = 14, Height = 16, Fill = col, Opacity = .25 };
                Canvas.SetLeft(halo, x - 7); Canvas.SetTop(halo, y + 2 - 8);
                bulb.Children.Add(cap); bulb.Children.Add(e); bulb.Children.Add(halo);
                c.Children.Add(bulb);
                double delay = -i * .37;
                Animator.Register(DecoGroup, t =>
                {
                    var f = ((t + delay) % 3.2 + 3.2) % 3.2 / 1.6; // alternate 1.6s each way
                    var p = f < 1 ? f : 2 - f;
                    bulb.Opacity = .35 + .65 * (0.5 - 0.5 * Math.Cos(p * Math.PI));
                });
            }
            return new Viewbox { Child = c, Stretch = Stretch.Fill, Height = 26, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
        }
    }
}
