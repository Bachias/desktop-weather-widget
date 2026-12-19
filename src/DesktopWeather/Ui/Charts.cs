using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using DesktopWeather.Core;

namespace DesktopWeather.Ui
{
    static class Paint
    {
        public static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        public static SolidColorBrush B(string hex, double op = 1) { var b = new SolidColorBrush(C(hex)) { Opacity = op }; b.Freeze(); return b; }
        public static Typeface Face { get; private set; } = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        public static Typeface Bold { get; private set; } = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        public static void SetFont(FontFamily f)
        {
            Face = new(f, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            Bold = new(f, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        }
        public static FormattedText Text(Visual v, string s, double size, Brush b, bool bold = false) =>
            new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, bold ? Bold : Face, size, b, VisualTreeHelper.GetDpi(v).PixelsPerDip);
    }

    /// <summary>
    /// 24-hour temperature chart: a real degree scale with gridlines, a line colored by
    /// actual temperature, a "feels like" line, high/low markers, night shading, a
    /// separate rain-chance band, and a hover readout for any hour.
    /// </summary>
    public sealed class HourlyChart : FrameworkElement
    {
        List<Period> data = new();
        public List<Period> Data { get => data; set { data = value ?? new(); hover = -1; InvalidateVisual(); } }

        const double ChartH = 172;
        const double AxisW = 28, PadR = 8, Top = 22, TempBot = 112, RainTop = 120, RainBot = 144;
        int hover = -1;

        static readonly Pen Grid = Frz(new Pen(Paint.B("#ffffff", .10), 1));
        static readonly Pen Freeze = Frz(new Pen(Paint.B("#74c0fc", .75), 1.2) { DashStyle = new DashStyle(new double[] { 4, 3 }, 0) });
        static readonly Pen Feels = Frz(new Pen(Paint.B("#ffffff", .6), 1.5) { DashStyle = new DashStyle(new double[] { 2.5, 2 }, 0), LineJoin = PenLineJoin.Round });
        static readonly Pen Cursor = Frz(new Pen(Paint.B("#ffffff", .45), 1));
        static readonly Pen RainBase = Frz(new Pen(Paint.B("#ffffff", .12), 1));
        static readonly Brush Night = Paint.B("#0b1a3a", .28);
        static readonly Brush Axis = Paint.B("#ffffff", .55);
        static readonly Brush Label = Paint.B("#ffffff", .8);
        static readonly Brush RainText = Paint.B("#a5d8ff");
        static readonly Brush Readout = Paint.B("#0b1424", .88);
        static readonly Pen ReadoutEdge = Frz(new Pen(Paint.B("#ffffff", .2), 1));
        static readonly Brush BarFill = Bar();

        static Pen Frz(Pen p) { p.Freeze(); return p; }
        static Brush Bar() { var b = new LinearGradientBrush(Paint.C("#a5d8ff"), Color.FromArgb(0x99, 0x33, 0x9a, 0xf0), 90); b.Freeze(); return b; }

        // Fixed color scale in °F, so the same temperature is always the same color.
        static readonly (double t, Color c)[] Scale =
        {
            (-10, Paint.C("#d0bfff")), (10, Paint.C("#9775fa")), (25, Paint.C("#5c7cfa")), (32, Paint.C("#4dabf7")),
            (45, Paint.C("#3bc9db")), (55, Paint.C("#63e6be")), (65, Paint.C("#a9e34b")), (72, Paint.C("#ffd43b")),
            (82, Paint.C("#ffa94d")), (92, Paint.C("#ff6b6b")), (105, Paint.C("#e03131")),
        };

        public static Color TempColor(double t)
        {
            if (t <= Scale[0].t) return Scale[0].c;
            for (int i = 1; i < Scale.Length; i++)
            {
                if (t > Scale[i].t) continue;
                var (t0, c0) = Scale[i - 1]; var (t1, c1) = Scale[i];
                double f = (t - t0) / (t1 - t0);
                byte L(byte a, byte b) => (byte)Math.Round(a + (b - a) * f);
                return Color.FromRgb(L(c0.R, c1.R), L(c0.G, c1.G), L(c0.B, c1.B));
            }
            return Scale[^1].c;
        }

