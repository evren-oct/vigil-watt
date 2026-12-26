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
        _timer.Stop();
        _sampler = new();
        Latest = null;
        Publish();
        if (!Options.SystemMonitorEnabled || (!_page && Options.MonitorItems == 0)) return;
        _timer.Start();
        Tick(_timer, null!);
    }

    private async void Tick(DispatcherQueueTimer sender, object args)
    {
        if (_busy || _disposed || !_timer.IsRunning) return;
        var generation = _generation;
        var sampler = _sampler;
        var mask = _page ? 15 : Options.MonitorItems;
        _busy = true;
        try
        {
            var sample = await Task.Run(() => sampler.Read(TimeSpan.FromSeconds(1),
                (mask & 3) != 0, (mask & 4) != 0, (mask & 8) != 0));
            if (!_disposed && generation == _generation) Latest = sample;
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
        return items.ToArray();
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Stop();
        _timer.Tick -= Tick;
    }
}
