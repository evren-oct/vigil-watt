using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Ganss;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Valkyrie;

/// <summary>
/// 功 能： 瓦尔基里 VK99 2.4G 键盘插件 —— 纯被动实现，不向设备写任何字节。
/// 2026/10/25 12:00:00 xliu
/// 键盘醒着时接收器每 15 秒自发推送 33 字节电量帧；入睡后完全静默。帧与 GANSS 电量响应同构，
/// 解析直接复用 <see cref="GanssCodec.TryParse"/>，见 docs/hardware/valkyrie.md。
/// 已知边界（真机 2026-12-19）：键盘插扩展坞时，官方驱动（VK 99 TFT Driver）不运行则键盘入睡后电量停更——
/// 驱动靠周期查询保持键盘说话；唤醒帧尚未抓包确认，确认前本插件保持零写入。
/// </summary>
public sealed class ValkyriePlugin : BatteryPluginBase
{
    public override string Name => "Valkyrie";
    public override string DisplayName => "瓦尔基里";
    public override string DisplayNameEn => "VALKYRIE";
    public override DeviceKind Kind => DeviceKind.Keyboard;

    /// <summary>探测失败 10 秒后可再探。必须明显小于 15 秒发现节拍，否则相位被吃掉、实际重试间隔翻倍（雷柏踩过）。</summary>
    protected override TimeSpan ProbeCooldown => TimeSpan.FromSeconds(10);

    /// <summary>纯被动零写入 → 参与 15 秒发现节拍：键盘睡着时探测注定空手，用户一敲键盘推送恢复，下一拍就认领。</summary>
    public override bool SupportsFastDiscovery => true;

    /// <summary>探测只被动听推送、不发任何字节——本插件不存在任何写入路径，置 false 作为机制声明。</summary>
    protected override bool ProbeWrites => false;

    /// <summary>认领后后台只读推送帧，电量变化立即 StatusPushed。</summary>
    protected override bool SupportsPassiveListen => true;

    /// <summary>
    /// 离线判定：推送只在键盘醒着时出现（间隔 15 秒），入睡即静默。
    /// 睡眠是键盘的常态、电量在睡眠期间仍然有效，按沉默判离线会让它每次休息都"离线"——
    /// Silence=0 不按沉默判；拔掉接收器由 ReconcileRemovals 处理（约 0.3 秒下线）。
    /// 已知代价：键盘被关闭而接收器还插着时，条目会保持在线并显示旧读数，见文档 §4。
    /// </summary>
    protected override OfflinePolicy Offline { get; } = new()
    {
        Silence = TimeSpan.Zero,
        CountPollFailures = false,
    };

    /// <summary>
    /// 候选接口：05AC:024F 的 0xFF60/0x0061、33/33 字节厂商集合，且产品名含 VK99/VALKYRIE。
    /// 产品名是必备判据——同一指纹被 GANSS 等品牌共用（protocols.md §2），mi 号只是枚举偶然，
    /// 名字不对宁可认领失败（假阳性会顶掉别人的真设备）。VID/PID 命中但判据不符时留一条节流诊断，
    /// 否则用户只看到"键盘没出现"。
    /// </summary>
    protected override bool IsCandidate(HidDeviceInfo info)
    {
        if (ValkyrieCodec.IsSupportedInterface(info.VendorId, info.ProductId, info.Product,
                info.UsagePage, info.Usage, info.InputReportLength, info.OutputReportLength,
                info.OutputReportId))
            return true;

        if (info.VendorId == ValkyrieCodec.VendorId && info.ProductId == ValkyrieCodec.Vk99Pid)
            Log.InfoThrottled($"valkyrie-nomatch:{info.DevicePath}",
                $"瓦尔基里 接口判据不符，未认领: {info} path={info.DevicePath}", TimeSpan.FromMinutes(10));
        return false;
    }

    /// <summary>探测 = 被动听 22 秒（推送周期 15 秒的 1.5 倍余量）等一帧电量推送；听不到 = 键盘睡着，进冷却下一拍再试。不发任何字节。</summary>
    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
        => ProbeAsync(handle).GetAwaiter().GetResult();

    protected override async Task<(string Protocol, int? Percent, ChargingState Charging)?> ProbeAsync(
        HidDeviceHandle handle)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(22);
        while (DateTime.UtcNow < deadline)
        {
            var remaining = deadline - DateTime.UtcNow;
            var slice = remaining < TimeSpan.FromMilliseconds(400) ? remaining : TimeSpan.FromMilliseconds(400);
            if (slice <= TimeSpan.Zero) break;
            var input = await handle.ReadInputAsync(slice).ConfigureAwait(false);
            if (input == null) continue;
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"瓦尔基里 收到报文: {Log.Hex(input)}");
            if (GanssCodec.TryParse(input, out int percent))
                return ("vk99-push-0x20", percent, ChargingState.Unknown);
        }
        return null;
    }

    /// <summary>在窗口时间内收 input report，解析到电量帧即返回。</summary>
    private static async Task<(string Protocol, int? Percent, ChargingState Charging)?> ListenPushAsync(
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
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"瓦尔基里 收到报文: {Log.Hex(input)}");
            if (GanssCodec.TryParse(input, out int percent))
                return ("vk99-push-0x20", percent, ChargingState.Unknown);
        }
        return null;
    }

    /// <summary>读数由后台被动监听负责；轮询不占 ReadInput（避免与监听抢同一悬空读）。</summary>
    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice _) => null;

    /// <summary>
    /// 解析被动推送：与 GANSS 电量响应同构的 33 字节帧（头 <c>20 01 00</c>、[3]=电量、尾字节校验和）。
    /// 推送间隔 15 秒，只在电量变化时记日志（InfoOnChange），原始帧走 Debug 档。
    /// </summary>
    protected override (int? Percent, ChargingState Charging, bool Offline)? TryParsePassiveInput(
        TrackedDevice dev, byte[] input)
    {
        if (!GanssCodec.TryParse(input, out int percent))
        {
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"瓦尔基里 未解析报文: {Log.Hex(input)}");
            return null;
        }

        Log.InfoOnChange($"valkyrie-push:{dev.Status.Id}", $"{percent}",
            $"瓦尔基里 电量推送: {percent}% 原始={Log.Hex(input)}");
        return (percent, ChargingState.Unknown, Offline: false);
    }

    protected override string BuildDisplayName(HidDeviceInfo info) => "瓦尔基里 VK99";
}