        static double? WindMph(string w)
        {
            if (string.IsNullOrWhiteSpace(w)) return null;
            double? last = null;
            foreach (var part in w.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                if (double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) last = v;
            return last;
        }

        /// <summary>NWS wind chill / heat index formulas; otherwise the air temperature.</summary>
        public static double FeelsLike(double t, double? rh, double? mph)
        {
            if (t <= 50 && mph is double v && v > 3)
            {
                double p = Math.Pow(v, 0.16);
                return 35.74 + 0.6215 * t - 35.75 * p + 0.4275 * t * p;
            }
            if (t >= 80 && rh is double r)
            {
                double hi = -42.379 + 2.04901523 * t + 10.14333127 * r - .22475541 * t * r - .00683783 * t * t
                            - .05481717 * r * r + .00122874 * t * t * r + .00085282 * t * r * r - .00000199 * t * t * r * r;
                if (r < 13 && t <= 112) hi -= (13 - r) / 4 * Math.Sqrt((17 - Math.Abs(t - 95)) / 17);
                else if (r > 85 && t <= 87) hi += (r - 85) / 10 * (87 - t) / 5;
                return Math.Max(t, hi);
            }
            return t;
        }

        public HourlyChart()
        {
            Height = ChartH;
            WireHover();
        }

        void WireHover()
        {
            MouseMove += (_, e) =>
            {
                int n = data.Count;
                if (n == 0) return;
                double x = e.GetPosition(this).X;
                int i = (int)Math.Round((x - AxisW) / Math.Max(1, ActualWidth - AxisW - PadR) * Math.Max(1, n - 1));
                i = Math.Clamp(i, 0, n - 1);
                if (i != hover) { hover = i; InvalidateVisual(); }
            };
            MouseLeave += (_, __) => { if (hover != -1) { hover = -1; InvalidateVisual(); } };
        }

        // Monotone cubic (Fritsch-Carlson): smooth, but never invents highs or lows between hours.
        static void Smooth(StreamGeometryContext g, IList<Point> p, bool startFigure, bool filled)
        {
            int n = p.Count;
            if (startFigure) g.BeginFigure(p[0], filled, false);
            if (n < 3) { for (int i = 1; i < n; i++) g.LineTo(p[i], true, true); return; }
            var d = new double[n - 1]; var m = new double[n];
            for (int i = 0; i < n - 1; i++) d[i] = (p[i + 1].Y - p[i].Y) / Math.Max(1e-6, p[i + 1].X - p[i].X);
            m[0] = d[0]; m[n - 1] = d[n - 2];
            for (int i = 1; i < n - 1; i++) m[i] = d[i - 1] * d[i] <= 0 ? 0 : (d[i - 1] + d[i]) / 2;
            for (int i = 0; i < n - 1; i++)
            {
                if (d[i] == 0) { m[i] = 0; m[i + 1] = 0; continue; }
                double a = m[i] / d[i], b = m[i + 1] / d[i], s = a * a + b * b;
                if (s > 9) { double k = 3 / Math.Sqrt(s); m[i] = k * a * d[i]; m[i + 1] = k * b * d[i]; }
            }
            for (int i = 0; i < n - 1; i++)
            {
                double h = (p[i + 1].X - p[i].X) / 3;
                g.BezierTo(new Point(p[i].X + h, p[i].Y + m[i] * h), new Point(p[i + 1].X - h, p[i + 1].Y - m[i + 1] * h), p[i + 1], true, true);
            }
        }

        static string Hour(DateTimeOffset t) => t.ToString("h tt", CultureInfo.CurrentCulture);

        protected override void OnRender(DrawingContext dc)
        {
            int n = data.Count;
            double W = ActualWidth;
            // Transparent fill so the whole chart area receives hover
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, W, ChartH));
            if (n == 0 || W < 60) return;

