using System.Collections.Concurrent;
using VigilWatt.Core.Ble;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Compx;
using VigilWatt.Core.Power;
using VigilWatt.Core.Settings;
using VigilWatt.Core.Storage;
using VigilWatt.Core.Utils;
using VigilWatt.Core.XInput;

namespace VigilWatt.Core.Devices;

/// <summary>删除离线设备的结果（UI 按它决定提示文案）。</summary>
public enum DeviceRemoveResult
{
    Removed,
    NotFound,
    /// <summary>确认框开着时设备上线了：不能删，否则等于把在线设备藏起来。</summary>
    Online,
    SystemDevice,
    /// <summary>名单写不进 settings.json：状态一个都没动。</summary>
    SaveFailed,
}

/// <summary>
/// 功 能： 统一设备管理（中枢）：合并 BLE + 经典蓝牙 + 2.4G 插件状态，写历史、发变更事件；插件反射自动发现，接口认领经 DeviceClaimRegistry 防抢。
/// 2026/10/06 15:53:36 xliu
/// 详见 docs/project/architecture.md §1。
/// </summary>
public sealed class DeviceManager : IDisposable
{
    private readonly AppSettings _settings;
    private readonly HistoryStore _history;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _estimateFrom = new();
    private readonly BleBatteryWatcher _ble = new();
    private readonly BluetoothClassicWatcher _classic = new();
    private readonly SystemBatteryWatcher _system = new();
    private readonly XInputGamepadWatcher _xinput = new();
    private readonly List<IBatteryPlugin> _plugins;
    private readonly DeviceClaimRegistry _claims = new();
    private readonly ConcurrentDictionary<string, DeviceStatus> _devices = new();
    private readonly ConcurrentDictionary<string, RemainingTimeEstimateResult> _remainingTimeEstimates = new();
    /// <summary>估算缓存键 =（历史版本, 电量）。两者都没变就没有新信息，不必重扫 90 天（CR-79）。</summary>
    private readonly ConcurrentDictionary<string, (long Version, int Percent)> _estimateKeys = new();

    /// <summary>每台设备"是否已就低电量提醒过"。电量回到阈值之上（或充电）就复位，下次跌破再提醒一次；
    /// 设备条目被移除时也一并清掉（见 <see cref="ExpireTombstones"/> / <see cref="DropDevicesOf"/>，CR-23）。</summary>
    private readonly ConcurrentDictionary<string, bool> _lowBatteryNotified = new();
    private readonly DeviceSessionRegistry _sessions = new();
    /// <summary>由历史记录补出的离线占位条目（见 <see cref="RestoreOfflineTombstones"/>）；过期剔除时只能删这些，不能误删"在位但读不到"的真实设备。
    /// 用并发字典是因为删除设备在 UI 线程也会摘它，与轮询线程的增删并发。</summary>
    private readonly ConcurrentDictionary<string, byte> _tombstoneIds = new();
    private System.Threading.Timer? _pollTimer;
    private System.Threading.Timer? _sampleTimer;
    private System.Threading.Timer? _discoveryTimer;
    private System.Threading.Timer? _cleanupTimer;
    private readonly object _pollSync = new();
    /// <summary>所有 pass（整轮轮询 / 快速发现）串行执行——插件内部的字典不是线程安全的。</summary>
    private readonly SemaphoreSlim _passGate = new(1, 1);
    private Task _currentPoll = Task.CompletedTask;
    private Task _currentDiscovery = Task.CompletedTask;
    private Task _currentReconcile = Task.CompletedTask;
    /// <summary>首轮必须全量匹配：把启动前已插着的设备（含关闭期间新插的）登记进 RegisteredHidDevices；由主轮询消费。</summary>
    private int _fullMatchPending;
    /// <summary>整轮进行中又收到手动全量刷新请求：避免重复排队。</summary>
    private int _fullMatchQueued;
    /// <summary>上一次扫描的 HID 接口集合指纹：变化（插拔新设备）时临时全量匹配一轮，避免新设备被过滤挡住。</summary>
    private string? _lastHidSignature;

    /// <summary>单台设备状态有更新（含低电量提醒触发）。</summary>
    public event Action<DeviceStatus>? DeviceUpdated;

    /// <summary>设备列表可能增删（全量刷新 UI 用）。</summary>
    public event Action? DevicesChanged;

    /// <summary>低于阈值触发提醒（App 层弹 Toast/托盘变色）。</summary>
    public event Action<DeviceStatus>? LowBatteryDetected;

    /// <summary>已发现的插件（设置页动态生成开关用）。</summary>
    public IReadOnlyList<IBatteryPlugin> Plugins => _plugins;

    public DeviceManager(AppSettings settings, HistoryStore history)
    {
        _settings = settings;
        _history = history;
        _plugins = DiscoverPlugins();
        _ble.DeviceUpdated += d => Upsert(d);
        _classic.DeviceUpdated += Upsert;
        _system.DeviceUpdated += Upsert;
        _xinput.DeviceUpdated += Upsert;
        // 罗技等插件的 HID++ 自发通知（插拔电）不走 60 秒轮询，直接推送
        foreach (var p in _plugins)
            p.StatusPushed += Upsert;
    }

    /// <summary>反射发现 Core 程序集里的全部插件。新增品牌 = 加一个 IBatteryPlugin 实现类文件，无需改这里。</summary>
    internal static List<IBatteryPlugin> DiscoverPlugins()
    {
        var list = new List<IBatteryPlugin>();
        foreach (var type in typeof(IBatteryPlugin).Assembly.GetTypes())
        {
            if (type.IsAbstract || !typeof(IBatteryPlugin).IsAssignableFrom(type)) continue;
            var ctor = type.GetConstructor(Type.EmptyTypes);
            if (ctor == null)
            {
                Log.Warn($"插件 {type.Name} 缺少无参构造，已跳过");
                continue;
            }
            try
            {
                list.Add((IBatteryPlugin)ctor.Invoke(null));
            }
            catch (Exception ex)
            {
                Log.Error($"插件 {type.Name} 实例化失败", ex);
            }
        }
        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        Log.Info($"插件发现完成: {string.Join(", ", list.Select(p => p.Name))}");
        return list;
    }

    /// <summary>
    /// 对外可见的设备。忽略的在这里滤掉——设备页、托盘、贴片、小组件、统计页都读这个属性，一处生效。
    /// 之后按显示名做**展示去重**（<see cref="DeviceDisplayDeduplicator"/>）：
    /// 同一只设备的多个条目（换接法/换 USB 口 → Id 变）只显示一条。
    /// </summary>
    public IReadOnlyCollection<DeviceStatus> Devices => DeviceDisplayDeduplicator.Dedupe(
        _devices.Values
            .Where(d => !IsIgnored(d.Id))
            .OrderByDescending(d => d.IsOnline)
            .ThenBy(d => d.DisplayName)
            .ToList());

    /// <summary>忽略只影响显示与历史写入，不影响入库：条目留在 <c>_devices</c> 里，恢复后立刻可见。</summary>
    private bool IsIgnored(string id) => _settings.IgnoredDevices.ContainsKey(id);

    public DeviceStatus? Find(string id) => _devices.TryGetValue(id, out var d) ? d : null;

