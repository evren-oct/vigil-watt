using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.XInput;

/// <summary>XInput 读数 → 电量/充电/链路的纯映射，便于单测。</summary>
internal static class XInputBatteryMap
{
    /// <summary>
    /// 四档 → 代表百分比。XInput 不给百分比（GameInput 才给，但第三方 XGIP 设备在本机 <c>EnableOemDeviceSupport</c> 返回 E_NOTIMPL），
    /// 所以只能取档位代表值：满=100（设备自报"满"）、中=60、低=30、空=10。插线时 XInput 恒报 WIRED/FULL，不代表电池满，按未知处理。
    /// </summary>
    internal static int? PercentOf(in XInputBatteryInformation battery)
    {
        if (battery.BatteryType == XInputBatteryType.Wired) return null;
        return battery.BatteryLevel switch
        {
            XInputBatteryLevel.Full => 100,
            XInputBatteryLevel.Medium => 60,
            XInputBatteryLevel.Low => 30,
            XInputBatteryLevel.Empty => 10,
            _ => null,
        };
    }

    /// <summary>XInput 没有充电标志：靠电池供电就是放电中，其余（插线 / 档位未知）不猜。</summary>
    internal static ChargingState ChargingOf(in XInputBatteryInformation battery)
        => PercentOf(battery).HasValue ? ChargingState.Discharging : ChargingState.Unknown;

    /// <summary>
    /// 链路：XInput 的 WIRELESS 能力位是驱动自报的事实，无线时再按设备节点的总线区分——USB 接收器推断为 2.4G（来源 Inferred），
    /// 蓝牙节点即蓝牙，总线不明不猜。"无线"的判据取两路的并集：XInput 的 WIRELESS 能力位，或电池类型不是 WIRED
    /// （插线设备恒报 WIRED；报出电池档位就是在靠电池供电）。第三方的 XGIP 接收器不一定把能力位报全，电池这一路更稳。
    /// </summary>
    internal static TelemetryValue<ConnectionKind> ConnectionOf(XInputCaps caps, XInputBus bus, in XInputBatteryInformation battery)
    {
        bool wireless = caps.Wireless || battery.BatteryType is not (XInputBatteryType.Wired or XInputBatteryType.Disconnected);
        if (!wireless)
            return TelemetryValue<ConnectionKind>.Reported(ConnectionKind.Wired, DateTimeOffset.Now);
        return bus switch
        {
            XInputBus.Bluetooth => TelemetryValue<ConnectionKind>.Reported(ConnectionKind.Bluetooth, DateTimeOffset.Now),
            XInputBus.Usb => TelemetryValue<ConnectionKind>.Inferred(ConnectionKind.Wireless24G, DateTimeOffset.Now),
            _ => TelemetryValue<ConnectionKind>.Unknown,
        };
    }

    /// <summary>只比值与来源：观测时刻每次刷新都会变，不算"链路变了"。</summary>
    internal static bool SameConnection(TelemetryValue<ConnectionKind> left, TelemetryValue<ConnectionKind> right)
        => left.HasValue == right.HasValue && left.Value == right.Value && left.Source == right.Source;

    /// <summary>
    /// 槽位 ↔ 设备节点配对。XInput 不给 VID/PID，只有"两边数量相等"时才按顺序（槽位升序 ↔ 实例 ID 升序）一一对应；
    /// 数量不等（虚拟手柄、驱动未识别的设备）一律视为身份未知，返回等长 null 数组。返回数组与入参 <paramref name="readings"/> 下标对齐。
    /// </summary>
    internal static XInputDeviceNode?[] Pair(IReadOnlyList<XInputReading> readings, IReadOnlyList<XInputDeviceNode> nodes)
    {
        var paired = new XInputDeviceNode?[readings.Count];
        if (readings.Count == 0 || readings.Count != nodes.Count) return paired;
        var order = Enumerable.Range(0, readings.Count).OrderBy(i => readings[i].Slot).ToArray();
        for (int k = 0; k < order.Length; k++) paired[order[k]] = nodes[k];
        return paired;
    }
}

/// <summary>
/// 功 能： XInput 手柄监视器——给"整台设备是 Xbox 协议复合设备、没有任何 HID 接口"的手柄（盖世小鸡 G7 Pro 的 XGIP 接收器等）供电量与链路。
/// 2026/12/31 xliu
/// 仿 <see cref="Power.SystemBatteryWatcher"/> 的事件式数据源（不实现 <see cref="Plugins.IBatteryPlugin"/>——无接口可认领），由
/// <see cref="Devices.DeviceManager"/> 直接订阅。只读：XInputGetState / XInputGetBatteryInformation / XInputGetCapabilities，不发任何报告。
/// 身份靠 PnP 设备节点补齐（<see cref="XInputDeviceNodes"/>），只有能一一配对的槽位才进列表。
/// </summary>
public sealed class XInputGamepadWatcher : IDisposable
{
    /// <summary>设备 Id 前缀；<see cref="Models.DeviceSourceInfo.FromId"/> 对它落到 Hid24G（接入栈）。</summary>
    public const string IdPrefix = "xinput:";

    /// <summary>协议描述：电量只有四档，排错与详情页都要说清楚。</summary>
    public const string Protocol = "XInput 四档电量（满/中/低/空）";

    private const uint SlotCount = 4;

    private readonly IXInputBackend _backend;
    private readonly Func<IReadOnlyList<XInputDeviceNode>> _nodes;
    private readonly object _sync = new();
    private readonly Dictionary<string, DeviceStatus> _devices = new(StringComparer.Ordinal);
    private readonly Dictionary<string, uint> _slots = new(StringComparer.Ordinal);
    private bool _started;

