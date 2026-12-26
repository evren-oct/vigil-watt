using Microsoft.UI.Dispatching;
using VigilWatt.Core.Settings;
using VigilWatt.Core.SystemTelemetry;
using VigilWatt.Core.Utils;

namespace VigilWatt.App.Services;

/// <summary>
/// 功 能： 按可见页面与贴片需求共享后台采样。
/// 2026/12/26 21:05:00 Codex
/// </summary>
public sealed class SystemTelemetryService : IDisposable
{
    private readonly DispatcherQueueTimer _timer;
    private SystemSampler _sampler = new();
    private readonly TrafficLedger _ledger = new(Path.Combine(AppPaths.RootDir, "traffic.db"));
    public Dictionary<DateOnly, TrafficLedger.Total> History { get; private set; } = new();
    public string Warning { get; private set; } = "";
    private GpuMeter _gpu = new();
    private bool _readingGpu;
    private long _nextGpu;
    public Dictionary<string, double> Cards { get; private set; } = new();
    public double? BusyGpu => Cards.Values.Select(v => (double?)v).Max();
    private bool _page, _busy, _disposed;
    private int _generation;
    private string _lastText = "";
    public SystemSampler.Sample? Latest { get; private set; }
    public event Action? Changed;
    public event Action? PillChanged;
    private static AppSettings Options => App.Services.Settings;

    public SystemTelemetryService()
    {
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += Tick;
    }

    public void ShowPage(bool visible)
    {
        if (_page == visible) return;
        _page = visible;
        Apply();
    }

    public void Apply()
    {
        if (_disposed) return;
        _generation++;
        var previous = _gpu;
        _gpu = new();
        if (!_readingGpu) _ = Task.Run(previous.Dispose);
        Cards = new();
        _nextGpu = 0;
        _timer.Stop();
        _sampler = new();
        Latest = null;
        Publish();
        var record = Options.SystemMonitorEnabled && Options.RecordTraffic;
        if (!record) _ = Task.Run(() =>
        {
            lock (_ledger)
                try { if (!_disposed) _ledger.Flush(); }
                catch (Exception e) { Log.Warn(e.Message); }
        });
        if (!_page && !record && (!Options.SystemMonitorEnabled || Options.MonitorItems == 0)) return;
        _timer.Interval = TimeSpan.FromSeconds(!_page && Options.MonitorItems == 0 ? 5 : 1);
        _timer.Start();
        Tick(_timer, null!);
    }

    private async void Tick(DispatcherQueueTimer sender, object args)
    {
        if (_busy || _disposed || !_timer.IsRunning) return;
        var generation = _generation;
        var sampler = _sampler;
        var enabled = Options.SystemMonitorEnabled;
        var record = enabled && Options.RecordTraffic;
        var interval = _timer.Interval;
        if (enabled && (_page || (Options.MonitorItems & 16) != 0) &&
            !_readingGpu && Environment.TickCount64 >= _nextGpu) ReadGpu(_gpu, generation);
        var mask = (_page ? 15 : Options.MonitorItems) | (record ? 3 : 0);
        bool page = _page;
        _busy = true;
        try
        {
            var history = History;
            string warning = "";
            var sample = await Task.Run(() =>
            {
                var value = enabled ? sampler.Read(interval,
                    (mask & 3) != 0, (mask & 4) != 0, (mask & 8) != 0) : null;
                if (record || (page && File.Exists(Path.Combine(AppPaths.RootDir, "traffic.db"))))
                {
                    lock (_ledger)
                    {
                        if (_disposed || generation != _generation) return value;
                        try
                        {
                            _ledger.Load();
                            if (record && value != null)
                                foreach (var item in value.Transfers) _ledger.Add(value.At.ToLocalTime(), item);
                            history = _ledger.Days();
                            _ledger.Flush(false);
                            if (_ledger.Unsaved) warning = "流量尚未保存";
                        }
                        catch (Exception ex)
                        {
                            warning = "流量库不可用或未保存";
                            Log.InfoThrottled("traffic-store", ex.Message, TimeSpan.FromMinutes(1));
                        }
                    }
                }
                return value;
            });
            if (!_disposed && generation == _generation)
            {
                Latest = sample;
                History = history;
                Warning = warning;
                if (!enabled) _timer.Stop();
            }
        }
        catch (Exception ex)
        {
            if (_disposed || generation != _generation) return;
            Latest = null;
            Log.InfoThrottled("system-sample", ex.Message, TimeSpan.FromMinutes(1));
        }
        finally { _busy = false; }
        if (!_disposed && generation == _generation) Publish();
    }

    private async void ReadGpu(GpuMeter meter, int generation)
    {
        _readingGpu = true;
        _nextGpu = Environment.TickCount64 + 2000;
        try
        {
            var cards = await Task.Run(meter.Read);
            if (!_disposed && generation == _generation)
            {
                Cards = cards;
                Publish();
            }
        }
        finally
        {
            if (_disposed || generation != _generation) meter.Dispose();
            _readingGpu = false;
        }
    }

    private void Publish()
    {
        Changed?.Invoke();
        var text = string.Join("|", PillItems());
        if (text == _lastText) return;
        _lastText = text;
        PillChanged?.Invoke();
    }

    internal static string Rate(double? value) => value switch
    {
        null => "—",
        >= 1e9 => $"{value / 1e9:0.#} GB/s",
        >= 1e6 => $"{value / 1e6:0.#} MB/s",
        >= 1000 => $"{value / 1000:0.#} KB/s",
        _ => $"{value:0} B/s"
    };
    internal static string Percent(double? value) => value.HasValue ? $"{value:0}%" : "—";

    public string[] PillItems()
    {
        if (!Options.SystemMonitorEnabled) return [];
        int mask = Options.MonitorItems;
        var items = new List<string>();
        if ((mask & 1) != 0) items.Add("↓ " + Rate(Latest?.Download));
        if ((mask & 2) != 0) items.Add("↑ " + Rate(Latest?.Upload));
        if ((mask & 4) != 0) items.Add("CPU " + Percent(Latest?.CpuPercent));
        if ((mask & 8) != 0) items.Add("RAM " + Percent(Latest?.MemoryPercent));
        if ((mask & 16) != 0) items.Add("GPU " + Percent(BusyGpu));
        return items.ToArray();
    }

    public void Dispose()
    {
        _disposed = true;
        _ = Task.Run(_gpu.Dispose);
        _timer.Stop();
        _timer.Tick -= Tick;
        Task.Run(() => { lock (_ledger) _ledger.Dispose(); }).Wait(TimeSpan.FromSeconds(2));
    }
}
