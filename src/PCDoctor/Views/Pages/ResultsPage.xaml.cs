using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PCDoctor.Controls;
using PCDoctor.ViewModels;

namespace PCDoctor.Views.Pages;

public partial class ResultsPage : Page
{
    private static readonly Brush BeforeBrush = MakeBrush(0x8B, 0x94, 0x9E);
    private static readonly Brush AfterBrush = MakeBrush(0x0A, 0x84, 0xFF);

    public ResultsPage()
    {
        InitializeComponent();
        DataContext = ResultsViewModel.Instance;
        ResultsViewModel.Instance.DataChanged += BuildCharts;
        Unloaded += (_, _) => ResultsViewModel.Instance.DataChanged -= BuildCharts;
        Loaded += (_, _) => BuildCharts();
    }

    private void BuildCharts()
    {
        Charts.Children.Clear();
        var s = ResultsViewModel.Instance.Session;
        if (s == null) return;
        var ids = (s.Before?.Bench.Scenes ?? new()).Select(x => x.Id)
            .Union((s.After?.Bench.Scenes ?? new()).Select(x => x.Id)).ToList();
        foreach (var id in ids)
        {
            var b = s.Before?.Bench.Scenes.FirstOrDefault(x => x.Id == id);
            var a = s.After?.Bench.Scenes.FirstOrDefault(x => x.Id == id);
            var chart = new LineChart { Title = (b ?? a)!.Name + ", мс", MinY = 0 };
            chart.Series.Add(new ChartSeries { Name = "До", Stroke = BeforeBrush, Unit = " мс" });
            chart.Series.Add(new ChartSeries { Name = "После", Stroke = AfterBrush, Unit = " мс" });
            int n = Math.Max(b?.FrameTimeGraph.Count ?? 0, a?.FrameTimeGraph.Count ?? 0);
            chart.MaxPoints = Math.Max(2, n);
            if (b != null) chart.SetData(0, b.FrameTimeGraph.Select(v => (double?)v));
            if (a != null) chart.SetData(1, a.FrameTimeGraph.Select(v => (double?)v));
            // Ограничиваем ось, чтобы единичный фриз не сплющил график
            var all = (b?.FrameTimeGraph ?? new()).Concat(a?.FrameTimeGraph ?? new()).OrderBy(v => v).ToList();
            if (all.Count > 10) chart.MaxY = Math.Ceiling(all[(int)(all.Count * 0.995)] * 1.3);
            var border = new Border { Height = 220, Child = chart, Margin = new Thickness(0, 0, 12, 12) };
            border.SetResourceReference(StyleProperty, "Tile");
            Charts.Children.Add(border);
        }
    }

    private static Brush MakeBrush(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }
}
