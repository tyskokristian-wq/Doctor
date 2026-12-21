using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace PCDoctor.Controls;

public sealed class ChartSeries
{
    public string Name { get; init; } = "";
    public Brush Stroke { get; init; } = Brushes.DodgerBlue;
    public List<double?> Values { get; } = new();
    public string Unit { get; init; } = "";
}

/// <summary>Лёгкий линейный график без внешних библиотек (рисуется в OnRender).</summary>
public sealed class LineChart : FrameworkElement
{
    public List<ChartSeries> Series { get; } = new();

    public double? MinY { get; set; }
    public double? MaxY { get; set; }
    public int MaxPoints { get; set; } = 120;
    public string Title { get; set; } = "";
    public bool ShowLegend { get; set; } = true;

    private static readonly Typeface Face = new("Segoe UI");

    public void Push(int seriesIndex, double? value)
    {
        var s = Series[seriesIndex];
        s.Values.Add(value);
        while (s.Values.Count > MaxPoints) s.Values.RemoveAt(0);
    }

    public void SetData(int seriesIndex, IEnumerable<double?> values)
    {
        var s = Series[seriesIndex];
        s.Values.Clear();
        s.Values.AddRange(values);
    }

    public void Refresh() => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 40 || h < 40) return;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var textBrush = TryFindResource("TextFillColorSecondaryBrush") as Brush ?? Brushes.Gray;
        var gridBrush = new SolidColorBrush(Color.FromArgb(40, 128, 128, 128));
        var gridPen = new Pen(gridBrush, 1);
        gridPen.Freeze();

        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));

        double top = 8, left = 40, right = 8, bottom = ShowLegend ? 26 : 8;
        if (!string.IsNullOrEmpty(Title))
        {
            var ft = Text(Title, 13, TryFindResource("TextFillColorPrimaryBrush") as Brush ?? Brushes.White, dpi, FontWeights.SemiBold);
            dc.DrawText(ft, new Point(left, 2));
            top = 24;
        }
        double plotW = w - left - right, plotH = h - top - bottom;
        if (plotW < 10 || plotH < 10) return;

        var all = Series.SelectMany(s => s.Values).Where(v => v.HasValue).Select(v => v!.Value).ToList();
        double min = MinY ?? (all.Count > 0 ? Math.Floor(all.Min() / 10) * 10 : 0);
        double max = MaxY ?? (all.Count > 0 ? Math.Ceiling(all.Max() / 10) * 10 : 100);
        if (MaxY == null && all.Count > 0 && all.Max() > max) max = all.Max();
        if (max - min < 1) max = min + 1;

        // Сетка и подписи оси Y
        for (int i = 0; i <= 4; i++)
        {
            double y = top + plotH * i / 4.0;
            dc.DrawLine(gridPen, new Point(left, y), new Point(left + plotW, y));
            double val = max - (max - min) * i / 4.0;
            var ft = Text(val.ToString("0", CultureInfo.InvariantCulture), 11, textBrush, dpi);
            dc.DrawText(ft, new Point(left - ft.Width - 6, y - ft.Height / 2));
        }

        int points = Math.Max(MaxPoints, Series.Count == 0 ? 0 : Series.Max(s => s.Values.Count));
        foreach (var s in Series)
        {
            if (s.Values.Count < 2) continue;
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                bool started = false;
                int offset = points - s.Values.Count;
                for (int i = 0; i < s.Values.Count; i++)
                {
                    var v = s.Values[i];
                    if (!v.HasValue) { started = false; continue; }
                    double x = left + plotW * (i + offset) / Math.Max(1, points - 1);
                    double y = top + plotH * (1 - (Math.Clamp(v.Value, min, max) - min) / (max - min));
                    if (!started) { ctx.BeginFigure(new Point(x, y), false, false); started = true; }
                    else ctx.LineTo(new Point(x, y), true, true);
                }
            }
            geo.Freeze();
            var pen = new Pen(s.Stroke, 2) { LineJoin = PenLineJoin.Round };
            pen.Freeze();
            dc.DrawGeometry(null, pen, geo);
        }

        if (ShowLegend)
        {
            double x = left;
            foreach (var s in Series)
            {
                var last = s.Values.LastOrDefault(v => v.HasValue);
                string label = last.HasValue ? $"{s.Name}: {last.Value:0.#}{s.Unit}" : s.Name;
                dc.DrawRoundedRectangle(s.Stroke, null, new Rect(x, h - 16, 10, 10), 2, 2);
                var ft = Text(label, 12, textBrush, dpi);
                dc.DrawText(ft, new Point(x + 14, h - 19));
                x += ft.Width + 30;
            }
        }
    }

    private static FormattedText Text(string s, double size, Brush brush, double dpi, FontWeight? weight = null) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            weight.HasValue ? new Typeface(Face.FontFamily, FontStyles.Normal, weight.Value, FontStretches.Normal) : Face,
            size, brush, dpi);
}
