using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Ausdom;

/// <summary>
/// 功 能： AUSDOM（阿斯盾）G04 系列插件 —— 纯被动实现，不向设备写任何字节。
/// 2026/10/31 22:50:34 Zen
/// 帧布局、型号识别与充电位见 docs/hardware/brands/ausdom.md §1。
/// G04 全系（Ultra / Pro / AIR，2.4G Dongle 与有线直连同 PID 号段）都走同一套 report 0x0A 状态帧
/// 与 configuration=me（report 0x4A 无线电量 / 0x87 有线电量），故收下全系 PID 白名单后，
/// 各形态只要 usage=0xFFA0/usage2 + 64 字节输入通道即可被认领；充电位仍只能靠主动查询 0x4A/0x87。
/// </summary>
public sealed class AusdomPlugin : BatteryPluginBase
{
    public const ushort AusdomVid = 0x363C;

    // G04 全系 PID 白名单统一收在 AusdomCodec（纯逻辑，可单测锁定十六进制）。
    // 有线直连（isDongle=false）与 2.4G Dongle（isDongle=true）各报一个 PID：
    //   Ultra 有线 65436(0xFF9C) / Dongle 65437(0xFF9D) ← 本机只实测过 65437
    //   Pro   有线 65434(0xFF9A) / Dongle 65435(0xFF9B)
    //   AIR   有线 65426(0xFF92) / Dongle 65427(0xFF93)

    public override string Name => "Ausdom";
    public override string DisplayName => "阿斯盾";
    public override string DisplayNameEn => "AUSDOM";
    public override DeviceKind Kind => DeviceKind.Mouse;

    /// <summary>
    /// 纯被动零写入。探测听不到电量帧不再判失败（见 ProbeAsync），冷却只在真正打开/读取
    /// 句柄失败时生效；仍取 5 秒与雷柏一致（见 BatteryPluginBase.ProbeCooldown 注释）。
    /// </summary>
    protected override TimeSpan ProbeCooldown => TimeSpan.FromSeconds(5);

    /// <summary>纯被动零写入 → 允许 DeviceManager 用 15 秒节拍做发现（不发任何帧，无风险）。</summary>
    public override bool SupportsFastDiscovery => true;

    /// <summary>本插件不存在任何写入路径；置 false 作为纵深防御（CanWrite 恒 false）。</summary>
    protected override bool WritesEnabled => false;

    /// <summary>探测只被动听状态帧、不发任何字节——不受写入开关约束，否则关掉写入会连设备都发现不了。</summary>
    protected override bool ProbeWrites => false;

    /// <summary>认领后后台只读状态帧，电量变化立即 StatusPushed。</summary>
    protected override bool SupportsPassiveListen => true;

    /// <summary>
    /// 接收器在位即算在线，哪怕还没读到电量帧——0x0A 状态帧只在状态变化/交互时出现，
    /// 静置/深睡时无帧（实测空闲间隔可达 30 秒）。不标离线是因为「静置无帧」≠「设备不在」。
    /// 电量由后台被动监听在下一帧到达时补上；标离线会导致静置时在线/离线反复抖动。
    /// </summary>
    protected override bool NullPercentMeansOffline => false;

    /// <summary>
    /// 离线判定策略。
    /// <b>Silence = 0</b>：0x0A 推送很稀疏（仅状态变化/交互时才有，静置时固件不发帧），
    /// 沉默毫无信息量——静置 90 秒会被误判离线、动一下又「重新上线」，反复抖动。
    /// 真关机/没电的兜底改由 <see cref="OfflinePolicy.Confirm"/> 的延迟确认承担。
    /// <b>CountPollFailures = false</b>：零写入，<c>PollDevice</c> 恒返回 null 是协议形态而非失联。
    /// </summary>
    protected override OfflinePolicy Offline { get; } = new()
    {
        Confirm = TimeSpan.FromSeconds(6),
        Silence = TimeSpan.Zero,
        CountPollFailures = false,
    };

