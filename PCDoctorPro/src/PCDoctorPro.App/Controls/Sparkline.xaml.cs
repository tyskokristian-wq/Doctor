using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace PCDoctorPro.App.Controls;

/// <summary>Compact 60-second history chart for dashboard cards.</summary>
public partial class Sparkline : UserControl
{
    public static readonly DependencyProperty ValuesProperty =
        DependencyProperty.Register(nameof(Values), typeof(ObservableCollection<double>), typeof(Sparkline),
            new PropertyMetadata(null, OnValuesChanged));

    public ObservableCollection<double>? Values
    {
        get => (ObservableCollection<double>?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public Sparkline()
    {
        InitializeComponent();
        Chart.Sections = new System.Collections.ObjectModel.ObservableCollection<LiveChartsCore.VisualElements.VisualElement>();
    }

    private static void OnValuesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var self = (Sparkline)d;
        if (e.NewValue is ObservableCollection<double> values)
        {
            self.Chart.Series = new ISeries[]
            {
                new LineSeries<double>
                {
                    Values = values,
                    Fill = null,
                    Stroke = new SolidColorPaint(new SKColor(59, 130, 246)) { StrokeThickness = 2 },
                    GeometrySize = 0,
                    LineSmoothness = 0.6,
                }
            };
            self.Chart.XAxes = new[] { new Axis { IsVisible = false } };
            self.Chart.YAxes = new[] { new Axis { IsVisible = false } };
        }
    }
}