    /// <summary>查某 HID 接口当前被哪个插件认领。采集页据此区分「已适配」与「未适配」。</summary>
    public string? GetClaimOwner(string devicePath) => _claims.OwnerOf(devicePath);

    public RemainingTimeEstimateResult GetRemainingTimeEstimate(DeviceStatus device)
    {
        if (!_settings.RemainingTimeEstimateEnabled)
            return new(null, RemainingTimeUnavailableReason.Disabled);
        if (!device.IsOnline)
            return new(null, RemainingTimeUnavailableReason.Offline);
        if (device.Charging == ChargingState.Charging)
            return new(null, RemainingTimeUnavailableReason.Charging);
        if (device.Charging == ChargingState.Full || device.BatteryPercent >= 100)
            return new(null, RemainingTimeUnavailableReason.Full);
        if (!device.BatteryPercent.HasValue)
            return new(null, RemainingTimeUnavailableReason.MissingReading);
        if (device.BatteryPercent is <= 0 or > 100)
            return new(null, RemainingTimeUnavailableReason.InvalidReading);
        return _remainingTimeEstimates.TryGetValue(device.Id, out var result)
            ? result
            : new(null, RemainingTimeUnavailableReason.CollectingSamples);
    }

    public void RefreshPresentation()
    {
        foreach (var device in Devices) DeviceUpdated?.Invoke(device);
        DevicesChanged?.Invoke();
    }

    public void Start()
    {
        _ble.Start();
        _classic.Start();
        if (_settings.MonitorSystemBattery) _system.Start();
        if (_settings.MonitorXInputGamepads) _xinput.Start();
        RestoreOfflineTombstones();
        Interlocked.Exchange(ref _fullMatchPending, 1);
        StartTimers();
        Log.Info("DeviceManager 已启动");
    }

    /// <summary>离线占位（墓碑）保留时长。存在的理由（蓝牙设备消失时从没进过列表、总数恒等无信息量）见 docs/project/code-flow.md §5.1。</summary>
    private static readonly TimeSpan TombstoneWindow = TimeSpan.FromHours(24);

    /// <summary>把"最近 <see cref="TombstoneWindow"/> 内有历史、当前不在位"的设备补成离线条目；只在启动后跑一次。</summary>
    private void RestoreOfflineTombstones()
    {
        try
        {
            var cutoff = DateTimeOffset.Now - TombstoneWindow;
            int added = 0;
            foreach (var stat in _history.GetDeviceStats())
            {
                if (stat.Last < cutoff) continue;
                if (_devices.ContainsKey(stat.DeviceId)) continue;
                // 用户删掉/屏蔽的设备不要再从历史补回来（历史通常已随删除清掉，这里是纵深防御）
                if (_settings.BlockedDevices.ContainsKey(stat.DeviceId)) continue;
                if (_settings.DismissedDevices.ContainsKey(stat.DeviceId)) continue;
                // 忽略的设备同样不补：它本来就不该出现在列表里
                if (_settings.IgnoredDevices.ContainsKey(stat.DeviceId)) continue;

                // 用户主动关掉的品牌插件，不要靠历史记录把它"复活"成离线条目——
                // 那会让"关了开关却还显示"的老问题换个形式回来。
                var owner = OwnerOf(stat.DeviceId);
                if (owner.Length > 0 && !IsPluginEnabledByName(owner, defaultOn: true)) continue;

                // 本机电量同理：开关关着时，历史里的系统电量记录不该把它复活成离线占位。
                if (stat.DeviceId == SystemBatteryWatcher.DeviceId && !_settings.MonitorSystemBattery) continue;
                if (stat.DeviceId.StartsWith(XInputGamepadWatcher.IdPrefix, StringComparison.Ordinal) && !_settings.MonitorXInputGamepads) continue;

                // 2.4G 插件的设备 ID 带插件名前缀；离线占位优先复用插件声明的类型，不从品牌产品名猜。
                var pluginKind = _plugins
                    .FirstOrDefault(p => string.Equals(p.Name, owner, StringComparison.OrdinalIgnoreCase))?.Kind
                    ?? DeviceKind.Unknown;

                // 改名设备的墓碑用协议原名：历史库存的是改名后的名字，而墓碑不带 Usb/Reported 身份，
                // 没有原名就配不上产品图（docs/project/device-images.md §4）。
                var displayName = _settings.DeviceCustomizations.TryGetValue(stat.DeviceId, out var customization) &&
                                  !string.IsNullOrWhiteSpace(customization.OriginalName)
                    ? customization.OriginalName!
                    : stat.Name;

                Upsert(new DeviceStatus
                {
                    Id = stat.DeviceId,
                    Name = displayName,
                    Source = SourceFromId(stat.DeviceId),
                    Kind = stat.Kind != DeviceKind.Unknown ? stat.Kind
                        : pluginKind != DeviceKind.Unknown ? pluginKind
                        : DeviceKindGuesser.Guess(stat.Name),
                    Protocol = "历史记录",
                    BatteryPercent = null,   // 不拿历史值冒充当前电量
                    Charging = ChargingState.Unknown,
                    LastUpdated = stat.Last,
                    IsOnline = false,
                });
                _tombstoneIds.TryAdd(stat.DeviceId, 0);
                added++;
            }
            if (added > 0)
                Log.Info($"已补 {added} 台离线设备占位（最近 {TombstoneWindow.TotalHours:0} 小时内有历史、当前不在位）");
        }
        catch (Exception ex)
        {
            Log.Error("恢复离线设备占位失败", ex);
        }
    }

    private static DeviceSource SourceFromId(string id) => DeviceSourceInfo.FromId(id);

    /// <summary>剔除超期的离线占位。真实设备（哪怕离线）不在此列——它们由插件继续维护。</summary>
    private void ExpireTombstones()
    {
        if (_tombstoneIds.Count == 0) return;
        var cutoff = DateTimeOffset.Now - TombstoneWindow;
        var expired = new List<string>();
        foreach (var id in _tombstoneIds.Keys)
        {
            if (_devices.TryGetValue(id, out var d) && (d.IsOnline || d.LastUpdated > cutoff)) continue;
            expired.Add(id);
        }
        if (expired.Count == 0) return;

        foreach (var id in expired)
            DropEntry(id);
        Log.Info($"离线占位已过期移除 {expired.Count} 台");
        DevicesChanged?.Invoke();
    }

    private void StartTimers()
    {
        _pollTimer?.Dispose();
        _sampleTimer?.Dispose();
        _discoveryTimer?.Dispose();
        _cleanupTimer?.Dispose();   // 漏了它：每次 ApplySettings 都新建一个，旧的等 GC 终结前还会照跑
        // 首扫尽快跑（探测已是并行/短路，不再需要 2 秒缓冲）
        _pollTimer = new Timer(_ => _ = RequestPollAsync(), null,
            TimeSpan.FromMilliseconds(300), TimeSpan.FromMinutes(1));
        // 快速发现节拍：见 RequestDiscoveryAsync（设备一醒/开机就十几秒内进列表，而非苦等 60 秒主轮询）
        _discoveryTimer = new Timer(_ => _ = RequestDiscoveryAsync(), null,
            FastDiscoveryInterval, FastDiscoveryInterval);
        _sampleTimer = new Timer(_ => SafeSample(), null,
            TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(Math.Max(1, _settings.SampleIntervalMinutes)));
        // 历史保留定时执行：以前只在手动保存设置时清理，UI 文案写"自动清理"却是空话（CR-04）。
        // 启动后 30 秒首跑（避开启动高峰），之后每 6 小时一次。
        _cleanupTimer = new Timer(_ => CleanupHistoryNow(), null,
            TimeSpan.FromSeconds(30), TimeSpan.FromHours(6));
    }

