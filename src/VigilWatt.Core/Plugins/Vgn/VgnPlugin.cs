using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Vgn;

/// <summary>
/// 功 能：VGN 电量遥测，目录身份本身无权发送。
/// 2026/10/19 新增，详见 docs/hardware/brands/vgn.md。
/// </summary>
public sealed class VgnPlugin : BatteryPluginBase
{
    /// <summary>插件开关的键（插件开关即写入授权）。</summary>
    private const string SettingsKey = "Vgn";

    private const string ProtocolV98Pro = "vgn-v98pro-1a";

    /// <summary>V98 Pro 键盘的接收器（`320F:5088`，与蜻蜓不同号段、协议无关）。</summary>
    public const ushort V98Vid = 0x320F;
    public const ushort V98DonglePid = 0x5088;

    public override string Name => SettingsKey;
    public override string DisplayName => "VGN";
    public override string DisplayNameEn => "VGN";

    /// <summary>一个插件管鼠标与键盘及耳机：具体图标由 <see cref="ResolveKind"/> 按协议给。</summary>
    public override DeviceKind Kind => DeviceKind.Unknown;

    protected override DeviceKind ResolveKind(string protocol)
        => protocol == ProtocolV98Pro ? DeviceKind.Keyboard : VgnRoutes.Kind(protocol);

    protected override bool ShouldListen(TrackedDevice device)
        => VgnRoutes.Resolve(device.Handle.Info)?.Listen != null;

    protected override bool FeatureOnly(HidDeviceInfo info) => VgnRoutes.Resolve(info)?.Feature == true;

    protected override HidDeviceHandle OpenDevice(HidDeviceInfo info)
        => VgnRoutes.Resolve(info)?.Listen != null ? info.OpenRead() : info.Open();

    protected override (int? Percent, ChargingState Charging, bool Offline)? TryParsePassiveInput(
        TrackedDevice dev, byte[] input)
    {
        var route = VgnRoutes.Resolve(dev.Handle.Info);
        if (route?.Listen == null || route.Protocol != dev.Protocol) return null;
        var value = VgnReadback.DecodeInput(route, input, dev.Handle.Info.InputReportLength);
        return value is { } reading ? (reading.Percent, reading.Charging, false) : null;
    }

    // 休眠、无应答、授权撤销均不能证明设备离线。接口拔除由设备管理器处理。
    protected override OfflinePolicy Offline { get; } = new()
    {
        Silence = TimeSpan.Zero,
        CountPollFailures = false,
    };

    /// <summary>探测会写 1 帧。冷却 20 秒，睡着时不会被 15 秒发现节拍反复戳。</summary>
    protected override TimeSpan ProbeCooldown => TimeSpan.FromSeconds(20);

    /// <summary>参与 15 秒快速发现：插上 dongle 后不必等满 60 秒才出现。</summary>
    public override bool SupportsDiscoveryProbe => true;

    private static readonly CapabilitySet BatteryCapability = CapabilitySet.Create(
        new Dictionary<DeviceCapability, CapabilityState> { [DeviceCapability.BatteryRead] = CapabilityState.Supported });

    protected override CapabilitySet CapabilitiesOf(HidDeviceInfo info)
        => VgnRoutes.Resolve(info)?.Enabled == true ? BatteryCapability : CapabilitySet.Empty;

    public override bool IsKnownMatchCandidate(HidDeviceInfo info)
        => VgnRoutes.Resolve(info)?.Listen != null && IsCandidate(info);

    protected override bool IsCandidate(HidDeviceInfo info) => ProtocolFor(info) != null;

    protected override bool CanReuseRoute(HidDeviceInfo opened, HidDeviceInfo current)
        => opened.VendorId == current.VendorId && opened.ProductId == current.ProductId
           && opened.SerialNumber == current.SerialNumber && opened.Product == current.Product && opened.OutputReportId == current.OutputReportId
           && opened.Version == current.Version && ProtocolFor(opened) == ProtocolFor(current);

