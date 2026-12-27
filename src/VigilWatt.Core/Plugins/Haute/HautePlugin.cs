using VigilWatt.Core.Hid;
using VigilWatt.Core.Devices;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Haute;

/// <summary>
/// 功 能： Haute42 Adapter 4DS 接 DualSense 时的纯读取电量插件（适配器在 USB 上自报 054C:0CE6）。
/// 2026/10/19 20:38:47 kaniu
/// 零写入；与 DualSense 插件按"蓝牙 / USB"互斥，帧见 docs/hardware/devices/haute42.md。
/// </summary>
public sealed class HautePlugin : BatteryPluginBase
{
    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => operation is ActiveOperation.BatteryRead or ActiveOperation.IdentityQuery;

    public override string Name => "Haute42Gaming";
    public override string DisplayName => "Haute42Gaming";
    public override string DisplayNameEn => "HAUTE42GAMING";
    public override DeviceKind Kind => DeviceKind.Gamepad;
    protected override int MinValidPercent(HidDeviceInfo info) => 0;
    public override bool SupportsFastDiscovery => true;
    protected override bool WritesEnabled => false;
    protected override bool ProbeWrites => false;
    protected override TimeSpan ProbeCooldown => TimeSpan.FromSeconds(5);

    internal Func<HidDeviceInfo, HidDeviceHandle>? OpenForTest { get; init; }
    protected override HidDeviceHandle OpenDevice(HidDeviceInfo info) => OpenForTest?.Invoke(info) ?? info.Open();

    internal override string LegacyIdPrefix => "haute";
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<HidDeviceHandle, string> _verified = new();

    protected override string IdFor(string devicePath) => $"haute:{PluginUtils.StableDeviceHash(devicePath)}";

    protected override string BuildDeviceId(HidDeviceHandle handle)
        => _verified.TryGetValue(handle, out var id) ? id : throw new InvalidDataException();

    protected override bool AllowsReadOnlyFeature(HidDeviceHandle handle, ActiveOperation operation,
        byte reportId, int length)
    {
        if (length != handle.Info.FeatureReportLength || DeviceBlocklist.IsBlocked(IdFor(handle.Info.DevicePath))
            || DeviceBlocklist.IsBlocked(base.IdFor(handle.Info.DevicePath))) return false;
        if (_verified.TryGetValue(handle, out var id))
            return !DeviceBlocklist.IsBlocked(id) && operation == ActiveOperation.BatteryRead
                && reportId == HauteCodec.StatusReportId;
        return operation == ActiveOperation.IdentityQuery && reportId ==
            (_readingChip.TryGetValue(handle, out _) ? HauteCodec.DeviceInfoReportId : HauteCodec.FirmwareReportId);
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<HidDeviceHandle, object> _readingChip = new();

    private string ReadDeviceId(HidDeviceHandle handle)
    {
        _readingChip.Add(handle, new object());
        try { return ReadChip(handle); }
        finally { _readingChip.Remove(handle); }
    }

    private static string ReadChip(HidDeviceHandle handle)
    {
        var report = handle.GetFeature(
            HauteCodec.DeviceInfoReportId, ActiveOperation.IdentityQuery, out int error);
        if (report != null && HauteCodec.TryParseDeviceId(report, out var id)) return id;
        throw new InvalidDataException($"Haute 芯片标识读取失败: Win32={error}");
    }

    /// <summary>
    /// 适配器把自己枚举成 DualSense（`054C:0CE6`），所以判据必须排除**蓝牙**路径——
    /// 蓝牙那条归 <see cref="Sony.DualSensePlugin"/>（输入 report 0x31），两边不能抢同一个接口。
    /// </summary>
    protected override bool IsCandidate(HidDeviceInfo info)
        => info.VendorId == 0x054C && info.ProductId == 0x0CE6
           && info.UsagePage == 0x0001 && info.Usage == 0x0005
           && info.FeatureReportLength >= 14
           && info.DevicePath.Contains(@"hid#vid_054c&pid_0ce6", StringComparison.OrdinalIgnoreCase)
           && !info.DevicePath.Contains("{00001124-0000-1000-8000-00805f9b34fb}", StringComparison.OrdinalIgnoreCase);

    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
    {
        var firmware = handle.GetFeature(HauteCodec.FirmwareReportId, ActiveOperation.IdentityQuery);
        if (firmware == null || !HauteCodec.IsHauteFirmware(firmware)) return null;
        var id = ReadDeviceId(handle);
        if (DeviceBlocklist.IsBlocked(id) || ExistingPathOfSameDevice(id, handle.Info.DevicePath) != null)
            return null;
        _verified.Add(handle, id);
        return ReadStatus(handle) is { } read ? ("haute4ds-feature-f9", read.Percent, read.Charging) : null;
    }

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
    {
        var read = ReadStatus(dev.Handle);
        if (!read.HasValue && !WritesRevoked && IsWritesEnabled(Name) && !dev.Handle.IsQuarantined)
            read = RecoverStatus(dev);
        if (read.HasValue)
        {
            ReportPollAnswered(dev);
            if (!read.Value.Percent.HasValue) return null;
        }
        return read;
    }

    private static (int? Percent, ChargingState Charging)? ReadStatus(HidDeviceHandle handle)
    {
        try
        {
            var input = handle.GetFeature(
                HauteCodec.StatusReportId, ActiveOperation.BatteryRead, out int error);
            if (input != null && HauteCodec.TryParse(input, out var percent, out var charging))
                return (percent, charging);
            Log.Warn($"Haute 状态读取失败: Win32={error}，报文长度={input?.Length ?? 0}");
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            Log.Warn($"Haute 状态句柄不可用: {ex.Message}");
        }
        return null;
    }

    private (int? Percent, ChargingState Charging)? RecoverStatus(TrackedDevice dev)
    {
        HidDeviceHandle? replacement = null;
        try
        {
            // 相同设备路径可能保留失效句柄；只重开已认领接口，不把一次通信失败当作手柄断开。
            replacement = OpenDevice(dev.Info);
            AuthorizeHandle(replacement, dev.Info, dev);
            var firmware = replacement.GetFeature(HauteCodec.FirmwareReportId, ActiveOperation.IdentityQuery);
            if (firmware == null || !HauteCodec.IsHauteFirmware(firmware)) return null;
            if (ReadDeviceId(replacement) != dev.Status.Id)
            {
                Log.Warn("Haute 重开的接口属于另一接收器，保留原设备离线状态");
                RequestReprobe(dev);
                return null;
            }
            if (DeviceBlocklist.IsBlocked(dev.Status.Id)) return null;
            _verified.Add(replacement, dev.Status.Id);
            var read = ReadStatus(replacement);
            if (!read.HasValue) return null;
            ReplaceDeviceHandle(dev, replacement);
            replacement = null;
            Log.Info("Haute 已重开状态接口，恢复电量读取");
            return read;
        }
        catch (Exception ex)
        {
            Log.Warn($"Haute 状态接口重开失败: {ex.Message}");
            return null;
        }
        finally { replacement?.Dispose(); }
    }

    protected override string BuildDisplayName(HidDeviceInfo info) => "DualSense（Haute42 Adapter 4DS）";
}