    /// <summary>状态有实质变化时推送（新增/上线/电量变/链路变/断开）。</summary>
    public event Action<DeviceStatus>? DeviceUpdated;

    public XInputGamepadWatcher() : this(new NativeXInputBackend(), XInputDeviceNodes.Read) { }

    internal XInputGamepadWatcher(IXInputBackend backend, Func<IReadOnlyList<XInputDeviceNode>> nodes)
    {
        _backend = backend;
        _nodes = nodes;
    }

    internal static string IdFor(XInputDeviceNode node) => IdPrefix + node.Key;

    public void Start()
    {
        lock (_sync)
        {
            if (_started) return;
            _started = true;
        }
        Log.Info(_backend.IsAvailable ? "XInput 手柄监视器已启动" : "XInput 手柄监视器已启动（本机无 xinput1_4 / xinput1_3，不读取）");
    }

    /// <summary>停止监控并撤下全部条目（用户关掉开关时调用）。</summary>
    public void Stop()
    {
        List<DeviceStatus> dropped;
        lock (_sync)
        {
            _started = false;
            dropped = _devices.Values.ToList();
            _devices.Clear();
            _slots.Clear();
        }
        foreach (var status in dropped)
        {
            status.IsOnline = false;
            status.LastUpdated = DateTimeOffset.Now;
            DeviceUpdated?.Invoke(status);
        }
        Log.Info("XInput 手柄监视器已停止");
    }

    /// <summary>读一轮并推送变化（15 秒发现节拍与 60 秒轮询尾部都调；未启动时零开销）。</summary>
    public void Refresh()
    {
        lock (_sync)
        {
            if (!_started) return;
        }

        var readings = new List<XInputReading>();
        for (uint slot = 0; slot < SlotCount; slot++)
            if (_backend.TryGetGamepad(slot, out var reading)) readings.Add(reading);

        IReadOnlyList<XInputDeviceNode> nodes;
        try
        {
            nodes = readings.Count == 0 ? [] : _nodes();
        }
        catch (Exception ex)
        {
            Log.Debug($"XInput 设备节点枚举失败: {ex.Message}");
            nodes = [];
        }

        var paired = XInputBatteryMap.Pair(readings, nodes);

        List<DeviceStatus>? disconnected = null;
        lock (_sync)
        {
            // Stop 可能发生在读 XInput 期间：之后再推任何状态都会把条目加回来
            if (!_started) return;
            var present = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < readings.Count; i++)
            {
                if (paired[i] is not { } node)
                {
                    Log.Once(LogLevel.Debug, $"xinput-unpaired:{readings[i].Slot}",
                        $"XInput 槽位 {readings[i].Slot} 已连接但无法与设备节点配对（读数 {readings.Count} 个 / 节点 {nodes.Count} 个），未显示");
                    continue;
                }
                present.Add(node.Key);
                Apply(readings[i], node);
            }

            foreach (var key in _devices.Keys.Where(k => !present.Contains(k)).ToArray())
            {
                var gone = _devices[key];
                _slots.Remove(key);
                _devices.Remove(key);
                gone.IsOnline = false;
                gone.LastUpdated = DateTimeOffset.Now;
                Log.Info($"XInput 手柄已断开: {gone.DisplayName}");
                (disconnected ??= []).Add(gone);
            }
        }
        if (disconnected is null) return;
        foreach (var status in disconnected) DeviceUpdated?.Invoke(status);
    }

    private void Apply(XInputReading reading, XInputDeviceNode node)
    {
        bool isNew = false;
        if (!_devices.TryGetValue(node.Key, out var status))
        {
            isNew = true;
            status = new DeviceStatus
            {
                Id = IdFor(node),
                Name = node.DisplayName,
                Source = DeviceSource.Hid24G,
                Kind = DeviceKind.Gamepad,
                Protocol = Protocol,
                Usb = new UsbIdentity(node.VendorId, node.ProductId, node.SerialNumber),
                IsOnline = false,
            };
            _devices[node.Key] = status;
        }
        _slots[node.Key] = reading.Slot;

        int? percent = XInputBatteryMap.PercentOf(reading.Battery);
        var charging = XInputBatteryMap.ChargingOf(reading.Battery);
        var connection = XInputBatteryMap.ConnectionOf(reading.Caps, node.Bus, reading.Battery);
        bool cameOnline = !status.IsOnline;
        bool changed = isNew || cameOnline
                       || (percent.HasValue && status.BatteryPercent != percent)
                       || status.Charging != charging
                       || !XInputBatteryMap.SameConnection(status.Connection, connection);
        // 插线时 percent 为 null：保留上一次读数（与系统电量监视器同款），不用 null 抹掉已知值
        if (percent.HasValue) status.BatteryPercent = percent;
        status.Charging = charging;
        if (!XInputBatteryMap.SameConnection(status.Connection, connection)) status.Connection = connection;
        status.IsOnline = true;
        status.LastUpdated = DateTimeOffset.Now;

        if (!changed) return;
        if (isNew || cameOnline)
            Log.Info($"XInput 手柄已接入: {status.DisplayName} 槽位 {reading.Slot} 电量≈{status.BatteryPercent?.ToString() ?? "--"}%" +
                     $" 链路={status.Connection.Value?.ToString() ?? "未知"}（{node.VendorId:X4}:{node.ProductId:X4}，{(status.Connection.Value == ConnectionKind.Wired ? "有线" : "无线")}）");
        DeviceUpdated?.Invoke(status);
    }

    /// <summary>当前条目快照（测试/诊断用）。</summary>
    public IReadOnlyCollection<DeviceStatus> Current
    {
        get
        {
            lock (_sync) return _devices.Values.Select(d => d.Clone()).ToList();
        }
    }

    public void Dispose() => Stop();
}