    internal override bool AllowsRequest(HidDeviceInfo info, ActiveOperation operation, HidRequest r)
    {
        if (operation != ActiveOperation.BatteryRead) return false;
        if (VgnRoutes.Resolve(info) is { Enabled: true } route)
        {
            var frame = VgnRoutes.Request(route);
            return route.Feature ? r.Length == frame.Length && r.IsFeature(0, frame[1..]) : r.IsOutput(frame);
        }
        if (IsV98ProInterface(info)) return r.IsOutput(VgnV98ProCodec.BuildQueryReport(info.OutputReportLength));
        if (VgnMouseCatalog.Active(info) is not { } mouse) return false;
        if (mouse.Family == VgnMouseCatalog.Y2) return r.IsOutput(VgnY2Codec.BuildCommand(VgnY2Codec.CmdBatteryLevel));
        return mouse.Family == VgnMouseCatalog.Kc2 &&
            (r.Id == VgnCodec.ReportId || (r.Id == VgnCodec.ReportIdAlt && mouse.Query != "turboPlus")) &&
            r.IsOutput(VgnCodec.BuildConfigRequest(r.Id));
    }

    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => operation == ActiveOperation.BatteryRead && CanQuery(info);

    internal static bool CanQuery(HidDeviceInfo info)
        => IsV98ProInterface(info) || VgnMouseCatalog.Active(info) != null || VgnRoutes.Resolve(info)?.Enabled == true;

    internal bool IsCandidateForTest(HidDeviceInfo info) => IsCandidate(info);

    // 七种键盘共用同一接收器，无法确认产品时不沿用旧查询。
    private static bool IsV98ProInterface(HidDeviceInfo info)
        => info.VendorId == V98Vid && info.ProductId == V98DonglePid
           && VgnRoutes.Find(info.VendorId, info.ProductId) is { Legacy: ProtocolV98Pro } row
           && info.UsagePage == row.Page && info.Usage == row.Usage && VgnRoutes.MatchesPath(row, info.DevicePath)
           && VgnRoutes.ForInput("ws", info.InputReportLength) != null
           && info.OutputReportLength == info.InputReportLength && info.OutputReportId == VgnV98ProCodec.ReportId
           && VgnRoutes.Display(info).Equals(row.Product, StringComparison.OrdinalIgnoreCase);

    /// <summary>仅对已有配对证据的接口按序列号去重。</summary>
    protected override IReadOnlyCollection<string> SkipPathsForThisPass(
        IReadOnlyList<HidDeviceInfo> availableDevices)
    {
        var refs = availableDevices
            .Select(d => new VgnInterfaceRef(d.DevicePath, d.VendorId, d.ProductId, d.Product, d.SerialNumber))
            .ToList();
        return VgnDevicePairing.WirelessPathsToSkip(refs);
    }

    internal static string? ProtocolFor(HidDeviceInfo info)
        => IsV98ProInterface(info) ? ProtocolV98Pro : VgnMouseCatalog.Active(info)?.Family ?? VgnRoutes.Resolve(info)?.Protocol;

    protected override string BuildDisplayName(HidDeviceInfo info)
    {
        if (IsV98ProInterface(info) || VgnRoutes.Resolve(info) != null) return VgnRoutes.Display(info);

        if (VgnMouseCatalog.Active(info) is { Query: "turboPlus" } mouse) return "VGN " + mouse.Model;
        var product = info.Product;
        if (string.IsNullOrWhiteSpace(product)) return "VGN 鼠标";

        const string separator = "|";
        int idx = product.IndexOf(separator, StringComparison.Ordinal);
        return idx >= 0 && idx + 1 < product.Length
            ? product[(idx + 1)..].Trim()
            : product.Trim();
    }

    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
    {
        if (CanQuery(handle.Info) && !IsWritesEnabled(SettingsKey))
        {
            Log.Once(LogLevel.Info, $"{PluginUtils.StableHash(handle.Info.DevicePath)}|vgn-no-permit",
                $"VGN: 未开启写入许可，跳过主动查询: {PluginUtils.StableHash(handle.Info.DevicePath)}");
            return null;
        }
        Log.ResetOnce($"{PluginUtils.StableHash(handle.Info.DevicePath)}|vgn-no-permit");

        var protocol = ProtocolFor(handle.Info);
        if (protocol is null) return null;
        var reading = QueryProtocol(handle, protocol);
        if (reading == null)
        {
            Log.Debug($"VGN 探测无应答: {PluginUtils.StableHash(handle.Info.DevicePath)}");
            return null;
        }

        Log.Info($"VGN 探测成功: 电量={reading.Value.Percent} 充电={reading.Value.Charging}");
        return (protocol, reading.Value.Percent, reading.Value.Charging);
    }

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
    {
        if (ShouldListen(dev) || !CanWrite(dev)) return null;

        var reading = QueryProtocol(dev.Handle, dev.Protocol, () => ReportQueryFailure(dev, requestOffline: false));
        if (reading.HasValue) ReportPollAnswered(dev);
        return reading;
    }