    /// <summary>快速发现节拍。15 秒 = 雷柏心跳(3.04s)的约 5 倍（发现时延上界 ~15s）；迈从 ProbeCooldown 必须 &lt; 15s 才能每拍重探。</summary>
    private static readonly TimeSpan FastDiscoveryInterval = TimeSpan.FromSeconds(15);

    /// <summary>设置变化后调用（阈值/采样间隔/插件开关）。</summary>
    public void ApplySettings()
    {
        ApplySystemBatterySetting();
        ApplyXInputSetting();
        foreach (var plugin in _plugins)
            if (!IsPluginEnabled(plugin)) plugin.RevokeWrites();
        StartTimers();
        RefreshPresentation();
        // 立刻跑一轮：否则"关掉插件"要等最多 60 秒的下一个轮询才撤掉设备，
        // 期间列表/托盘仍显示着它，用户会以为开关没生效。新开插件也要全量匹配才能认领未登记的设备。
        _ = RequestPollAsync(fullMatch: true);
    }

    /// <summary>同步"监控本机电量"开关：关掉时不只是停止读取，还要撤掉设备条目（理由同 <see cref="DropDevicesOf"/>：留条目会带着旧电量继续显示）。</summary>
    private void ApplySystemBatterySetting()
    {
        if (_settings.MonitorSystemBattery)
        {
            _system.Start();
            return;
        }

        _system.Stop();
        if (_devices.TryRemove(SystemBatteryWatcher.DeviceId, out _))
        {
            _remainingTimeEstimates.TryRemove(SystemBatteryWatcher.DeviceId, out _);
            _estimateKeys.TryRemove(SystemBatteryWatcher.DeviceId, out _);
            _tombstoneIds.TryRemove(SystemBatteryWatcher.DeviceId, out _);
            _lowBatteryNotified.TryRemove(SystemBatteryWatcher.DeviceId, out _);
            Log.Info("已关闭本机电量监控，移除系统电量条目");
            DevicesChanged?.Invoke();
        }
    }

    /// <summary>同步"监控 XInput 手柄"开关：关掉时停止读取并撤下全部 <c>xinput:</c> 条目（理由同 <see cref="ApplySystemBatterySetting"/>）。</summary>
    private void ApplyXInputSetting()
    {
        if (_settings.MonitorXInputGamepads)
        {
            _xinput.Start();
            return;
        }

        _xinput.Stop();
        int dropped = 0;
        foreach (var id in _devices.Keys.Where(id => id.StartsWith(XInputGamepadWatcher.IdPrefix, StringComparison.Ordinal)).ToList())
        {
            DropEntry(id);
            dropped++;
        }
        if (dropped > 0)
        {
            Log.Info($"已关闭 XInput 手柄监控，移除 {dropped} 个条目");
            DevicesChanged?.Invoke();
        }
    }

    /// <summary>手动触发一轮立即轮询（UI 刷新按钮）。返回的 Task 在整轮结束后完成（含 BLE 异步补读）；已有轮次在跑时复用其 Task，不静默丢弃。
    /// <paramref name="fullMatch"/> = true 时忽略"只匹配已登记设备"过滤，扫描全部 HID 接口（刷新按钮 / 设置保存 / 解除屏蔽）。</summary>
    public Task RequestPollAsync(bool fullMatch = false)
    {
        lock (_pollSync)
        {
            if (!_currentPoll.IsCompleted)
            {
                if (!fullMatch) return _currentPoll;
                if (Interlocked.Exchange(ref _fullMatchQueued, 1) == 0)
                    _currentPoll = ChainFullPollAsync(_currentPoll);
                return _currentPoll;
            }
            _currentPoll = RunExclusiveAsync(() => PollOnceAsync(fullMatch));
            return _currentPoll;
        }
    }

    /// <summary>上一轮还在跑时手动点了刷新：等它收尾后立刻补一轮全量匹配，保证刷新按钮真的扫全部接口。</summary>
    private async Task ChainFullPollAsync(Task previous)
    {
        try { await previous.ConfigureAwait(false); }
        catch { /* 上一轮的异常已由内部兜底，这里只负责接上全量轮 */ }
        Interlocked.Exchange(ref _fullMatchQueued, 0);
        await RunExclusiveAsync(() => PollOnceAsync(fullMatch: true)).ConfigureAwait(false);
    }

    /// <summary>本轮是否全量匹配：显式请求或启动后首轮（把现有设备补登记）都算。</summary>
    private bool ConsumeFullMatch(bool requested)
    {
        if (requested)
        {
            Interlocked.Exchange(ref _fullMatchPending, 0);
            return true;
        }
        return Interlocked.Exchange(ref _fullMatchPending, 0) == 1;
    }

    /// <summary>HID 接口集合是否较上次扫描发生变化（插拔了新设备）。首轮返回 false，由启动全量匹配负责。</summary>
    private bool CheckHidSetChanged(IReadOnlyList<HidDeviceInfo> hidDevices)
    {
        var signature = HidDeviceScanner.SignatureOf(hidDevices);
        bool changed = _lastHidSignature != null &&
                       !string.Equals(_lastHidSignature, signature, StringComparison.Ordinal);
        _lastHidSignature = signature;
        return changed;
    }

