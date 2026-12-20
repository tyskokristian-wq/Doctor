using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PCDoctorPro.App.Controls;

/// <summary>Circular score indicator (0-100 or "no data").</summary>
public partial class ScoreRing : UserControl
{
    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(nameof(Value), typeof(double?), typeof(ScoreRing),
            new PropertyMetadata(null, (s, _) => ((ScoreRing)s).Redraw()));

    public static readonly DependencyProperty LabelProperty =
        DependencyProperty.Register(nameof(Label), typeof(string), typeof(ScoreRing),
            new PropertyMetadata(""));

    public static readonly DependencyProperty DisplayValueProperty =
        DependencyProperty.Register(nameof(DisplayValue), typeof(string), typeof(ScoreRing),
            new PropertyMetadata("—"));

    public static readonly DependencyProperty RingBrushProperty =
        DependencyProperty.Register(nameof(RingBrush), typeof(Brush), typeof(ScoreRing),
            new PropertyMetadata(Brushes.Gray));

    public double? Value { get => (double?)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public string DisplayValue { get => (string)GetValue(DisplayValueProperty); set => SetValue(DisplayValueProperty, value); }
    public Brush RingBrush { get => (Brush)GetValue(RingBrushProperty); set => SetValue(RingBrushProperty, value); }

    public ScoreRing()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Redraw();
        Loaded += (_, _) => Redraw();
    }

    private void Redraw()
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) size = 120;
        var cx = size / 2; var cy = size / 2; var r = size / 2 - 8;
        Track.Data = CircleGeometry(cx, cy, r, 360);
        if (Value.HasValue)
        {
            var frac = Math.Clamp(Value.Value / 100.0, 0, 1);
            Arc.Data = CircleGeometry(cx, cy, r, frac * 360);
            Arc.Visibility = Visibility.Visible;
            DisplayValue = $"{Value:F0}";
            RingBrush = (Brush)(Value.Value switch
            {
                >= 80 => TryFindResource("GoodBrush"),
                >= 70 => TryFindResource("FairBrush"),
                >= 50 => TryFindResource("WarnBrush"),
                >= 25 => TryFindResource("BadBrush"),
                _ => TryFindResource("CriticalBrush"),
            } ?? Brushes.Gray);
        }
        else
        {
            Arc.Visibility = Visibility.Collapsed;
            DisplayValue = "—";
            RingBrush = (Brush)(TryFindResource("TextMutedBrush") ?? Brushes.Gray);
        }
    }

    private static Geometry CircleGeometry(double cx, double cy, double r, double degrees)
    {
        if (degrees <= 0) return Geometry.Empty;
        if (degrees >= 360)
            return new EllipseGeometry(new Point(cx, cy), r, r);
        var start = new Point(cx, cy - r);
        var rad = (degrees - 90) * Math.PI / 180.0;
        var end = new Point(cx + r * Math.Cos(rad), cy + r * Math.Sin(rad));
        var fig = new PathFigure { StartPoint = start, IsClosed = false };
        fig.Segments.Add(new ArcSegment(end, new Size(r, r), 0, degrees > 180, SweepDirection.Clockwise, true));
        return new PathGeometry(new[] { fig });
    }
}