            var temps = data.Select(h => h.Temp ?? 0).ToList();
            var feels = data.Select((h, i) => FeelsLike(temps[i], h.Humidity, WindMph(h.Wind))).ToList();
            bool showFeels = feels.Zip(temps).Any(z => Math.Abs(z.First - z.Second) >= 3);

            // Honest scale: round gridlines, and at least 15° tall so a 3° drift doesn't look like a cliff
            double lo = Math.Min(temps.Min(), showFeels ? feels.Min() : double.MaxValue);
            double hi = Math.Max(temps.Max(), showFeels ? feels.Max() : double.MinValue);
            double step = hi - lo > 30 ? 10 : 5;
            double min = Math.Floor(lo / step) * step, max = Math.Ceiling(hi / step) * step;
            while (max - min < 15) { if (hi - min < max - lo) max += step; else min -= step; }
            if (max == hi) max += step / 2;
            if (min == lo) min -= step / 2;

            double plotW = W - AxisW - PadR;
            double X(int i) => AxisW + i * plotW / Math.Max(1, n - 1);
            double Y(double t) => Top + (1 - (t - min) / (max - min)) * (TempBot - Top);
            double colW = plotW / Math.Max(1, n - 1);

            // Night shading
            for (int i = 0; i < n; i++)
            {
                if (data[i].IsDay) continue;
                int j = i; while (j + 1 < n && !data[j + 1].IsDay) j++;
                double x0 = Math.Max(AxisW, X(i) - colW / 2), x1 = Math.Min(W - PadR, X(j) + colW / 2);
                dc.DrawRoundedRectangle(Night, null, new Rect(x0, Top - 6, x1 - x0, RainBot - Top + 6), 4, 4);
                i = j;
            }

            // Gridlines and degree labels
            for (double t = Math.Ceiling(min / step) * step; t <= max; t += step)
            {
                double y = Math.Round(Y(t)) + .5;
                dc.DrawLine(Grid, new Point(AxisW, y), new Point(W - PadR, y));
                var lab = Paint.Text(this, $"{t:0}°", 9.5, Axis);
                dc.DrawText(lab, new Point(AxisW - 4 - lab.Width, y - lab.Height / 2));
            }
            if (32 > min && 32 < max)
            {
                double y = Math.Round(Y(32)) + .5;
                dc.DrawLine(Freeze, new Point(AxisW, y), new Point(W - PadR, y));
                var fz = Paint.Text(this, "freezing", 8.5, Paint.B("#a5d8ff", .9));
                dc.DrawText(fz, new Point(W - PadR - fz.Width - 2, y - fz.Height));
            }