    internal static (int Percent, ChargingState Charging)? QueryProtocol(HidDeviceHandle handle, string protocol, Action? exhausted = null)
    {
        if (ProtocolFor(handle.Info) != protocol) return null;
        if (VgnRoutes.Resolve(handle.Info) is { } route) return VgnReadback.Read(handle, route, exhausted);
        return protocol switch
        {
            ProtocolV98Pro => QueryV98Pro(handle, exhausted),
            VgnMouseCatalog.Y2 => QueryY2(handle, exhausted),
            VgnMouseCatalog.Kc2 => Query(handle, exhausted),
            _ => null,
        };
    }

    /// <summary>
    /// 依次尝试可用的 output report ID，第一个能写成功的就用它读电量。
    ///
    /// 为什么要试：同一套协议在不同固件上用的 ID 不一样（本机 0xB3 / 0xB5 都能写，
    /// 官方驱动固定用 0xB3），而已知的 0x008C 接口只有 0xB2 且不应答。
    /// 写一个该接口没声明的 ID 会直接被驱动拒（ERROR_INVALID_PARAMETER 87），
    /// 所以"写成功"本身就是这道接口能不能用的判据。
    /// </summary>
    private static (int Percent, ChargingState Charging)? Query(HidDeviceHandle handle, Action? exhausted)
    {
        foreach (byte reportId in ReportIdCandidates(handle))
        {
            var write = handle.WriteOutputDetailed(VgnCodec.BuildConfigRequest(reportId),
                TimeSpan.FromMilliseconds(300), ActiveOperation.BatteryRead, quiet: true);
            if (!write.Completed)
            {
                if (write.Outcome != HidWriteOutcome.FailedBeforeSend || !handle.IsOperationAllowed(ActiveOperation.BatteryRead))
                    return null;
                // 只有提交前失败才允许按既有协议切换下一个 report ID。
                continue;
            }

            return ReadBattery(handle, exhausted);
        }
        return null;
    }

    /// <summary>
    /// y2 协议（蜻蜓 F2 大师+）：report ID 固定 <c>0x08</c>，发一条 <c>BatteryLevel</c>（cmd 0x04）等应答。
    /// 与 kc2 不同，这里不需要试 report ID——官方驱动写死 8，写别的 ID 会被驱动直接拒。
    /// </summary>
    private static (int Percent, ChargingState Charging)? QueryY2(HidDeviceHandle handle, Action? exhausted)
    {
        if (!handle.WriteOutput(VgnY2Codec.BuildCommand(VgnY2Codec.CmdBatteryLevel),
                TimeSpan.FromMilliseconds(500), ActiveOperation.BatteryRead, quiet: true))
        {
            Log.Debug($"VGN y2 写帧失败（接口不收 17 字节 0x08 帧，或句柄已失效）: {PluginUtils.StableHash(handle.Info.DevicePath)}");
            return null;
        }

        var timer = System.Diagnostics.Stopwatch.StartNew();
        var window = TimeSpan.FromMilliseconds(1200);
        var slice = TimeSpan.FromMilliseconds(300);
        while (timer.Elapsed < window)
        {
            var remaining = window - timer.Elapsed;
            if (remaining <= TimeSpan.Zero) break;
            var (input, timeout) = handle.ReadInputResultAsync(remaining < slice ? remaining : slice)
                .GetAwaiter().GetResult();
            if (!handle.IsOperationAllowed(ActiveOperation.BatteryRead)) return null;
            if (timeout) continue;
            if (input == null) return null;

            if (VgnY2Codec.TryParseBattery(input, out var percent, out var charging, out int voltageMv))
            {
                Log.Debug($"VGN y2 电量应答: {percent}% {charging} {voltageMv}mV 原始={Log.Hex(input)}");
                return (percent, charging);
            }

            // 收到了却解不出来：最常见的两种是"报错回显"和"长度/首字节不对"，必须留证才排得动
            Log.Debug($"VGN y2 忽略非电量帧（{input.Length} 字节）: {Log.Hex(input)}");
        }
        Log.Debug($"VGN y2 窗口内无任何应答: {PluginUtils.StableHash(handle.Info.DevicePath)}");
        if (handle.IsOperationAllowed(ActiveOperation.BatteryRead)) exhausted?.Invoke();
        return null;
    }

