using Microsoft.UI.Dispatching;
using VigilWatt.Core.Settings;
using VigilWatt.Core.SystemTelemetry;
using VigilWatt.Core.Utils;

using VigilWatt.App.Localization;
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
    public IReadOnlyDictionary<DateOnly, TrafficLedger.Total> History { get; private set; } = new Dictionary<DateOnly, TrafficLedger.Total>();
    public IReadOnlyDictionary<(int Year, int Month), TrafficLedger.Total> Months { get; private set; } = new Dictionary<(int, int), TrafficLedger.Total>();
    public TrafficLedger.Total Lifetime { get; private set; }
    private volatile Task _tail = Task.CompletedTask;
    private bool _recording, _clearing;
    private string? _adapter;
    private long _lastGpu, _lastSensors, _lastSample;
    private bool _storageFailed;

    // UI 线程按顺序入队，数据库和采样器只在工作线程串行访问。
    private Task<T> Enqueue<T>(Func<T> read)
    {
        var task = _tail.ContinueWith(_ => read(), CancellationToken.None,
            TaskContinuationOptions.None, TaskScheduler.Default);
        _tail = task;
        return task;
    }

    private static HashSet<string>? SelectAdapter(string? id) =>
        id == null ? null : new(StringComparer.OrdinalIgnoreCase) { id };

    private void Record(SystemSampler.Sample sample)
    {
        _ledger.Load();
        foreach (var item in sample.Transfers) _ledger.Add(sample.At.ToLocalTime(), item);
    }

    private void SwitchRecording(bool record)
    {
        if (_recording == record && string.Equals(_adapter, Options.TrafficAdapter, StringComparison.OrdinalIgnoreCase)) return;
        if (_recording)
        {
            var old = _sampler;
            var selection = SelectAdapter(_adapter);
            var interval = _timer.Interval;
            _ = Enqueue(() =>
            {
                lock (_ledger)
                {
                    if (_disposed) return false;
                    try { Record(old.Read(interval, true, false, false, selection)); }
                    catch (Exception ex) { _storageFailed = true; Log.Warn($"流量结算中断: {ex.Message}"); }
                    try { _ledger.Flush(); }
                    catch (Exception ex) { _storageFailed = true; Log.Warn($"流量保存失败: {ex.Message}"); }
                }
                return true;
            });
        }
        _recording = record;
        _adapter = Options.TrafficAdapter;
        _sampler = new();
    }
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
        Configure();
    }

    private int _island;
    private int Demand => IslandDemand.Combine(Options, _page, _island);

    internal void SetIslandDemand(int mask)
    {
        if (_disposed || _island == mask) return;
        int before = Demand;
        _island = mask;
        if (_clearing || before == Demand) return;
        // 只改调度，不重置采样器、GPU 计数器或流量起点。
        if (!_page && Demand == 0 && !Options.RecordTraffic)
        {
            _timer.Stop();
            Latest = null;
            return;
        }
        _timer.Interval = TimeSpan.FromSeconds(!_page && Demand == 0 ? 5 : 1);
        if (!_timer.IsRunning)
        {
            _timer.Start();
            Tick(_timer, null!);
        }
    }

    public void Apply() => Configure();

    private void Configure()
    {
        if (_disposed || _clearing) return;
        var record = Options.SystemMonitorEnabled && Options.RecordTraffic;
        SwitchRecording(record);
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
        if (!record) _sampler = new();
        Latest = null;
        Publish();
        if (!_page && !record && Demand == 0) return;
        _timer.Interval = TimeSpan.FromSeconds(!_page && Demand == 0 ? 5 : 1);
        _timer.Start();
        Tick(_timer, null!);
    }

    private async void Tick(DispatcherQueueTimer sender, object args)
    {
        if (_disposed || _clearing || !_timer.IsRunning) return;
        var now = Environment.TickCount64;
        bool expired = false;
        if (Cards.Count != 0 && !SystemSampler.Fresh(now, _lastGpu, 2000))
        {
            Cards = new();
            expired = true;
        }
        if (Sensors.Length != 0 && !SystemSampler.Fresh(now, _lastSensors, 5000))
        {
            Sensors = [];
            SensorStatus = Strings.Current.Get("S_947efd9c5e");
            expired = true;
        }
        if (Latest != null && !SystemSampler.Fresh(now, _lastSample, (long)_timer.Interval.TotalMilliseconds))
        {
            Latest = null;
            expired = true;
        }
        if (expired) Publish();
        if (_busy) return;
        var generation = _generation;
        var sampler = _sampler;
        var enabled = Options.SystemMonitorEnabled;
        var record = enabled && Options.RecordTraffic;
        var interval = _timer.Interval;
        if (enabled && Options.SensorsEnabled && (_page || (Demand & 960) != 0)
            && !_readingSensors && Environment.TickCount64 >= _nextSensors)
            ReadSensors(generation, _cancel.Token);
        if (enabled && (_page || (Demand & 16) != 0) &&
            !_readingGpu && Environment.TickCount64 >= _nextGpu) ReadGpu(_gpu, generation);
        var mask = Demand | (record ? 3 : 0);
        bool page = _page || (Demand & 32) != 0;
        var selected = enabled ? SelectAdapter(Options.TrafficAdapter) : null;
        _busy = true;
        try
        {
            var history = History;
            var months = Months;
            var lifetime = Lifetime;
            string coverage = Coverage;
            string warning = "";
            var sample = await Enqueue<SystemSampler.Sample?>(() =>
            {
                if (_disposed) return null;
                var value = enabled ? sampler.Read(interval,
                    (mask & 3) != 0, (mask & 4) != 0, (mask & 8) != 0, selected) : null;
                if (record || (page && File.Exists(Path.Combine(AppPaths.RootDir, "traffic.db"))))
                {
                    lock (_ledger)
                    {
                        if (_disposed) return value;
                        try
                        {
                            if (record && value != null) Record(value);
                            else _ledger.Load();
                            history = _ledger.Days();
                            months = _ledger.Months;
                            lifetime = _ledger.Lifetime;
                            if (_storageFailed) warning = Strings.Current.Get("S_a262c68a16");
                            _storageFailed = false;
                            coverage = _ledger.First == null ? "" : Strings.Current.Format("S_ecba3a51bf", _ledger.First?.ToLocalTime());
                            if (_ledger.LastGap is { } gap) coverage += Strings.Current.Format("S_3b1926490a", gap.ToLocalTime());
                            _ledger.Flush(false);
                            if (_ledger.Unsaved) warning = Strings.Current.Get("S_b01944f78e");
                        }
                        catch (Exception ex)
                        {
                            warning = Strings.Current.Get("S_9f5015ac33");
                            Log.InfoThrottled("traffic-store", ex.Message, TimeSpan.FromMinutes(1));
                        }
                    }
                }
                return value;
            });
            if (!_disposed && generation == _generation)
            {
                _lastSample = now;
                Latest = SystemSampler.Fresh(Environment.TickCount64, now, (long)interval.TotalMilliseconds) ? sample : null;
                Months = months;
                Lifetime = lifetime;
                History = history;
                Coverage = coverage;
                Warning = warning;
            }
        }
        catch (Exception ex)
        {
            if (_disposed || generation != _generation) return;
            Latest = null;
            Log.InfoThrottled("system-sample", ex.Message, TimeSpan.FromMinutes(1));
        }
        finally
        {
            if (generation == _generation && !enabled) _timer.Stop();
            _busy = false;
            if (generation != _generation && !_disposed && _timer.IsRunning) Tick(_timer, null!);
        }
        if (!_disposed && generation == _generation) Publish();
    }

    private async void ReadSensors(int generation, CancellationToken token)
    {
        _readingSensors = true;
        var started = Environment.TickCount64;
        _nextSensors = started + 5000;
        try
        {
            var local = Task.Run(() => SensorReader.ReadAsync(token), token);
            var driver = Options.NvidiaQuery ? Task.Run(() => SensorReader.NvidiaAsync(token), token) : Task.FromResult(Array.Empty<SensorReader.Reading>());
            SensorReader.Reading[] values;
            string missing = Strings.Current.Get("S_84c5014772");
            try { values = await local; }
            catch (Exception ex)
            {
                values = [];
                missing = ex is System.Text.Json.JsonException ? Strings.Current.Get("S_82b32979fa") : Strings.Current.Get("S_bc404161f4");
                if (!token.IsCancellationRequested)
                    Log.InfoThrottled("sensor-read", ex.Message, TimeSpan.FromMinutes(5));
            }
            var nvidia = await driver;
            values = SensorReader.Combine(values, nvidia);
            if (_disposed || generation != _generation || !SystemSampler.Fresh(Environment.TickCount64, started, 5000)) return;
            _lastSensors = started;
            Sensors = values;
            string source = string.Join(" + ", values.Select(v => v.Id.StartsWith("SMI/") ? "NVIDIA SMI" : "LibreHardwareMonitor").Distinct());
            SensorStatus = values.Length == 0 ? missing : Strings.Current.Format("S_0eb1c6f433", source, DateTime.Now);
            if (values.Length == 0) _nextSensors = Environment.TickCount64 + 30000;
        }
        catch (Exception)
        {
            if (_disposed || generation != _generation) return;
            Sensors = [];
            SensorStatus = Strings.Current.Get("S_6d492b39ca");
            _nextSensors = Environment.TickCount64 + 30000;
        }
        finally { _readingSensors = false; }
        Publish();
    }

    private async void ReadGpu(GpuMeter meter, int generation)
    {
        _readingGpu = true;
        var started = Environment.TickCount64;
        _nextGpu = started + 2000;
        try
        {
            var cards = await Task.Run(meter.Read);
            if (_disposed || generation != _generation) return;
            if (cards.Count > 0 && !cards.Keys.ToHashSet().SetEquals(Cards.Keys))
            {
                var adapters = await Task.Run(ResolveAdapters).WaitAsync(TimeSpan.FromSeconds(3));
                if (!_disposed && generation == _generation) Adapters = adapters;
            }
            if (!_disposed && generation == _generation)
            {
                _lastGpu = started;
                Cards = SystemSampler.Fresh(Environment.TickCount64, started, 2000) ? cards : new();
                Publish();
            }
        }
        catch (Exception ex)
        {
            Log.InfoThrottled("gpu-read", ex.Message, TimeSpan.FromMinutes(1));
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
        var text = string.Join("|", PillItems().Select(item => item.Text));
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

    internal TaskbarLayout.Metric[][] PillColumns(bool pair = true) =>
        TaskbarLayout.GroupMetrics(PillItems(), pair);

    private TaskbarLayout.Metric[] PillItems()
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
            items[32] = today;
        }
        if (Options.SensorsEnabled)
        {
            AddSensor(64, "CPU", false);
            AddSensor(128, "GPU", false);
            AddSensor(256, "CPU", true);
            AddSensor(512, "GPU", true);
        }
        return Options.OrderedMetrics().Select(i => 1 << i).Where(items.ContainsKey).Select(key => new TaskbarLayout.Metric(key, items[key])).ToArray();

        void AddSensor(int flag, string device, bool power)
        {
            if ((mask & flag) == 0) return;
            var matches = Sensors.Where(x => x.Device == device && x.Power == power).ToArray();
            items[flag] = device + " " + (matches.Length == 1 ? matches[0].Display : power ? "— W" : "— °C");
        }
    }

    public async Task ClearHistoryAsync()
    {
        if (_clearing || _disposed) return;
        _clearing = true;
        _timer.Stop();
        _generation++;
        try
        {
            await Enqueue(() =>
            {
                lock (_ledger)
                {
                    if (_disposed) return false;
                    _ledger.Clear();
                    _storageFailed = false;
                    return true;
                }
            });
            _sampler = new();
            History = new Dictionary<DateOnly, TrafficLedger.Total>();
            Months = new Dictionary<(int, int), TrafficLedger.Total>();
            Lifetime = default;
            Coverage = "";
            Warning = "";
        }
        finally { _clearing = false; Apply(); }
    }

    private int _closing;

    internal void FinishRecording()
    {
        if (Interlocked.Exchange(ref _closing, 1) != 0) return;
        try
        {
            if (!_tail.Wait(TimeSpan.FromMilliseconds(750))) Log.Warn("退出时仍有采样未完成");
        }
        catch (AggregateException ex) { Log.Warn(ex.GetBaseException().Message); }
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
