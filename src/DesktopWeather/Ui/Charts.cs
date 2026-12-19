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

    /// <summary>24-hour temperature line with rain-chance bars.</summary>
    public sealed class HourlyChart : FrameworkElement
    {
        List<Period> data = new();
        public List<Period> Data { get => data; set { data = value ?? new(); InvalidateVisual(); } }

        static readonly Brush BarFill = Bar();
        static readonly Brush AreaFill = Area();
        static readonly Pen Glow = new(Paint.B("#ffd43b", .3), 6) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        static readonly Pen Line = new(Paint.B("#ffe066"), 2.5) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        static readonly Brush Label = Paint.B("#ffffff", .8);

        static Brush Bar() { var b = new LinearGradientBrush(Paint.C("#a5d8ff"), Color.FromArgb(0x99, 0x33, 0x9a, 0xf0), 90); b.Freeze(); return b; }
        static Brush Area() { var b = new LinearGradientBrush(Color.FromArgb(0x73, 0xff, 0xd4, 0x3b), Color.FromArgb(0, 0xff, 0xd4, 0x3b), 90); b.Freeze(); return b; }

        public HourlyChart() { Height = 110; }

        protected override void OnRender(DrawingContext dc)
        {
            int n = data.Count;
            if (n == 0) return;
            double W = ActualWidth, H = 110, pad = 14, top = 16, bot = 18;
            var temps = data.Select(h => h.Temp ?? 0).ToList();
            double lo = temps.Min(), hi = temps.Max(), sp = Math.Max(1, hi - lo);
            double X(int i) => pad + i * (W - 2 * pad) / Math.Max(1, n - 1);
            double Y(double t) => top + (1 - (t - lo) / sp) * (H - top - bot - 14);
            double bw = Math.Max(2, (W - 2 * pad) / n - 2);
            for (int i = 0; i < n; i++)
            {
                var p = data[i].Pop ?? 0;
                if (p <= 0) continue;
                var bh = p / 100 * (H - top - bot);
                dc.DrawRoundedRectangle(BarFill, null, new Rect(X(i) - bw / 2, H - bot - bh, bw, bh), 2, 2);
            }
            var area = new StreamGeometry();
            using (var g = area.Open())
            {
                g.BeginFigure(new Point(X(0), H - bot), true, true);
                for (int i = 0; i < n; i++) g.LineTo(new Point(X(i), Y(temps[i])), false, true);
                g.LineTo(new Point(X(n - 1), H - bot), false, false);
            }
            dc.DrawGeometry(AreaFill, null, area);
            var line = new StreamGeometry();
            using (var g = line.Open())
            {
                g.BeginFigure(new Point(X(0), Y(temps[0])), false, false);
                for (int i = 1; i < n; i++) g.LineTo(new Point(X(i), Y(temps[i])), true, true);
            }
            dc.DrawGeometry(null, Glow, line);
            dc.DrawGeometry(null, Line, line);
            int every = n > 12 ? 4 : 2;
            for (int i = 0; i < n; i += every)
            {
                double x = X(i), y = Y(temps[i]);
                dc.DrawEllipse(Brushes.White, null, new Point(x, y), 2.5, 2.5);
                var tt = Paint.Text(this, $"{Math.Round(temps[i])}°", 10, Brushes.White, true);
                dc.DrawText(tt, new Point(x - tt.Width / 2, y - 6 - tt.Height + 2));
                var lab = Paint.Text(this, i == 0 ? "Now" : data[i].Start.ToString("h tt", CultureInfo.CurrentCulture), 10, Label);
                dc.DrawText(lab, new Point(x - lab.Width / 2, H - 4 - lab.Height + 2));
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
