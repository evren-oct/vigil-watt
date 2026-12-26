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
    public string Coverage { get; private set; } = "";
    public string Warning { get; private set; } = "";
    private GpuMeter _gpu = new();
    private bool _readingGpu;
    private long _nextGpu;
    public Dictionary<string, double> Cards { get; private set; } = new();
    public sealed record Adapter(string Prefix, string Path, string Name);
    public Adapter[] Adapters { get; private set; } = [];
    public string CardLabel(string key) => Adapters.FirstOrDefault(a => key.StartsWith(a.Prefix, StringComparison.Ordinal)) is { } a
        ? a.Name + " · " + key[a.Prefix.Length..] : key;

    public double? BusyGpu
    {
        get
        {
            if (Options.PillGpuPath == null) return Cards.Values.Select(v => (double?)v).Max();
            var matches = Adapters.Where(a => string.Equals(a.Path, Options.PillGpuPath, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length != 1) return null;
            return Cards.Where(x => x.Key.StartsWith(matches[0].Prefix, StringComparison.Ordinal)).Select(x => (double?)x.Value).Max();
        }
    }

    private static async Task<Adapter[]> ResolveAdapters()
    {
        try
        {
            using var manager = Windows.Devices.Display.Core.DisplayManager.Create(
                Windows.Devices.Display.Core.DisplayManagerOptions.None);
            var result = new List<Adapter>();
            foreach (var a in manager.GetCurrentAdapters())
            {
                string path = a.DeviceInterfacePath;
                if (string.IsNullOrWhiteSpace(path)) continue;
                string name = $"PCI {a.PciVendorId:X4}:{a.PciDeviceId:X4}";
                try
                {
                    var info = await Windows.Devices.Enumeration.DeviceInformation.CreateFromIdAsync(path);
                    if (!string.IsNullOrWhiteSpace(info?.Name)) name = info.Name;
                }
                catch (Exception) { /* PCI identity remains useful. */ }
                result.Add(new($"0x{a.Id.HighPart:x8}_0x{a.Id.LowPart:x8}_phys_", path, name));
            }
            return result.ToArray();
        }
        catch (Exception) { return []; }
    }
    private CancellationTokenSource _cancel = new();
    private long _nextSensors;
    private bool _readingSensors;
    public SensorReader.Reading[] Sensors { get; private set; } = [];
    public string SensorStatus { get; private set; } = "";
    private bool _page, _busy;
    private volatile bool _disposed;
    private volatile int _generation;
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
        Configure(preserveNetwork: Options.SystemMonitorEnabled && Options.RecordTraffic && !_busy);
    }

    public void Apply() => Configure(false);

    private void Configure(bool preserveNetwork)
    {
        if (_disposed) return;
        _generation++;
        _cancel.Cancel();
        _cancel.Dispose();
        _cancel = new();
        _nextSensors = 0;
        Sensors = [];
        SensorStatus = "";
        var previous = _gpu;
        _gpu = new();
        if (!_readingGpu) previous.Dispose();
        Cards = new();
        _nextGpu = 0;
        _timer.Stop();
        if (!preserveNetwork) _sampler = new();
        Latest = null;
        Publish();
        var record = Options.SystemMonitorEnabled && Options.RecordTraffic;
        if (!record && History.Count > 0) _ = Task.Run(() =>
        {
            lock (_ledger)
                try { if (!_disposed) _ledger.Flush(); }
                catch (Exception e) { Log.Warn(e.Message); }
        });
        if (!_page && !record && (!Options.SystemMonitorEnabled || Options.ActiveMetrics == 0)) return;
        _timer.Interval = TimeSpan.FromSeconds(!_page && Options.ActiveMetrics == 0 ? 5 : 1);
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
        if (enabled && Options.SensorsEnabled && (_page || (Options.ActiveMetrics & 960) != 0)
            && !_readingSensors && Environment.TickCount64 >= _nextSensors)
            ReadSensors(generation, _cancel.Token);
        if (enabled && (_page || (Options.ActiveMetrics & 16) != 0) &&
            !_readingGpu && Environment.TickCount64 >= _nextGpu) ReadGpu(_gpu, generation);
        var mask = (_page ? 15 : Options.ActiveMetrics) | (record ? 3 : 0);
        bool page = _page;
        var selected = Options.TrafficAdapter is string id ?
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { id } : null;
        _busy = true;
        try
        {
            var history = History;
            string coverage = Coverage;
            string warning = "";
            var sample = await Task.Run(() =>
            {
                var value = enabled ? sampler.Read(interval,
                    (mask & 3) != 0, (mask & 4) != 0, (mask & 8) != 0, selected) : null;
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
                            coverage = _ledger.First == null ? "" : $"从 {_ledger.First?.ToLocalTime():yyyy-MM-dd HH:mm} 起 · 仅含有效采样区间";
                            if (_ledger.LastGap is { } gap) coverage += $" · 最近恢复 {gap.ToLocalTime():MM-dd HH:mm}";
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
                Coverage = coverage;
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

    private async void ReadSensors(int generation, CancellationToken token)
    {
        _readingSensors = true;
        _nextSensors = Environment.TickCount64 + 5000;
        try
        {
            var local = Task.Run(() => SensorReader.ReadAsync(token), token);
            var driver = Options.NvidiaQuery ? Task.Run(() => SensorReader.NvidiaAsync(token), token) : Task.FromResult(Array.Empty<SensorReader.Reading>());
            SensorReader.Reading[] values;
            try { values = await local; }
            catch (Exception) { values = []; }
            var nvidia = await driver;
            if (nvidia.Length > 0 && !values.Any(x => x.Id.StartsWith("/gpu-nvidia/", StringComparison.Ordinal)))
                values = values.Concat(nvidia).ToArray();
            if (_disposed || generation != _generation) return;
            Sensors = values;
            string source = string.Join(" + ", values.Select(v => v.Id.StartsWith("SMI/") ? "NVIDIA SMI" : "LibreHardwareMonitor").Distinct());
            SensorStatus = values.Length == 0 ? "本机服务不可用或无匹配的温度及功耗读数" : $"{source} · 获取于 {DateTime.Now:HH:mm:ss}";
            if (values.Length == 0) _nextSensors = Environment.TickCount64 + 30000;
        }
        catch (Exception)
        {
            if (_disposed || generation != _generation) return;
            Sensors = [];
            SensorStatus = "本机传感器服务不可用或数据格式不匹配";
            _nextSensors = Environment.TickCount64 + 30000;
        }
        finally { _readingSensors = false; }
        Publish();
    }

    private async void ReadGpu(GpuMeter meter, int generation)
    {
        _readingGpu = true;
        _nextGpu = Environment.TickCount64 + 2000;
        try
        {
            var cards = await Task.Run(meter.Read);
            if (cards.Count > 0 && !cards.Keys.ToHashSet().SetEquals(Cards.Keys))
            {
                var adapters = await Task.Run(ResolveAdapters).WaitAsync(TimeSpan.FromSeconds(3));
                if (!_disposed && generation == _generation) Adapters = adapters;
            }
            if (!_disposed && generation == _generation)
            {
                Cards = cards;
                Publish();
            }
        }
        catch (TimeoutException)
        {
            if (!_disposed && generation == _generation)
            {
                Cards = new();
                Adapters = [];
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
        int mask = Options.ActiveMetrics;
        var items = new Dictionary<int, string>();
        if ((mask & 1) != 0) items[1] = "↓ " + Rate(Latest?.Download);
        if ((mask & 2) != 0) items[2] = "↑ " + Rate(Latest?.Upload);
        if ((mask & 4) != 0) items[4] = "CPU " + Percent(Latest?.CpuPercent);
        if ((mask & 8) != 0) items[8] = "RAM " + Percent(Latest?.MemoryPercent);
        if ((mask & 16) != 0) items[16] = "GPU " + Percent(BusyGpu);
        if ((mask & 32) != 0 && Options.RecordTraffic)
        {
            string today = History.TryGetValue(DateOnly.FromDateTime(DateTime.Today), out var total)
                ? Rate((double)total.Rx + total.Tx).Replace("/s", "") : "—";
            items[32] = "今日 " + today;
        }
        if (Options.SensorsEnabled)
        {
            AddSensor(64, "CPU", false);
            AddSensor(128, "GPU", false);
            AddSensor(256, "CPU", true);
            AddSensor(512, "GPU", true);
        }
        return Options.OrderedMetrics().Select(i => 1 << i).Where(items.ContainsKey).Select(key => items[key]).ToArray();

        void AddSensor(int flag, string device, bool power)
        {
            if ((mask & flag) == 0) return;
            var matches = Sensors.Where(x => x.Device == device && x.Power == power).ToArray();
            items[flag] = device + " " + (matches.Length == 1 ? matches[0].Display : power ? "— W" : "— °C");
        }
    }

    public async Task ClearHistoryAsync()
    {
        _timer.Stop();
        _generation++;
        try
        {
            await Task.Run(() => { lock (_ledger) { if (!_disposed) _ledger.Clear(); } });
            History = new();
            Coverage = "";
            Warning = "";
        }
        finally { Apply(); }
    }

    private int _closing;

    internal void FinishRecording()
    {
        if (Interlocked.Exchange(ref _closing, 1) != 0) return;
        _disposed = true;
        if (!Monitor.TryEnter(_ledger, TimeSpan.FromSeconds(1)))
        {
            Log.Warn("等待流量写入超时，最近的记录可能未保存");
            return;
        }
        try { _ledger.Dispose(); }
        finally { Monitor.Exit(_ledger); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        try { FinishRecording(); }
        catch (Exception ex) { Log.Warn($"流量保存失败: {ex.Message}"); }
        _cancel.Cancel();
        _cancel.Dispose();
        _ = Task.Run(_gpu.Dispose);
        _timer.Stop();
        _timer.Tick -= Tick;
    }
}
