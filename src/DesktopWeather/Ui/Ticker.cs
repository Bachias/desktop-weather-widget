using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DesktopWeather.Core;

namespace DesktopWeather.Ui
{
    /// <summary>
    /// A news-style scrolling banner of weather statements. It scrolls while animations run;
    /// when they pause it stops in place, and a click (which restarts animations) sets it moving again.
    /// Hover to read every statement in full.
    /// </summary>
    public sealed class Ticker : FrameworkElement
    {
        const double Speed = 42; // pixels per second
        List<WeatherStatement> items = new();
        double offset, lastT = -1, contentWidth;
        readonly List<(FormattedText text, Brush dot, double x)> runs = new();

        static readonly Brush Back = Frozen(new SolidColorBrush(Color.FromArgb(0x59, 0, 0, 0)));
        static readonly Pen Edge = FrozenPen(new Pen(new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), 1));
        static readonly Brush LabelBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xff, 0xf3, 0xbf)));
        static Brush Frozen(Brush b) { b.Freeze(); return b; }
        static Pen FrozenPen(Pen p) { p.Freeze(); return p; }

        static Brush DotFor(StatementKind k) => Paint.B(k switch
        {
            StatementKind.Warning => "#ff6b6b",
            StatementKind.Advisory => "#ffa94d",
            StatementKind.Statement => "#ffd43b",
            StatementKind.Outlook => "#74c0fc",
            _ => "#b197fc"
        });

        public Ticker()
        {
            Height = 26;
            ClipToBounds = true;
            Cursor = System.Windows.Input.Cursors.Hand;
            Visibility = Visibility.Collapsed;
            Animator.Tick += Step;
            Animator.StateChanged += () => lastT = -1;
            ToolTipService.SetShowDuration(this, 60000);
        }

        public void SetItems(List<WeatherStatement> list)
        {
            items = list ?? new();
            Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ToolTip = items.Count == 0 ? null : new ToolTip
            {
                MaxWidth = 380,
                Content = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    Text = string.Join("\n\n", items.Select(i => $"{i.Label}: {i.Text}"))
                }
            };
            runs.Clear();
            offset = -1;
            InvalidateVisual();
        }

        void Layout()
        {
            runs.Clear();
            double x = 0;
            foreach (var it in items)
            {
                var ft = new FormattedText($"{it.Label.ToUpperInvariant()}  {it.Text}", System.Globalization.CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight, Paint.Face, 12, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                ft.SetForegroundBrush(LabelBrush, 0, it.Label.Length);
                ft.SetFontWeight(FontWeights.Bold, 0, it.Label.Length);
                runs.Add((ft, DotFor(it.Kind), x));
                x += 14 + ft.WidthIncludingTrailingWhitespace + 34;
            }
            contentWidth = x;
        }

        void Step(double t)
        {
            if (items.Count == 0 || !IsVisible) { lastT = t; return; }
            if (lastT >= 0 && offset >= 0) offset += (t - lastT) * Speed;
            lastT = t;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double W = ActualWidth, H = ActualHeight;
            dc.DrawRoundedRectangle(Back, Edge, new Rect(.5, .5, W - 1, H - 1), 10, 10);
            if (items.Count == 0) return;
            if (runs.Count == 0) Layout();
            if (offset < 0) offset = W - 12; // first statement starts at the left edge, readable even while paused
            if (contentWidth <= 0) return;
            // the whole strip repeats; start just off the right edge the first time round
            double start = W - (offset % (contentWidth + W));
            dc.PushClip(new RectangleGeometry(new Rect(8, 0, W - 16, H)));
            for (int pass = 0; pass < 2; pass++)
            {
                double baseX = start + pass * (contentWidth + W);
                foreach (var (text, dot, x) in runs)
                {
                    double px = baseX + x;
                    if (px > W || px + text.Width + 14 < 0) continue;
                    dc.DrawEllipse(dot, null, new Point(px + 4, H / 2), 4, 4);
                    dc.DrawText(text, new Point(px + 14, (H - text.Height) / 2));
                }
            }
            dc.Pop();
        }
    }
}