    /// <summary>候选 report ID：驱动报的优先（个别固件会变），再补两个真机验证过的常量。</summary>
    private static IEnumerable<byte> ReportIdCandidates(HidDeviceHandle handle)
    {
        if (VgnMouseCatalog.Active(handle.Info)?.Query == "turboPlus")
        {
            yield return VgnCodec.ReportId;
            yield break;
        }
        var seen = new HashSet<byte>();
        byte? hinted = null;
        try { hinted = handle.GetOutputReportId(); } catch { /* caps 拿不到就走常量 */ }

        if (hinted is byte id && id is VgnCodec.ReportId or VgnCodec.ReportIdAlt && seen.Add(id))
            yield return id;
        if (seen.Add(VgnCodec.ReportId)) yield return VgnCodec.ReportId;
        if (seen.Add(VgnCodec.ReportIdAlt)) yield return VgnCodec.ReportIdAlt;
    }

    /// <summary>在 600ms 窗口里收帧并解析，非电量帧（错误回显、状态广播）直接跳过。</summary>
    private static (int Percent, ChargingState Charging)? ReadBattery(HidDeviceHandle handle, Action? exhausted)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var window = TimeSpan.FromMilliseconds(600);
        var slice = TimeSpan.FromMilliseconds(200);
        while (timer.Elapsed < window)
        {
            var remaining = window - timer.Elapsed;
            if (remaining <= TimeSpan.Zero) break;
            var (input, timeout) = handle.ReadInputResultAsync(remaining < slice ? remaining : slice)
                .GetAwaiter().GetResult();
            if (!handle.IsOperationAllowed(ActiveOperation.BatteryRead)) return null;
            if (timeout) continue;
            if (input == null) return null;

            if (VgnMouseCatalog.Active(handle.Info)?.ReplyId is byte replyId)
            {
                if (VgnCodec.TryParseTurboPlus(input, replyId, out var level))
                    return (level, ChargingState.Unknown);
                continue;
            }
            if (VgnCodec.TryParseBattery(input, out var percent, out var charging))
            {
                Log.Debug($"VGN 电量应答: {percent}% {charging} 原始={Log.Hex(input)}");
                return (percent, charging);
            }
        }
        if (handle.IsOperationAllowed(ActiveOperation.BatteryRead)) exhausted?.Invoke();
        return null;
    }

    /// <summary>V98 Pro：发一条 7 字节 0x1A 查询，在窗口内等电量回包。</summary>
    private static (int Percent, ChargingState Charging)? QueryV98Pro(HidDeviceHandle handle, Action? exhausted)
    {
        if (!handle.WriteOutput(VgnV98ProCodec.BuildQueryReport(handle.Info.OutputReportLength),
                TimeSpan.FromMilliseconds(500), ActiveOperation.BatteryRead, quiet: true))
            return null;

        var timer = System.Diagnostics.Stopwatch.StartNew();
        var window = TimeSpan.FromMilliseconds(2500);
        var slice = TimeSpan.FromMilliseconds(250);
        while (timer.Elapsed < window)
        {
            var remaining = window - timer.Elapsed;
            if (remaining <= TimeSpan.Zero) break;
            var (input, timeout) = handle.ReadInputResultAsync(remaining < slice ? remaining : slice)
                .GetAwaiter().GetResult();
            if (!handle.IsOperationAllowed(ActiveOperation.BatteryRead)) return null;
            if (timeout) continue;
            if (input == null) return null;
            if (input.Length != handle.Info.InputReportLength || VgnRoutes.ForInput("ws", input.Length) is not { } rule ||
                !input.AsSpan().StartsWith(rule.Signature) ||
                !VgnV98ProCodec.TryParse(input, out int percent, out var charging)) continue;
            Log.Info($"VGN V98 Pro 电量: {percent}% {charging} 原始={Log.Hex(input)}");
            return (percent, charging);
        }
        if (handle.IsOperationAllowed(ActiveOperation.BatteryRead)) exhausted?.Invoke();
        return null;
    }
}
