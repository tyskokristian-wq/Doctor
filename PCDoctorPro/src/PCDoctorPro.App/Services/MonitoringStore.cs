using System.Collections.ObjectModel;
using PCDoctorPro.Core.Helpers;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.App.Services;

/// <summary>
/// Bounded time-series store for charts. One ring buffer per sensor,
/// capacity derived from poll interval x history window (capped).
/// </summary>
public sealed class MonitoringStore : IDisposable
{
    private readonly ISensorService _sensors;
    private readonly Dictionary<string, RingBuffer<TimedValue>> _series = new();
    private readonly object _lock = new();
    private bool _paused;

    public int CapacityPerSensor { get; private set; } = 3600;
    public bool IsPaused { get => _paused; set => _paused = value; }

    public MonitoringStore(ISensorService sensors)
    {
        _sensors = sensors;
        _sensors.SensorsUpdated += OnSensorsUpdated;
    }

    public void Configure(TimeSpan pollInterval, TimeSpan history)
    {
        var capacity = (int)Math.Clamp(history / pollInterval, 60, 21600);
        lock (_lock)
        {
            CapacityPerSensor = capacity;
            // Rebuild buffers that exceed the new cap.
            foreach (var key in _series.Keys.ToList())
            {
                var old = _series[key].Snapshot();
                var nb = new RingBuffer<TimedValue>(capacity);
                foreach (var v in old.TakeLast(capacity)) nb.Add(v);
                _series[key] = nb;
            }
        }
    }

    private void OnSensorsUpdated(object? sender, SensorUpdatedEventArgs e)
    {
        if (_paused) return;
        var now = e.TimestampUtc;
        lock (_lock)
        {
            foreach (var s in _sensors.Sensors)
            {
                if (!s.Value.HasValue) continue;
                if (!_series.TryGetValue(s.Descriptor.Id, out var buf))
                {
                    buf = new RingBuffer<TimedValue>(CapacityPerSensor);
                    _series[s.Descriptor.Id] = buf;
                }
                buf.Add(new TimedValue(now, s.Value.Value));
            }
        }
    }

    public TimedValue[] GetSeries(string sensorId, TimeSpan window)
    {
        lock (_lock)
        {
            if (!_series.TryGetValue(sensorId, out var buf)) return Array.Empty<TimedValue>();
            var cutoff = DateTimeOffset.UtcNow - window;
            return buf.Snapshot().Where(v => v.TimestampUtc >= cutoff).ToArray();
        }
    }

    public ObservableCollection<double> GetObservable(string sensorId, TimeSpan window, int maxPoints = 120)
    {
        var data = GetSeries(sensorId, window);
        var step = Math.Max(1, data.Length / maxPoints);
        var col = new ObservableCollection<double>();
        for (var i = 0; i < data.Length; i += step) col.Add(data[i].Value);
        return col;
    }

    public void Clear()
    {
        lock (_lock) _series.Clear();
    }

    public void Dispose()
    {
        _sensors.SensorsUpdated -= OnSensorsUpdated;
    }
}