    /// <summary>
    /// 候选接口：VID/PID 精确匹配 G04 接收器，且 usagePage=0xFFA0（厂商页）、输入长度正好 64 字节。
    /// 严格多滤：本机该接收器另有多个集合（0x0001/0x0002、0x0001/0x0006、0x000C、0xFFB1 等），
    /// 只有 0xFFA0/0x0002 这条 64 字节输入通道携带电量帧（扫描日志实测），故按 usage+长度收敛。
    /// </summary>
    protected override bool IsCandidate(HidDeviceInfo info)
    {
        if (info.VendorId != AusdomVid) return false;
        if (!AusdomCodec.IsG04Pid(info.ProductId)) return false;
        if (info.UsagePage != 0xFFA0) return false;
        if (info.Usage != 0x0002) return false;
        return info.InputReportLength == 64;
    }

    /// <summary>
    /// 探测 = 被动听 5 秒状态帧，尽量拿到首笔电量；听不到也照常认领（无读数）——
    /// 接收器在位即认领，后台被动监听会在下一帧到达时立刻补上电量。
    /// 若听不到就返回 null 进冷却，鼠标静置/深睡时（0x0A 帧稀疏、空闲间隔可达 30 秒）
    /// 会反复探测失败，设备迟迟不进在线列表（用户复报「在线状态更新很慢」）。
    /// 探测本身不发任何字节。
    /// </summary>
    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
        => ProbeAsync(handle).GetAwaiter().GetResult();

    protected override async Task<(string Protocol, int? Percent, ChargingState Charging)?> ProbeAsync(
        HidDeviceHandle handle)
    {
        var read = await ListenStatusAsync(handle, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        if (read.HasValue) return ("ausdom-status-0a", read.Value.Percent, read.Value.Charging);
        // 听不到电量帧不判失败：认领后由后台被动监听补齐读数（配合 NullPercentMeansOffline=false 保持在线）。
        return ("ausdom-status-0a", null, ChargingState.Unknown);
    }

    /// <summary>读数由后台被动监听负责；轮询不再占 ReadInput（避免与监听抢同一悬空读）。</summary>
    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice _) => null;

    /// <summary>解析被动 input：0x0A 状态帧 → 电量/充电，其它帧忽略。</summary>
    protected override (int? Percent, ChargingState Charging, bool Offline)? TryParsePassiveInput(
        TrackedDevice dev, byte[] input)
    {
        var parsed = AusdomCodec.TryParse(input);
        if (parsed == null) return null;

        Log.InfoOnChange($"ausdom-status:{dev.Status.Id}",
            $"{parsed.Value.Percent}|{parsed.Value.Charging}",
            $"阿斯盾 状态帧: 电量={parsed.Value.Percent}% 充电={parsed.Value.Charging} 原始={Log.Hex(input)}");
        return (parsed.Value.Percent, parsed.Value.Charging, Offline: false);
    }

    /// <summary>在截止时间前收 input report，解析 0x0A 状态帧。</summary>
    private static async Task<(int Percent, ChargingState Charging)?> ListenStatusAsync(
        HidDeviceHandle handle, TimeSpan window)
    {
        var deadline = DateTime.UtcNow + window;
        while (DateTime.UtcNow < deadline)
        {
            var remaining = deadline - DateTime.UtcNow;
            var slice = remaining < TimeSpan.FromMilliseconds(400) ? remaining : TimeSpan.FromMilliseconds(400);
            if (slice <= TimeSpan.Zero) break;
            var input = await handle.ReadInputAsync(slice).ConfigureAwait(false);
            if (input == null) continue;
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"阿斯盾 收到报文: {Log.Hex(input)}");

            var parsed = AusdomCodec.TryParse(input);
            if (parsed.HasValue) return (parsed.Value.Percent, parsed.Value.Charging);
        }
        return null;
    }

    /// <summary>显示名：优先用产品串（如「G04 Ultra 8K Dongle」），空则退回品牌加 VID/PID。</summary>
    protected override string BuildDisplayName(HidDeviceInfo info)
        => string.IsNullOrWhiteSpace(info.Product) ? $"阿斯盾 ({info.VidPid})" : $"阿斯盾 {info.Product}";
}