            // Brushes keyed to real temperatures, so the line is blue when it's cold and red when it's hot
            var lineBrush = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, Y(max)), EndPoint = new Point(0, Y(min)) };
            var areaBrush = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, Y(max)), EndPoint = new Point(0, Y(min)) };
            for (int k = 0; k <= 12; k++)
            {
                double t = max - (max - min) * k / 12.0, f = k / 12.0;
                var c = TempColor(t);
                lineBrush.GradientStops.Add(new GradientStop(c, f));
                areaBrush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(0x66 * (1 - f * .85)), c.R, c.G, c.B), f));
            }
            lineBrush.Freeze(); areaBrush.Freeze();

            var pts = temps.Select((t, i) => new Point(X(i), Y(t))).ToList();
            var area = new StreamGeometry();
            using (var g = area.Open())
            {
                g.BeginFigure(new Point(X(0), TempBot), true, true);
                g.LineTo(pts[0], false, true);
                Smooth(g, pts, false, true);
                g.LineTo(new Point(X(n - 1), TempBot), false, false);
            }
            area.Freeze();
            dc.DrawGeometry(areaBrush, null, area);

            if (showFeels)
            {
                var fl = new StreamGeometry();
                using (var g = fl.Open()) Smooth(g, feels.Select((t, i) => new Point(X(i), Y(t))).ToList(), true, false);
                fl.Freeze();
                dc.DrawGeometry(null, Feels, fl);
            }

            var line = new StreamGeometry();
            using (var g = line.Open()) Smooth(g, pts, true, false);
            line.Freeze();
            var glow = new Pen(lineBrush, 7) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.PushOpacity(.28); dc.DrawGeometry(null, glow, line); dc.Pop();
            dc.DrawGeometry(null, new Pen(lineBrush, 2.8) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, line);

            // Rain chance band, below the temperature so they never overlap
            dc.DrawLine(RainBase, new Point(AxisW, RainBot + .5), new Point(W - PadR, RainBot + .5));
            var rainLab = Paint.Text(this, "rain", 8.5, Paint.B("#a5d8ff", .75));
            dc.DrawText(rainLab, new Point(AxisW - 4 - rainLab.Width, RainBot - rainLab.Height));
            double bw = Math.Max(2, colW - 2);
            int maxPopI = -1;
            for (int i = 0; i < n; i++)
            {
                var p = data[i].Pop ?? 0;
                if (p <= 0) continue;
                if (maxPopI < 0 || p > (data[maxPopI].Pop ?? 0)) maxPopI = i;
                double bh = Math.Max(1.5, p / 100 * (RainBot - RainTop));
                double x0 = Math.Max(AxisW, X(i) - bw / 2), x1 = Math.Min(W - PadR, X(i) + bw / 2);
                dc.DrawRoundedRectangle(BarFill, null, new Rect(x0, RainBot - bh, x1 - x0, bh), 1.5, 1.5);
            }
            if (maxPopI < 0)
            {
                var none = Paint.Text(this, "no rain expected", 9, Paint.B("#a5d8ff", .6));
                dc.DrawText(none, new Point(AxisW + (plotW - none.Width) / 2, RainBot - none.Height - 1));
            }
            if (maxPopI >= 0 && hover < 0)
            {
                var pt = Paint.Text(this, $"{Math.Round(data[maxPopI].Pop ?? 0)}%", 9, RainText, true);
                double bh = (data[maxPopI].Pop ?? 0) / 100 * (RainBot - RainTop);
                double x = Math.Clamp(X(maxPopI) - pt.Width / 2, AxisW, W - PadR - pt.Width);
                dc.DrawText(pt, new Point(x, Math.Max(TempBot - 2, RainBot - bh - pt.Height)));
            }

            // Hour labels every 3 hours
            for (int i = 0; i < n; i += 3)
            {
                var lab = Paint.Text(this, i == 0 ? "Now" : Hour(data[i].Start), 9.5, Label);
                double x = Math.Clamp(X(i) - lab.Width / 2, 0, W - lab.Width);
                dc.DrawText(lab, new Point(x, RainBot + 4));
            }

            // High, low and now markers
            int hiI = temps.IndexOf(temps.Max()), loI = temps.IndexOf(temps.Min());
            void Mark(int i, string text, bool above)
            {
                var c = TempColor(temps[i]);
                var p = new Point(X(i), Y(temps[i]));
                dc.DrawEllipse(new SolidColorBrush(c), new Pen(Brushes.White, 1.5), p, 3.5, 3.5);
                var tt = Paint.Text(this, text, 10.5, Brushes.White, true);
                double x = Math.Clamp(p.X - tt.Width / 2, AxisW, W - PadR - tt.Width);
                double y = above ? p.Y - 6 - tt.Height : p.Y + 5;
                if (y < 0) y = p.Y + 5;
                if (y + tt.Height > TempBot + 4) y = p.Y - 6 - tt.Height;
                dc.DrawText(tt, new Point(x, y));
            }
            if (hover < 0)
            {
                bool flat = Math.Round(temps.Max()) == Math.Round(temps.Min());
                if (!flat) { Mark(hiI, $"H {Math.Round(temps[hiI])}°", true); Mark(loI, $"L {Math.Round(temps[loI])}°", false); }
                if (flat || (hiI != 0 && loI != 0)) Mark(0, $"{Math.Round(temps[0])}°", temps[0] >= (temps.Max() + temps.Min()) / 2 ? false : true);
            }

            // Legend
            if (showFeels)
            {
                var lg = Paint.Text(this, "feels like", 8.5, Paint.B("#ffffff", .7));
                double lx = W - PadR - lg.Width;
                dc.DrawText(lg, new Point(lx, 2));
                dc.DrawLine(Feels, new Point(lx - 16, 2 + lg.Height / 2), new Point(lx - 3, 2 + lg.Height / 2));
            }

            // Hover readout
            if (hover >= 0 && hover < n)
            {
                var h = data[hover];
                double x = X(hover);
                dc.DrawLine(Cursor, new Point(x, Top - 6), new Point(x, RainBot));
                var c = TempColor(temps[hover]);
                dc.DrawEllipse(new SolidColorBrush(c), new Pen(Brushes.White, 1.5), new Point(x, Y(temps[hover])), 4.5, 4.5);
                if (showFeels) dc.DrawEllipse(Brushes.White, null, new Point(x, Y(feels[hover])), 2.5, 2.5);
                var parts = new List<string> { hover == 0 ? "Now" : Hour(h.Start), $"{Math.Round(temps[hover])}°" };
                if (Math.Abs(feels[hover] - temps[hover]) >= 1) parts.Add($"feels {Math.Round(feels[hover])}°");
                parts.Add($"{Math.Round(h.Pop ?? 0)}% rain");
                if (WindMph(h.Wind) is double mph) parts.Add($"{mph:0} mph");
                var tt = Paint.Text(this, string.Join("  ·  ", parts), 10, Brushes.White, true);
                double bx = Math.Clamp(x - tt.Width / 2 - 6, 0, W - tt.Width - 12);
                var box = new Rect(bx, 0, tt.Width + 12, tt.Height + 4);
                dc.DrawRoundedRectangle(Readout, ReadoutEdge, box, 6, 6);
                dc.DrawText(tt, new Point(bx + 6, 2));
            }
        }
    }

    /// <summary>Low-to-high temperature bar for a forecast day.</summary>
    public sealed class RangeBar : FrameworkElement
    {
        public double Lo, Hi, Min, Max;
        static readonly Brush Track = Paint.B("#000000", .18);
        static readonly Brush Fill = Fl();
        static Brush Fl()
        {
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            b.GradientStops.Add(new GradientStop(Paint.C("#74c0fc"), 0));
            b.GradientStops.Add(new GradientStop(Paint.C("#ffd43b"), .5));
            b.GradientStops.Add(new GradientStop(Paint.C("#ff8787"), 1));
            b.Freeze();
            return b;
        }
        public RangeBar() { Height = 7; VerticalAlignment = VerticalAlignment.Center; }
        protected override void OnRender(DrawingContext dc)
        {
            double W = ActualWidth, span = Math.Max(1, Max - Min);
            dc.DrawRoundedRectangle(Track, null, new Rect(0, 0, W, 7), 3.5, 3.5);
            double left = (Lo - Min) / span * W, width = Math.Max(W * .04, (Hi - Lo) / span * W);
            // Gradient spans the full week range so each bar shows where it sits from cold to warm
            dc.PushClip(new RectangleGeometry(new Rect(left, 0, width, 7), 3.5, 3.5));
            dc.DrawRectangle(Fill, null, new Rect(0, 0, W, 7));
            dc.Pop();
        }
    }

    /// <summary>One row of model dots on a shared temperature scale.</summary>
    public sealed class ModelScale : FrameworkElement
    {
        public List<(double v, Color c, string label)> Dots = new();
        public double Lo, Hi;
        static readonly Brush Track = Paint.B("#000000", .2);
        static readonly Pen Ring = new(Paint.B("#000000", .3), 1.5);
        public ModelScale() { Height = 16; }
        protected override void OnRender(DrawingContext dc)
        {
            double W = ActualWidth, span = Math.Max(1, Hi - Lo);
            dc.DrawRoundedRectangle(Track, null, new Rect(0, 7, W, 2), 1, 1);
            foreach (var (v, c, _) in Dots)
                dc.DrawEllipse(new SolidColorBrush(c), Ring, new Point((v - Lo) / span * W, 8), 6, 6);
        }
    }
}
