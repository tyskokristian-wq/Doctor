using System.Text;
using System.Windows.Controls;
using System.Windows.Media;
using PCDoctor.Controls;
using PCDoctor.Core.Hardware;

namespace PCDoctor.Views.Pages;

public partial class MonitorPage : Page
{
    // Буфер общий для всех экземпляров страницы, чтобы история не терялась при переходах
    private static readonly List<SensorSnapshot> History = new();
    private static bool _subscribed;

    private static readonly Brush Blue = Freeze("#0A84FF"), Green = Freeze("#3FB950"), Orange = Freeze("#F0883E"),
                                  Purple = Freeze("#A371F7"), Red = Freeze("#F85149");

    public MonitorPage()
    {
        InitializeComponent();
        TempChart.Series.Add(new ChartSeries { Name = "CPU", Stroke = Blue, Unit = " °C" });
        TempChart.Series.Add(new ChartSeries { Name = "GPU", Stroke = Green, Unit = " °C" });
        TempChart.Series.Add(new ChartSeries { Name = "GPU Hot Spot", Stroke = Orange, Unit = " °C" });
        LoadChart.Series.Add(new ChartSeries { Name = "CPU", Stroke = Blue, Unit = "%" });
        LoadChart.Series.Add(new ChartSeries { Name = "GPU", Stroke = Green, Unit = "%" });
        LoadChart.Series.Add(new ChartSeries { Name = "ОЗУ", Stroke = Purple, Unit = "%" });
        LoadChart.MinY = 0; LoadChart.MaxY = 100;
        ClockChart.Series.Add(new ChartSeries { Name = "CPU", Stroke = Blue, Unit = " МГц" });
        ClockChart.Series.Add(new ChartSeries { Name = "GPU", Stroke = Green, Unit = " МГц" });
        ClockChart.MinY = 0;
        PowerChart.Series.Add(new ChartSeries { Name = "CPU Вт", Stroke = Blue });
        PowerChart.Series.Add(new ChartSeries { Name = "GPU Вт", Stroke = Green });
        PowerChart.Series.Add(new ChartSeries { Name = "Вент. GPU %", Stroke = Red });
        PowerChart.MinY = 0;

        if (!_subscribed)
        {
            _subscribed = true;
            HardwareMonitor.Instance.Updated += s =>
            {
                lock (History)
                {
                    History.Add(s);
                    if (History.Count > 120) History.RemoveAt(0);
                }
            };
        }
        HardwareMonitor.Instance.Updated += OnUpdate;
        Unloaded += (_, _) => HardwareMonitor.Instance.Updated -= OnUpdate;
        Loaded += (_, _) =>
        {
            HardwareMonitor.Instance.Updated -= OnUpdate;
            HardwareMonitor.Instance.Updated += OnUpdate;
            Redraw();
        };
    }

    private void OnUpdate(SensorSnapshot s) => Dispatcher.BeginInvoke(Redraw);

    private void Redraw()
    {
        List<SensorSnapshot> h;
        lock (History) h = History.ToList();
        TempChart.SetData(0, h.Select(x => x.CpuTemp));
        TempChart.SetData(1, h.Select(x => x.GpuTemp));
        TempChart.SetData(2, h.Select(x => x.GpuHotSpot));
        LoadChart.SetData(0, h.Select(x => x.CpuLoad));
        LoadChart.SetData(1, h.Select(x => x.GpuLoad));
        LoadChart.SetData(2, h.Select(x => x.RamLoad));
        ClockChart.SetData(0, h.Select(x => x.CpuClock));
        ClockChart.SetData(1, h.Select(x => x.GpuClock));
        PowerChart.SetData(0, h.Select(x => x.CpuPower));
        PowerChart.SetData(1, h.Select(x => x.GpuPower));
        PowerChart.SetData(2, h.Select(x => x.GpuFan));
        foreach (var c in new[] { TempChart, LoadChart, ClockChart, PowerChart }) c.Refresh();

        var s = h.LastOrDefault();
        if (s == null) return;
        var sb = new StringBuilder();
        sb.AppendLine($"CPU: {V(s.CpuTemp, "°C")}  загрузка {V(s.CpuLoad, "%")}  частота {V(s.CpuClock, "МГц")}  {V(s.CpuPower, "Вт")}");
        if (s.CoreTemps.Length > 0) sb.AppendLine("     ядра: " + string.Join("  ", s.CoreTemps.Select((t, i) => $"#{i + 1} {t:0}°C")));
        sb.AppendLine($"GPU: {V(s.GpuTemp, "°C")}  hot spot {V(s.GpuHotSpot, "°C")}  загрузка {V(s.GpuLoad, "%")}  ядро {V(s.GpuClock, "МГц")}  память {V(s.GpuMemClock, "МГц")}");
        sb.AppendLine($"     питание {V(s.GpuPower, "Вт")}  вентилятор {V(s.GpuFan, "%")} {V(s.GpuFanRpm, "об/мин")}  видеопамять {V(s.GpuVramUsedMb, "МБ")}");
        sb.AppendLine($"ОЗУ: {V(s.RamLoad, "%")}  занято {V(s.RamUsedGb, "ГБ")}  свободно {V(s.RamAvailGb, "ГБ")}");
        foreach (var (name, t) in s.DiskTemps) sb.AppendLine($"Диск {name}: {t:0} °C");
        foreach (var f in s.Fans) sb.AppendLine($"Вентилятор {f.Name}: {f.Rpm:0} об/мин");
        Details.Text = sb.ToString().TrimEnd();
    }

    private static string V(double? v, string unit) => v.HasValue ? $"{v:0.#} {unit}" : "—";

    private static Brush Freeze(string hex)
    {
        var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        b.Freeze();
        return b;
    }
}