    /// <summary>后台默认只把已登记的 VID:PID 交给插件；手动刷新 / 关闭过滤开关时才返回全量列表。</summary>
    private List<HidDeviceInfo> FilterForMatching(IReadOnlyList<HidDeviceInfo> all, bool fullMatch)
    {
        var list = all as List<HidDeviceInfo> ?? all.ToList();
        if (fullMatch || !_settings.OnlyMatchRegisteredDevices) return list;

        // 正在内存里跟踪的设备也算已登记：即使 settings.json 写失败也不能把它们滤掉而误判拔出
        foreach (var device in _devices.Values)
        {
            if (device.Usb is { IsValid: true } usb) RegisterHidDevice(usb, device.DisplayName);
        }

        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in _settings.RegisteredHidDevices.Keys) keys.Add(key);
        // 当前已被插件认领的接口永远保留：空接收器会话、尚未上报过状态的设备不能因过滤被误判拔出
        foreach (var info in list)
        {
            if (_claims.OwnerOf(info.DevicePath) != null)
                keys.Add(RegisteredHidFilter.KeyOf(info));
        }
        var knownPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in list)
        {
            if (_plugins.Any(plugin => IsPluginEnabled(plugin) && plugin.IsKnownMatchCandidate(info)))
                knownPaths.Add(info.DevicePath);
        }
        return RegisteredHidFilter.Filter(list, keys, knownPaths);
    }

    /// <summary>把设备认领的接口 VID:PID 记进 settings.json，供后台扫描只匹配已知设备。</summary>
    private void RegisterHidDevice(DeviceStatus device)
    {
        if (device.Usb is { IsValid: true } usb) RegisterHidDevice(usb, device.DisplayName);
    }

    private void RegisterHidDevice(UsbIdentity usb, string name)
    {
        string key = RegisteredHidFilter.KeyOf(usb.VendorId, usb.ProductId);
        if (_settings.RegisteredHidDevices.ContainsKey(key)) return;
        if (!_settings.RegisteredHidDevices.TryAdd(key,
                new RegisteredHidDevice { Name = name, RegisteredAt = DateTimeOffset.Now }))
            return;
        Log.Info($"已登记 HID 设备 {key}（{name}）");
        _settings.Save();
    }

    /// <summary>
    /// 快速发现：让两类插件跑一遍**只认领、不轮询电量**的发现探测（不碰 BLE / 经典蓝牙）：
    /// SupportsFastDiscovery = 纯被动零写入（雷柏）；SupportsDiscoveryProbe = 要写帧但由 ProbeCooldown 兜住（迈从）。
    /// 把这类设备的发现时延从 ~60s 压到 ~15s；主轮询在跑时直接返回它。详见 docs/project/code-flow.md §2.1。
    /// </summary>
    public Task RequestDiscoveryAsync()
    {
        lock (_pollSync)
        {
            if (!_currentPoll.IsCompleted) return _currentPoll;
            if (!_currentDiscovery.IsCompleted) return _currentDiscovery;
            _currentDiscovery = RunExclusiveAsync(() => DiscoverOnlyAsync(fullMatch: false));
            return _currentDiscovery;
        }
    }

    /// <summary>
    /// 插拔事件：对所有启用插件做一遍"消失检测"（零写入），拔出的设备立即下线。
    /// **只拆不认领**——插入交给 15 秒/60 秒节拍或主界面手动刷新（<see cref="RequestPollAsync"/> 会 Attach）。见 code-flow.md §2.3。
    /// </summary>
    public Task RequestReconcileAsync()
    {
        HidDeviceScanner.Invalidate(_lastInspected.Where(path => _claims.OwnerOf(path) != null));
        lock (_pollSync)
        {
            if (!_currentPoll.IsCompleted) return _currentPoll;   // 完整轮询本来就会拆
            if (!_currentReconcile.IsCompleted) return _currentReconcile;
            _currentReconcile = RunExclusiveAsync(ReconcileOnceAsync);
            return _currentReconcile;
        }
    }

    private Task ReconcileOnceAsync()
    {
        try
        {
            var scan = HidDeviceScanner.ScanEnumeration();
            ObserveFullEnumeration(scan);
            if (scan.IsComplete)
                ReconcileAllEnabled(scan.Devices);
        }
        catch (Exception ex)
        {
            Log.Error("插拔移除检测异常", ex);
        }
        return Task.CompletedTask;
    }

    /// <summary>对所有启用的插件跑一遍"消失检测"（零写入），返回是否有设备被拆。</summary>
    private bool ReconcileAllEnabled(IReadOnlyList<HidDeviceInfo> hidDevices)
    {
        CompxSharedIdentity.PruneHandoffs(hidDevices);
        bool changed = false;
        foreach (var plugin in _plugins)
        {
            if (!IsPluginEnabled(plugin) || _unverifiedOwners.Contains(plugin.Name)) continue;
            try
            {
                foreach (var d in plugin.ReconcileRemovals(hidDevices))
                {
                    Upsert(d);
                    changed = true;
                }
            }
            catch (Exception ex)
            {
                Log.Error($"插件 {plugin.Name} 移除检测失败", ex);
            }
        }
        return changed;
    }

    private volatile string[] _lastInspected = [];
    private readonly HashSet<string> _unverifiedOwners = new(StringComparer.OrdinalIgnoreCase);

    private void ObserveFullEnumeration(HidEnumeration scan)
    {
        _unverifiedOwners.Clear();
        if (scan.IsComplete)
        {
            _lastInspected = scan.Devices.Select(d => d.DevicePath).ToArray();
            var verified = scan.Devices.Select(d => d.DevicePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var path in scan.Paths)
                if (!verified.Contains(path) && _claims.OwnerOf(path) is { } owner)
                    _unverifiedOwners.Add(owner);
        }
        foreach (var plugin in _plugins)
        {
            if (!IsPluginEnabled(plugin)) continue;
            plugin.ObserveFullEnumeration(scan.Paths, scan.IsComplete);
        }
    }

    /// <summary>把一段 pass 放到线程池并**串行**执行（闸门保证同一时刻只有一段 pass 在动插件）；用 Task.Run 因调用方可能是 UI 线程而 HID 探测是阻塞 I/O。</summary>
    private Task RunExclusiveAsync(Func<Task> body) => Task.Run(async () =>
    {
        try
        {
            await _passGate.WaitAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return;   // 正在退出，不再执行
        }

        try
        {
            await body().ConfigureAwait(false);
        }
        finally
        {
            try { _passGate.Release(); } catch (ObjectDisposedException) { /* 退出时竞态，忽略 */ }
        }
    });

    private bool IsPluginEnabled(IBatteryPlugin plugin)
        => IsPluginEnabledByName(plugin.Name, defaultOn: false);

    private DeviceOwnershipSnapshot ResolveOwnership(IReadOnlyList<HidDeviceInfo> devices)
    {
        var enabled = _plugins
            .Where(IsPluginEnabled)
            .Select(plugin => plugin.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var candidates = devices
            .GroupBy(device => device.DevicePath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<DeviceOwnershipCandidate>)group
                    .SelectMany(device => _plugins
                        .OfType<BatteryPluginBase>()
                        .SelectMany(plugin => plugin.GetOwnershipCandidates(device)))
                    .ToList(),
                StringComparer.OrdinalIgnoreCase);
        var snapshot = DeviceOwnershipSnapshot.Resolve(
            devices, enabled, CompxSharedIdentity.RoutingSnapshot(), candidates);
        foreach (var decision in snapshot.Decisions)
        {
            if (decision.Outcome is DeviceOwnershipOutcome.Unknown or DeviceOwnershipOutcome.Unique) continue;
            Log.InfoThrottled($"ownership:{PluginUtils.StableHash(decision.DevicePath)}:{decision.Outcome}:{decision.RoutedPlugin}",
                $"设备归属裁决: {PluginUtils.StableHash(decision.DevicePath)} 结果={decision.Outcome} " +
                $"归属={decision.OwnerPlugin ?? "(未确认)"} 路由={decision.RoutedPlugin ?? "(无)"} " +
                $"原因={decision.Reason}",
                TimeSpan.FromMinutes(10));
        }
        return snapshot;
    }

    /// <summary>按插件名查开关（大小写不敏感）。<paramref name="defaultOn"/> = 没有该开关时的兜底：插件缺 = 关；蓝牙监视器（ble:/btc:）无开关必须放行，否则墓碑恢复会把蓝牙设备全挡掉。</summary>
    private bool IsPluginEnabledByName(string pluginName, bool defaultOn)
    {
        foreach (var kv in _settings.PluginEnabled)
            if (string.Equals(kv.Key, pluginName, StringComparison.OrdinalIgnoreCase)) return kv.Value;
        return defaultOn;
    }

    /// <summary>设备 Id 的归属前缀（<c>{插件名小写}:</c>），用来判断条目属于哪个插件，省一套归属账本。</summary>
    private string OwnerOf(string deviceId)
    {
        int i = deviceId.IndexOf(':');
        if (i <= 0) return "";
        var prefix = deviceId[..i];
        foreach (var plugin in _plugins.OfType<BatteryPluginBase>())
            if (string.Equals(plugin.LegacyIdPrefix, prefix, StringComparison.OrdinalIgnoreCase))
                return plugin.Name;
        return prefix;
    }

    /// <summary>插件被禁用后，把它此前认领的设备从列表里撤掉。`_devices` 从不移除条目、`Detach()` 又不上报状态，不显式撤就会带着旧电量继续显示（2026-10-06 用户复报）。</summary>
    private void DropDevicesOf(string pluginName)
    {
        var dropped = _devices.Keys
            .Where(id => string.Equals(OwnerOf(id), pluginName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (dropped.Count == 0) return;

        foreach (var id in dropped)
            DropEntry(id);
        Log.Info($"插件 {pluginName} 已禁用，移除其 {dropped.Count} 台设备");
        DevicesChanged?.Invoke();
    }

    /// <summary>把一台设备从内存各表里摘干净。不碰插件、不碰历史：设备物理上还在，插件要继续盯着它何时恢复。</summary>
    private void DropEntry(string id)
    {
        _devices.TryRemove(id, out _);
        _remainingTimeEstimates.TryRemove(id, out _);
        _estimateKeys.TryRemove(id, out _);
        _tombstoneIds.TryRemove(id, out _);
        _lowBatteryNotified.TryRemove(id, out _);
    }

    /// <summary>已屏蔽设备快照（「已屏蔽设备」列表用），按屏蔽时间倒序。</summary>
    public IReadOnlyList<(string Id, BlockedDevice Info)> BlockedDevices => _settings.BlockedDevices
        .OrderByDescending(kv => kv.Value.BlockedAt)
        .Select(kv => (kv.Key, kv.Value))
        .ToList();

    /// <summary>
    /// 删除一台离线设备：**名单先落盘再摘条目**，反过来会被插件那一轮重报插进空档；历史由调用方删（要 Task.Run）。
    /// <paramref name="block"/> = 永久移除（写黑名单，以后不再扫描）。见 docs/project/code-flow.md §5.2。
    /// </summary>
    public DeviceRemoveResult RemoveOfflineDevice(string id, bool block)
    {
        if (!_devices.TryGetValue(id, out var device)) return DeviceRemoveResult.NotFound;
        if (device.Source == DeviceSource.System) return DeviceRemoveResult.SystemDevice;
        if (device.IsOnline) return DeviceRemoveResult.Online;

        bool hadDismiss = _settings.DismissedDevices.TryGetValue(id, out long priorDismiss);
        _settings.BlockedDevices.TryGetValue(id, out var priorBlock);

        if (block)
        {
            _settings.BlockedDevices[id] = new BlockedDevice { Name = device.DisplayName, BlockedAt = DateTimeOffset.Now };
            _settings.DismissedDevices.TryRemove(id, out _);   // 黑名单优先，留着删除标记只会在解除屏蔽后继续挡
        }
        else
        {
            _settings.DismissedDevices[id] = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        }

        if (!_settings.Save())
        {
            // 名单没落盘就不能动状态：否则重启后设备回来，用户以为删掉了
            if (priorBlock == null) _settings.BlockedDevices.TryRemove(id, out _);
            else _settings.BlockedDevices[id] = priorBlock;
            if (hadDismiss) _settings.DismissedDevices[id] = priorDismiss;
            else _settings.DismissedDevices.TryRemove(id, out _);
            Log.Error($"删除设备失败：settings.json 写入失败 {device.DisplayName}");
            return DeviceRemoveResult.SaveFailed;
        }

        DropEntry(id);
        DevicesChanged?.Invoke();
        Log.Info(block
            ? $"已永久移除设备: {device.DisplayName} ({id})"
            : $"已删除离线设备: {device.DisplayName} ({id})");
        return DeviceRemoveResult.Removed;
    }

    /// <summary>解除屏蔽；设备在位时立刻排一轮轮询，让它尽快回到列表。</summary>
    public bool UnblockDevice(string id)
    {
        if (!_settings.BlockedDevices.TryRemove(id, out var removed)) return false;
        _settings.DismissedDevices.TryRemove(id, out _);
        if (!_settings.Save())
        {
            _settings.BlockedDevices[id] = removed;
            Log.Error($"解除屏蔽失败：settings.json 写入失败 {id}");
            return false;
        }
        Log.Info($"已解除屏蔽: {removed.Name} ({id})");
        _ = RequestPollAsync(fullMatch: true);
        return true;
    }

    /// <summary>已忽略设备快照（「已忽略设备」列表用），按忽略时间倒序。</summary>
    public IReadOnlyList<(string Id, IgnoredDevice Info)> IgnoredDevices => _settings.IgnoredDevices
        .OrderByDescending(kv => kv.Value.IgnoredAt)
        .Select(kv => (kv.Key, kv.Value))
        .ToList();

    /// <summary>忽略一台设备：在线也能用（直连电源的设备永远在线，删除那条路走不到）。
    /// 名单先落盘再发事件，写盘失败就回滚——否则内存里忽略了、重启又冒出来。</summary>
    public bool IgnoreDevice(string id)
    {
        if (!_devices.TryGetValue(id, out var device)) return false;
        _settings.IgnoredDevices[id] = new IgnoredDevice
        {
            Name = device.DisplayName,
            IgnoredAt = DateTimeOffset.Now,
        };
        if (!_settings.Save())
        {
            _settings.IgnoredDevices.TryRemove(id, out _);
            Log.Error($"忽略设备失败：settings.json 写入失败 {device.DisplayName}");
            return false;
        }
        Log.Info($"已忽略设备: {device.DisplayName} ({id})");
        DevicesChanged?.Invoke();
        return true;
    }

    /// <summary>恢复被忽略的设备。数据一直在 <c>_devices</c> 里，摘掉名单就立刻回到列表。</summary>
    public bool UnignoreDevice(string id)
    {
        if (!_settings.IgnoredDevices.TryRemove(id, out var removed)) return false;
        if (!_settings.Save())
        {
            _settings.IgnoredDevices[id] = removed;
            Log.Error($"恢复忽略失败：settings.json 写入失败 {id}");
            return false;
        }
        Log.Info($"已恢复设备: {removed.Name} ({id})");
        DevicesChanged?.Invoke();
        return true;
    }

    /// <summary>只认领、不读电量（见 RequestDiscoveryAsync）。各插件慢探测并行，Upsert 仍在本线程。</summary>
    private async Task DiscoverOnlyAsync(bool fullMatch)
    {
        try
        {
            var scan = HidDeviceScanner.ScanEnumeration();
            var hidDevices = scan.Devices;
            bool hidSetChanged = scan.IsComplete && CheckHidSetChanged(hidDevices);

            // 先对所有启用的插件做"消失检测"（零写入）。不进 15 秒节拍的插件（罗技/北通/AULA/GANSS）
            // 本来要等 60 秒主轮询才拆会话，拔掉后条目一直显示在线。
            ObserveFullEnumeration(scan);
            if (scan.IsComplete)
                ReconcileAllEnabled(hidDevices);

            // 启动首轮的全量匹配留给主轮询消费：发现节拍只认领快发现插件，不能把主轮询的补登记吃掉
            var matchDevices = FilterForMatching(hidDevices, fullMatch || hidSetChanged);
            var ownership = ResolveOwnership(matchDevices);
            // 接口集合变了（新插设备）：立刻让主轮询补一轮全量，非快发现插件才能认领到新设备
            if (hidSetChanged) _ = RequestPollAsync(fullMatch: true);

            var tasks = new List<Task<IReadOnlyList<DeviceStatus>>>();
            foreach (var plugin in _plugins)
            {
                // 零写入插件（雷柏）与"写入由 ProbeCooldown 兜住"的插件（迈从）都参与；
                // 其余会写帧的插件仍只吃 60 秒主轮询，避免成倍抬高写入频率。
                if (!plugin.SupportsFastDiscovery && !plugin.SupportsDiscoveryProbe) continue;
                if (!IsPluginEnabled(plugin)) continue;
                if (!scan.IsComplete || scan.Paths.Count == 0 || _unverifiedOwners.Contains(plugin.Name)) continue;
                tasks.Add(AttachSafeAsync(
                    plugin, ownership.ForPlugin(matchDevices, plugin.Name), "快速发现"));
            }

            while (tasks.Count > 0)
            {
                var ready = await Task.WhenAny(tasks).ConfigureAwait(false);
                tasks.Remove(ready);
                var claimed = await ready.ConfigureAwait(false);
                foreach (var d in claimed)
                    Upsert(d);
            }

            // XInput 手柄：开关机不产生设备变更广播（接收器一直在位），靠这条节拍发现断开/重连
            try { _xinput.Refresh(); }
            catch (Exception ex)
            {
                Log.Error("XInput 手柄刷新失败", ex);
            }

            // 认领之后再半开探活：刚重连的设备由上面的 Upsert 处理，这里只捞"还在停写退避里"的。
            // 闸门用 HasHalfOpenProbe（= 插件自己覆写了 BreakerProbeInterval），**不用上面那两个发现 flag**：
            // 那是"要不要 15 秒重探"的意愿，与"要不要在熔断期探活"是两件事——绑在一起会让只开一半的插件静默空转（CR-108）。
            foreach (var plugin in _plugins)
            {
                if (!plugin.HasHalfOpenProbe) continue;
                if (!IsPluginEnabled(plugin)) continue;
                try
                {
                    plugin.NudgeHalfOpen();
                }
                catch (Exception ex)
                {
                    Log.Error($"插件 {plugin.Name} 半开探活失败", ex);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("快速发现周期异常", ex);
        }
    }

    private async Task PollOnceAsync(bool fullMatch)
    {
        try
        {
            var scan = HidDeviceScanner.ScanEnumeration();
            var hidDevices = scan.Devices;
            bool hidSetChanged = scan.IsComplete && CheckHidSetChanged(hidDevices);

            // 消失检测用全量列表：过滤后的列表可能为空，不能把"没登记"误当成"全拔了"
            ObserveFullEnumeration(scan);
            if (scan.IsComplete)
                ReconcileAllEnabled(hidDevices);
            bool matchAll = ConsumeFullMatch(fullMatch) || hidSetChanged;
            var matchDevices = FilterForMatching(hidDevices, matchAll);
            var ownership = ResolveOwnership(matchDevices);

            var attachTasks = new List<Task<(IBatteryPlugin Plugin, IReadOnlyList<DeviceStatus> Claimed)>>();
            foreach (var plugin in _plugins)
            {
                bool enabled = IsPluginEnabled(plugin);
                try
                {
                    if (!enabled)
                    {
                        plugin.Detach();
                        _claims.ReleaseAll(plugin.Name);
                        DropDevicesOf(plugin.Name);
                        continue;
                    }
                    if (scan.IsComplete && scan.Paths.Count > 0 && !_unverifiedOwners.Contains(plugin.Name))
                        attachTasks.Add(AttachLabeledAsync(
                            plugin, ownership.ForPlugin(matchDevices, plugin.Name)));
                }
                catch (Exception ex)
                {
                    Log.Error($"插件 {plugin.Name} 轮询失败", ex);
                }
            }

            var attached = new List<IBatteryPlugin>();
            while (attachTasks.Count > 0)
            {
                var ready = await Task.WhenAny(attachTasks).ConfigureAwait(false);
                attachTasks.Remove(ready);
                var (plugin, claimed) = await ready.ConfigureAwait(false);
                if (!IsPluginEnabled(plugin)) continue;
                attached.Add(plugin);
                try
                {
                    foreach (var d in claimed) Upsert(d);
                }
                catch (Exception ex) { Log.Error($"插件 {plugin.Name} 发现发布失败", ex); }
            }
            foreach (var plugin in attached)
            {
                try
                {
                    if (!IsPluginEnabled(plugin)) continue;
                    foreach (var d in plugin.Poll())
                        Upsert(d);
                }
                catch (Exception ex)
                {
                    Log.Error($"插件 {plugin.Name} 轮询失败", ex);
                }
            }

            // 必须 await：以前 fire-and-forget 会让"刷新"在 BLE 侧还没跑完就返回
            await _ble.PollConnectedAsync();
            _classic.RefreshBattery();
            if (_settings.MonitorSystemBattery) _system.Refresh();
            _xinput.Refresh();
            DevicesChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Error("轮询周期异常", ex);
        }
    }

    private async Task<IReadOnlyList<DeviceStatus>> AttachSafeAsync(
        IBatteryPlugin plugin, IReadOnlyList<HidDeviceInfo> hidDevices, string label)
    {
        try
        {
            return await plugin.AttachAsync(hidDevices, _claims, reconcile: false).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Error($"插件 {plugin.Name} {label}失败", ex);
            return Array.Empty<DeviceStatus>();
        }
    }

    private async Task<(IBatteryPlugin Plugin, IReadOnlyList<DeviceStatus> Claimed)> AttachLabeledAsync(
        IBatteryPlugin plugin, IReadOnlyList<HidDeviceInfo> hidDevices)
    {
        var claimed = await AttachSafeAsync(plugin, hidDevices, "认领").ConfigureAwait(false);
        return (plugin, claimed);
    }

    /// <summary>立即按保留天数清理历史。设置保存后调用，也由 6 小时定时任务调用。</summary>
    public void CleanupHistoryNow()
    {
        try
        {
            var removed = _history.CleanupOlderThan(DateTimeOffset.Now.AddDays(-_settings.HistoryRetentionDays));
            // 定时任务大多数时候删 0 条，只有真删了才记一行，避免每 6 小时刷一条无信息量日志
            if (removed > 0) Log.Info($"历史清理完成，删除 {removed} 条");
        }
        catch (Exception ex)
        {
            Log.Error("历史清理失败", ex);
        }
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<DeviceStatus, SampleCursor> _samples = new();
    private sealed class SampleCursor
    {
        public (long Session, long Body, long Sample, ChargingState Charging, bool Online)? Last;
    }

    private void SaveSample(DeviceStatus live, DeviceStatus snapshot)
    {
        if (snapshot.SessionId == 0)
        {
            _history.Insert(DeviceCustomizationResolver.ApplyName(snapshot, _settings.DeviceCustomizations));
            return;
        }
        if (snapshot.BatterySample == 0 || snapshot.BatteryPercent == null) return;
        var cursor = _samples.GetValue(live, _ => new SampleCursor());
        lock (cursor)
        {
            if (!IsCurrent(live, snapshot)) return;
            var key = (snapshot.SessionId, snapshot.BodyGeneration, snapshot.BatterySample,
                snapshot.Charging, snapshot.IsOnline);
            if (cursor.Last == key) return;
            var point = snapshot.Clone();
            point.LastUpdated = cursor.Last is { } last && last.Session == key.SessionId &&
                last.Body == key.BodyGeneration && last.Sample == key.BatterySample
                ? DateTimeOffset.Now : snapshot.BatterySampleAt;
            _history.Insert(DeviceCustomizationResolver.ApplyName(point, _settings.DeviceCustomizations));
            cursor.Last = key;
        }
    }

    private bool IsCurrent(DeviceStatus live, DeviceStatus snapshot)
    {
        lock (live)
            return _devices.TryGetValue(snapshot.Id, out var current) && ReferenceEquals(current, live)
                && live.SessionId == snapshot.SessionId && live.BodyGeneration == snapshot.BodyGeneration
                && live.BatterySample == snapshot.BatterySample && live.Charging == snapshot.Charging
                && live.IsOnline == snapshot.IsOnline && !_settings.BlockedDevices.ContainsKey(snapshot.Id)
                && IsPluginEnabledByName(OwnerOf(snapshot.Id), defaultOn: snapshot.SessionId == 0);
    }

    private void SafeSample()
    {
        try
        {
            foreach (var d in _devices.Values)
            {
                DeviceStatus sample;
                lock (d) sample = d.Clone();
                if (sample.IsOnline && sample.BatteryPercent.HasValue && !IsIgnored(sample.Id))
                    SaveSample(d, sample);
                RefreshRemainingTimeEstimate(d, notify: true);
            }
            ExpireTombstones();
        }
        catch (Exception ex)
        {
            Log.Error("历史采样失败", ex);
        }
    }

    private void Upsert(DeviceStatus incoming)
    {
        string owner = OwnerOf(incoming.Id);
        if (owner.Length > 0 && !IsPluginEnabledByName(owner, defaultOn: true)) return;
        if (incoming.SessionId != 0 && !_sessions.Accept(incoming.Id, incoming.SessionId)) return;
        bool fromXInput = incoming.Id.StartsWith(XInputGamepadWatcher.IdPrefix, StringComparison.Ordinal);
        // XInput 条目只补 HID 插件认不到的手柄：同一 VID:PID 已被别的来源读着（如 G7 Pro CE 的 HID 配置通道），不重复占一行
        if (fromXInput && SharesUsbIdentityWithOther(incoming)) return;

        // 同一台设备的经典/LE 端点会各报一次（手机最明显），先收敛成一条再走后面的流程
        if (AbsorbDualChannel(ref incoming)) return;

        // 删除过的设备每轮都会被插件重新上报（接口还在位），黑名单与删除标记在这里一刀切。
        if (DeviceRemoval.ShouldDrop(_settings.BlockedDevices, _settings.DismissedDevices, incoming.Id, incoming.IsOnline))
            return;
        if (DeviceRemoval.ShouldClearDismissal(_settings.DismissedDevices, incoming.Id, incoming.IsOnline))
        {
            _settings.DismissedDevices.TryRemove(incoming.Id, out _);
            _settings.Save();
            Log.Info($"设备重新上线，已解除删除标记: {incoming.DisplayName}");
        }

        // 数据源（插件/watcher）会复用并原地改写同一个 DeviceStatus 实例。直接把它存进 _devices，
        // 后续再比较就变成"同一对象和自己比"，changed 恒为假（历史即写 / DeviceUpdated / 骤降保护全失效）。
        // 所以先快照 incoming 当"新值"，库里存的始终是独立副本当"旧值"——详见 docs/project/architecture.md §6。
        var snapshot = incoming.Clone();
        var status = _devices.GetOrAdd(incoming.Id, snapshot);
        bool isNew = ReferenceEquals(status, snapshot);

        int? previousPercent;
        bool changed, presentationChanged;
        // 旧任务可能在入口检查后被挂起，必须与同一设备的状态合并一起复核。
        lock (status)
        {
            if (!_sessions.Accept(snapshot.Id, snapshot.SessionId) || DeviceStatusMerger.IsStale(status, snapshot)) return;
            bool rebound = status.BodyGeneration != snapshot.BodyGeneration ||
                (status.Reported is { IsValid: true } old && snapshot.Reported is { IsValid: true } next &&
                 !old.SameDevice(next));
            if (rebound)
            {
                _lowBatteryNotified.TryRemove(status.Id, out _);
                _estimateKeys.TryRemove(status.Id, out _);
                _estimateFrom[status.Id] = DateTimeOffset.UtcNow;
            }
            previousPercent = isNew || rebound ? null : status.BatteryPercent;
            changed = isNew || DeviceChangeDetector.HasChanged(status, snapshot);
            presentationChanged = DeviceChangeDetector.HasPointerChanged(status, snapshot)
                || DeviceChangeDetector.HasConnectionChanged(status, snapshot)
                || DeviceStatusMerger.IdentityChanged(status, snapshot)
                || (snapshot.Kind != DeviceKind.Unknown && status.Kind != snapshot.Kind);
            DeviceStatusMerger.Apply(status, snapshot);
            snapshot = status.Clone();
        }
        if (!IsCurrent(status, snapshot)) return;
        // XInput 条目没有任何 HID 接口，不登记进 RegisteredHidDevices（那是 HID 后台扫描的白名单，登记了也永远匹配不到）
        if (!fromXInput)
        {
            RegisterHidDevice(snapshot);
            DropShadowedXInputEntries(snapshot);
        }
        if (isNew) DevicesChanged?.Invoke();

        // 占位条目一旦被真实来源接管（重新上线），就不再按占位规则过期剔除
        if (status.IsOnline) _tombstoneIds.TryRemove(status.Id, out _);

        // 忽略的设备照常入库（恢复要立刻回来），但不再产生新采样、不再提醒
        bool ignored = IsIgnored(status.Id);

        if (changed)
        {
            // 电量变化立即写一条历史（含从离线恢复）
            if (snapshot.BatteryPercent.HasValue && !ignored) SaveSample(status, snapshot);
            if (!IsCurrent(status, snapshot)) return;
            DeviceUpdated?.Invoke(snapshot);
        }
        else if (presentationChanged)
        {
            // 类型后解析出来（Unknown → Mouse）、或只有指针遥测/连接方式变了：换图标/刷新读数，但不写历史
            DeviceUpdated?.Invoke(snapshot);
        }

        if (!IsCurrent(status, snapshot)) return;
        if (!ignored) CheckLowBattery(snapshot, previousPercent);
        RefreshRemainingTimeEstimate(snapshot, notify: true);
    }

    private bool SharesUsbIdentityWithOther(DeviceStatus incoming)
    {
        if (incoming.Usb is not { IsValid: true } usb) return false;
        foreach (var d in _devices.Values)
        {
            if (d.Id == incoming.Id || d.Id.StartsWith(XInputGamepadWatcher.IdPrefix, StringComparison.Ordinal)) continue;
            if (d.Usb is { IsValid: true } other && other.VidPid == usb.VidPid) return true;
        }
        return false;
    }

    /// <summary>HID 插件认领了同一 VID:PID 的接口（先有 XInput 条目、后认领）：撤掉 XInput 那行，保留能读到精确电量的一侧。</summary>
    private bool DropShadowedXInputEntries(DeviceStatus hidDevice)
    {
        if (hidDevice.Usb is not { IsValid: true } usb) return false;
        bool dropped = false;
        foreach (var d in _devices.Values)
        {
            if (!d.Id.StartsWith(XInputGamepadWatcher.IdPrefix, StringComparison.Ordinal)) continue;
            if (d.Usb is not { IsValid: true } other || other.VidPid != usb.VidPid) continue;
            DropEntry(d.Id);
            Log.Info($"同一设备已由 {OwnerOf(hidDevice.Id)} 接管，移除 XInput 条目: {d.DisplayName}");
            dropped = true;
        }
        if (dropped) DevicesChanged?.Invoke();
        return dropped;
    }

    /// <summary>同一台设备的经典与 LE 端点会各报一次（手机最明显），按 MAC 收敛到经典那条；返回 true 表示本条已被吸收、不再入库。</summary>
    private bool AbsorbDualChannel(ref DeviceStatus incoming)
    {
        var mac = DualChannelId.Mac(incoming.Id);
        if (mac == null) return false;

        if (DualChannelId.IsBle(incoming.Id))
        {
            var owner = FindPeer(mac, classic: true);
            // 没有经典端点（BLE 鼠标/耳机），LE 就是唯一一条，正常入库
            if (owner == null) return false;
            // 经典条目已在列表里：LE 端点只贡献电量，不单独占一行
            if (!incoming.BatteryPercent.HasValue) return true;

            incoming = new DeviceStatus
            {
                Id = owner.Id,
                Name = owner.Name,
                Source = owner.Source,
                Kind = owner.Kind,
                Protocol = owner.Protocol,
                BatteryPercent = incoming.BatteryPercent,
                Charging = incoming.Charging,
                IsOnline = true,
                LastUpdated = incoming.LastUpdated,
            };
            return false;
        }

        // 经典端点优先：摘掉可能先一步入库的 LE 端点
        var ble = FindPeer(mac, classic: false);
        if (ble != null && _devices.TryRemove(ble.Id, out _))
        {
            _tombstoneIds.TryRemove(ble.Id, out _);
            _remainingTimeEstimates.TryRemove(ble.Id, out _);
            _estimateKeys.TryRemove(ble.Id, out _);
            _lowBatteryNotified.TryRemove(ble.Id, out _);
            Log.Info($"蓝牙双通道合并: {incoming.DisplayName}（丢弃 LE 端点）");
            DevicesChanged?.Invoke();
        }
        return false;
    }

    private DeviceStatus? FindPeer(string mac, bool classic)
    {
        foreach (var d in _devices.Values)
        {
            if (DualChannelId.IsClassic(d.Id) != classic) continue;
            if (DualChannelId.Mac(d.Id) == mac) return d;
        }
        return null;
    }

    private void RefreshRemainingTimeEstimate(DeviceStatus device, bool notify)
    {
        try
        {
            // 开关只管过显示，后台照样每台每分钟扫一遍 90 天历史；关掉就必须一次都不查（CR-79）
            if (!_settings.RemainingTimeEstimateEnabled)
            {
                _estimateKeys.TryRemove(device.Id, out _);   // 重新打开时立刻重算，不留旧值
                return;
            }

            // 先判后查：墓碑与无读数设备查了也是 MissingReading
            if (device.BatteryPercent is not { } percent)
            {
                _estimateKeys.TryRemove(device.Id, out _);
                PublishEstimate(device, new(null, RemainingTimeUnavailableReason.MissingReading), notify);
                return;
            }

            var key = (_history.VersionOf(device.Id), percent);
            if (_estimateKeys.TryGetValue(device.Id, out var priorKey) && priorKey == key) return;
            _estimateKeys[device.Id] = key;

            var now = DateTimeOffset.UtcNow;
            var start = now - RemainingTimeEstimator.Window;
            if (_estimateFrom.TryGetValue(device.Id, out var boundary) && boundary > start) start = boundary;
            var scan = _history.ScanDischarge(device.Id, start, now);
            PublishEstimate(device, RemainingTimeEstimator.Evaluate(scan, percent), notify);
        }
        catch (Exception ex)
        {
            Log.Error($"剩余时间估算失败: {device.DisplayName}", ex);
            PublishEstimate(device, new(null, RemainingTimeUnavailableReason.InvalidHistory), notify);
        }
    }

    /// <summary>写入估算结果；结果变了才通知 UI（同一轮 N 台设备各发一次会把界面刷爆）。</summary>
    private void PublishEstimate(DeviceStatus device, RemainingTimeEstimateResult result, bool notify)
    {
        bool changed = !_remainingTimeEstimates.TryGetValue(device.Id, out var prior) || prior != result;
        _remainingTimeEstimates[device.Id] = result;
        if (notify && changed) DeviceUpdated?.Invoke(device);
    }

    /// <summary>低电量提醒的骤降保护阈值（百分点）：降幅超过它先暂缓提醒，等下次读数确认。</summary>
    private const int ImplausibleDropPoints = 20;

    private void CheckLowBattery(DeviceStatus status, int? previousPercent)
    {
        int threshold = _settings.LowBatteryThreshold;
        if (threshold <= 0)
        {
            // 关掉提醒时复位，重新开启后第一条低电量读数就能正常提醒
            _lowBatteryNotified.TryRemove(status.Id, out _);
            return;
        }
        if (!status.IsOnline) return;
        if (status.BatteryPercent is not { } percent) return;

        // 回到阈值之上（或充电/满电）→ 复位"已提醒"标记，下次跌破再提醒一次。
        // 旧实现记的是"精确百分比且永不复位"，导致 20% 提醒后 19% 又提醒（逐 1% 刷屏），
        // 而充满到 100% 再放电到 20% 反而不提醒（CR-15）。
        if (percent > threshold || DeviceStatusFormatter.IsChargingOrFull(status.Charging))
        {
            _lowBatteryNotified.TryRemove(status.Id, out _);
            return;
        }

        // 骤降保护：键盘休眠/关机瞬间的伪读数（1%/0%）会让电量瞬间"掉"到阈值以下。
        // 真掉电不可能一次掉 20 个点，所以这种降幅先不提醒，等下次读数确认。
        if (DeviceChangeDetector.IsImplausibleDrop(previousPercent, percent, ImplausibleDropPoints))
        {
            Log.Warn($"低电量提醒暂缓: {status.DisplayName} {previousPercent}%→{percent}% 降幅异常，等下次读数确认");
            return;
        }

        // 跨过阈值只提醒一次（TryAdd 兼任"未提醒过"的判定，天然幂等）
        if (_lowBatteryNotified.TryAdd(status.Id, true))
        {
            LowBatteryDetected?.Invoke(status);
            Log.Info($"低电量提醒: {status.DisplayName} {percent}%");
        }
    }

    public void Dispose()
    {
        _pollTimer?.Dispose();
        _sampleTimer?.Dispose();
        _discoveryTimer?.Dispose();
        _cleanupTimer?.Dispose();
        foreach (var p in _plugins)
        {
            p.StatusPushed -= Upsert;
            p.Detach();
        }
        _ble.Dispose();
        _classic.Dispose();
        _system.Dispose();
        _xinput.Dispose();
        _passGate.Dispose();
    }
}
