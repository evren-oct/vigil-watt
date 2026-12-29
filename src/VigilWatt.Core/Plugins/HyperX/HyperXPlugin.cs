using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Protocol;

namespace VigilWatt.Core.Plugins.HyperX;

/// <summary>
/// 功 能： 分别监听 HyperX 耳机和鼠标的电量报告。
/// 2026/10/20 22:20:00 Yang
/// 帧结构与"充电阶段字段被证伪"的过程见 docs/hardware/brands/hyperx-cf2.md；编解码在 Cf2Codec。
/// </summary>
public sealed class HyperXPlugin : BatteryPluginBase
{
    public override string Name => "HyperX";             // AppSettings.PluginEnabled 的 key
    public override string DisplayName => "极度未知";
    public override string DisplayNameEn => "HyperX";
    public override DeviceKind Kind => DeviceKind.Headset;

    // 纯被动零写入 → 可参与快速发现节拍
    public override bool SupportsFastDiscovery => true;
    protected override bool SupportsPassiveListen => true;

    public override bool IsKnownMatchCandidate(HidDeviceInfo info) => IsCandidate(info);
    protected override bool CountsAsActivity(byte[] input) => Cf2Codec.IsHeartbeat(input) || Cf2Codec.Parse(input) != null;

    // 鼠标只在查询时应答，不能靠静默判离线；耳机保留心跳超时
    protected override OfflinePolicy Offline => new()
    {
        Silence = TimeSpan.FromSeconds(180),
        CountPollFailures = false,      // 纯被动，不发帧，不做失败记账
    };

    private const ushort VendorId = 0x03F0;               // HP（≠初代 Kingston 0x0951）
    private const ushort ReceiverPid = 0x0AC1;            // CF2 dongle
    private const ushort StatusUsagePage = 0xFF90;        // 状态流接口

    /// <summary>只认状态流接口：少滤会碰到音频与按键接口。</summary>
    protected override bool IsCandidate(HidDeviceInfo info) => MatchesMouse(info) ||
        info.VendorId == VendorId
        && info.ProductId == ReceiverPid
        && info.UsagePage == StatusUsagePage;

    // ------------------------------------------------------------------ 基类钩子

    /// <summary>见到任何报文即认领（心跳常驻在跑）；电量由后续推送帧补上。</summary>
    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
    {
        if (MatchesMouse(handle.Info)) return _mouse.ProbeAsync(handle, false).GetAwaiter().GetResult();
        var deadline = DateTimeOffset.Now.AddSeconds(3);
        bool sawAny = false;
        while (DateTimeOffset.Now < deadline)
        {
            var input = handle.ReadInput(TimeSpan.FromMilliseconds(200));
            if (input == null || !CountsAsActivity(input)) continue;
            sawAny = true;

            var parsed = Cf2Codec.Parse(input);
            if (parsed is null) continue;              // 心跳帧：接口在位，等推送
            var (pct, charging, offline, _) = parsed.Value;
            if (offline) return ("cf2-ff90", null, ChargingState.Unknown);
            if (pct.HasValue) return ("cf2-ff90", pct, charging);
        }
        return sawAny ? ("cf2-ff90", null, ChargingState.Unknown) : null;
    }

    /// <summary>纯被动协议无查询可发；读数一律由后台监听线程经 StatusPushed 推送。</summary>
    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev) => null;

    /// <summary>被动帧解析（零写入）。电量帧不携带充电状态，须沿用设备当前值。</summary>
    protected override (int? Percent, ChargingState Charging, bool Offline)? TryParsePassiveInput(
        TrackedDevice dev, byte[] input)
    {
        if (MatchesMouse(dev.Info)) return ReadMouse(dev, input);
        var parsed = Cf2Codec.Parse(input);
        if (parsed is null)
            return dev.Status.BatteryPercent is null      // 还没读到电量：用心跳把在线状态翻正
                ? (dev.Status.BatteryPercent, dev.Status.Charging, Offline: false)
                : null;

        var (pct, charging, offline, carriesLevel) = parsed.Value;
        if (carriesLevel)
        {
            charging = pct >= 100 && dev.Status.Charging == ChargingState.Charging
                ? ChargingState.Full
                : dev.Status.Charging;
        }
        return (pct, charging, offline);
    }

    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => false;

    internal static ProtocolEngine CreateReader()
    {
        var engine = ProtocolEngine.Load(
            "VigilWatt.Core.Plugins.HyperX.specs.hyperx.protocols.json",
            "VigilWatt.Core.Plugins.HyperX.hyperx-catalog.json");
        engine.AllowShapeFallback = false;
        return engine;
    }

    private readonly ProtocolEngine _mouse = CreateReader();

    internal bool MatchesMouse(HidDeviceInfo info) =>
        info.DevicePath.StartsWith(@"\\?\hid#vid_", StringComparison.OrdinalIgnoreCase)
        && _mouse.Matches(info);

    internal bool CanAcceptMouseFrame(DeviceStatus status, long sessionId) =>
        !WritesRevoked && status.SessionId == sessionId && IsCurrentStatus(status);

    private (int? Percent, ChargingState Charging, bool Offline)? ReadMouse(TrackedDevice dev, byte[] input)
    {
        var handle = dev.Handle;
        bool Current() => !dev.NeedsReprobe && !handle.IsDisposed && ReferenceEquals(handle, dev.Handle)
            && CanAcceptMouseFrame(dev.Status, handle.SessionId);
        if (!Current()) return null;
        var id = new DeviceRef(dev.Status.Id, dev.Info.DevicePath, dev.Info.VendorId, dev.Info.ProductId);
        if (_mouse.Parse(id, dev.Protocol, input) is not { Percent: int level } value) return null;
        if (VigilWatt.Core.Utils.Log.IsEnabled(VigilWatt.Core.Utils.LogLevel.Debug))
            VigilWatt.Core.Utils.Log.Debug($"{Name} 电量 {level}% 原始={VigilWatt.Core.Utils.Log.Hex(input)}");
        return Current() ? (level, value.Charging, false) : null;
    }

    protected override DeviceKind ResolveKind(string protocol) =>
        _mouse.SpecOf(protocol) is null ? Kind : DeviceKind.Mouse;

    protected override Task<(string Protocol, int? Percent, ChargingState Charging)?> ProbeAsync(HidDeviceHandle handle)
        => MatchesMouse(handle.Info) ? _mouse.ProbeAsync(handle, false) : base.ProbeAsync(handle);
    protected override TimeSpan PassiveSilenceFor(HidDeviceInfo info) => SilenceFor(info);
    internal TimeSpan SilenceFor(HidDeviceInfo info) =>
        MatchesMouse(info) ? TimeSpan.Zero : base.PassiveSilenceFor(info);

    protected override bool ProbeWrites => false;
    protected override bool WritesEnabled => false;
    protected override string BuildDisplayName(HidDeviceInfo info) =>
        _mouse.DisplayNameOf(info) ?? base.BuildDisplayName(info);

    public override Task<IReadOnlyList<DeviceStatus>> AttachAsync(
        IReadOnlyList<HidDeviceInfo> availableDevices, DeviceClaimRegistry claims, bool reconcile = true)
    {
        _mouse.Prune(availableDevices);
        return base.AttachAsync(availableDevices, claims, reconcile);
    }

    public override void Detach()
    {
        base.Detach();
        _mouse.Reset();
    }
}
