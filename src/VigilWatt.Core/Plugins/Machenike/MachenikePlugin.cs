using System.Text.Json;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Machenike;

/// <summary>
/// 功 能： 机械师 L7 按接口读取状态，丢弃无线链路断开后的缓存。
/// 2026/12/28 08:45:00 Codex
/// </summary>
public sealed class MachenikePlugin : BatteryPluginBase
{
    private sealed record Spec(string BatteryRead, string Evidence, string Protocol, string Product, string Receiver, string Cable,
        string ReceiverInterface, string CableInterface, int UsagePage, int Usage, int Input, int Output,
        int FeatureMax, int TransferLength, bool AllowBatteryQuery, string Query, string Prefix, string Identity, int IdentityOffset,
        int ModeOffset, byte ModeMask, byte CableMode, byte ReceiverMode, byte LinkMask,
        int LevelOffset, int ChargeOffset, byte Charging, byte Discharging);

    private static Spec Load()
    {
        using var stream = typeof(MachenikePlugin).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Machenike.machenike-catalog.json")!;
        var spec = JsonSerializer.Deserialize<Spec>(stream) ?? throw new InvalidDataException();
        int length = Convert.FromHexString(spec.Query).Length;
        if (length != spec.TransferLength || length < 2 || length > spec.FeatureMax || spec.Prefix.Length < 4 ||
            !spec.Query.StartsWith(spec.Prefix, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(spec.Identity) || spec.IdentityOffset < spec.Prefix.Length / 2 || spec.IdentityOffset + Convert.FromHexString(spec.Identity).Length > length ||
            new[] { spec.ModeOffset, spec.LevelOffset, spec.ChargeOffset }.Any(i => i < 0 || i >= length)
            || spec.Charging == spec.Discharging || spec.CableMode == spec.ReceiverMode || spec.Receiver == spec.Cable || spec.LinkMask == 0 || (spec.LinkMask & spec.ModeMask) != 0)
            throw new InvalidDataException("Invalid L7 report");
        return spec;
    }

    private static readonly Spec S = Load();
    private static readonly byte[] Query = Convert.FromHexString(S.Query);
    private static readonly byte[] Payload = Query[1..];
    private static readonly byte[] Prefix = Convert.FromHexString(S.Prefix);
    private static readonly byte[] Identity = Convert.FromHexString(S.Identity);
    public override string Name => "Machenike";
    public override string DisplayName => "机械师";
    public override string DisplayNameEn => "MACHENIKE";
    public override DeviceKind Kind => DeviceKind.Mouse;
    public override bool SupportsDiscoveryProbe => true;
    protected override TimeSpan ProbeCooldown => TimeSpan.FromSeconds(12);
    protected override OfflinePolicy Offline { get; } = new() { Silence = TimeSpan.Zero, CountPollFailures = false };
    protected override string BuildDisplayName(HidDeviceInfo info) => $"{DisplayName} {S.Product}";

    private static bool? Cable(HidDeviceInfo info)
    {
        if (!string.Equals(info.Product.Trim(), S.Product, StringComparison.OrdinalIgnoreCase)
            || info.UsagePage != S.UsagePage || info.Usage != S.Usage || info.InputReportLength != S.Input
            || info.OutputReportLength != S.Output || info.FeatureReportLength != S.FeatureMax) return null;
        string id = $"{info.VendorId:X4}:{info.ProductId:X4}";
        if (id != S.Cable && id != S.Receiver) return null;
        bool cable = id == S.Cable;
        var parts = info.DevicePath.Split('#');
        var expected = $"VID_{info.VendorId:X4}&PID_{info.ProductId:X4}&{(cable ? S.CableInterface : S.ReceiverInterface)}";
        return parts.Length >= 3 && (parts[1].Equals(expected, StringComparison.OrdinalIgnoreCase)
            || parts[1].StartsWith(expected + "&Col", StringComparison.OrdinalIgnoreCase)) ? cable : null;
    }

    protected override bool IsCandidate(HidDeviceInfo info) => Cable(info).HasValue;
    public override bool IsKnownMatchCandidate(HidDeviceInfo info) => IsCandidate(info);
    protected override bool CanReuseRoute(HidDeviceInfo opened, HidDeviceInfo current)
        => IsCandidate(current) && opened.Version == current.Version && opened.ProductId == current.ProductId && opened.SerialNumber == current.SerialNumber;
    private static readonly CapabilitySet BatteryCapability =
        S.BatteryRead == "supported" && !string.IsNullOrWhiteSpace(S.Evidence) ? CapabilitySet.Create(
        new Dictionary<DeviceCapability, CapabilityState> { [DeviceCapability.BatteryRead] = CapabilityState.Supported }) : CapabilitySet.Empty;

    protected override CapabilitySet CapabilitiesOf(HidDeviceInfo info)
        => IsCandidate(info) ? BatteryCapability : CapabilitySet.Empty;

    protected override int MinValidPercent(HidDeviceInfo info) => IsCandidate(info) ? 0 : base.MinValidPercent(info);

    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => operation == ActiveOperation.BatteryRead && S.AllowBatteryQuery && BatteryReadVerified(info);
    internal override bool AllowsRequest(HidDeviceInfo info, ActiveOperation operation, HidRequest request)
        => AllowsActiveOperation(info, operation) && request.Length == Query.Length && request.IsFeature(Query[0], Payload);

    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
        => Read(handle) is { } result ? (S.Protocol, result.Percent, result.Charging) : null;

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
    {
        if (!CanWrite(dev)) return null;
        var result = Read(dev.Handle, () => ReportQueryFailure(dev, false), () =>
        {
            ReportPollAnswered(dev);
            RequestOffline(dev);
        });
        if (result.HasValue) ReportPollAnswered(dev);
        return result;
    }

    internal static bool Disconnected(ReadOnlySpan<byte> frame, bool cable)
        => !cable && frame.Length == Query.Length && frame.StartsWith(Prefix)
            && frame.Slice(S.IdentityOffset).StartsWith(Identity)
            && (frame[S.ModeOffset] & (S.ModeMask | S.LinkMask)) == S.ReceiverMode;

    private static (int? Percent, ChargingState Charging)? Read(HidDeviceHandle handle, Action? exhausted = null, Action? disconnected = null)
    {
        // 集合最大长度属于其他报告，状态读写必须显式使用命令长度。
        if (Cable(handle.Info) is not bool cable ||
            !handle.SetFeature(Query[0], Payload, ActiveOperation.BatteryRead, Query.Length)) return null;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        for (int attempt = 0; attempt < 20 && timer.ElapsedMilliseconds < 200; attempt++)
        {
            Thread.Sleep(10);
            if (timer.ElapsedMilliseconds >= 200) break;
            var frame = handle.GetFeature(Query[0], ActiveOperation.BatteryRead, Query.Length);
            if (frame == null) return null;
            if (timer.ElapsedMilliseconds >= 200) break;
            if (Disconnected(frame, cable))
            {
                disconnected?.Invoke();
                return null;
            }
            if (!frame.AsSpan().StartsWith(Prefix)) continue;
            var state = Parse(frame, cable);
            if (state is { } value)
                Log.InfoOnChange($"machenike:{handle.Info.DevicePath}", $"{value.Percent}/{value.Charging}",
                    $"机械师 {S.Product} 电量={value.Percent}% 充电={value.Charging}");
            return state;
        }
        if (handle.IsOperationAllowed(ActiveOperation.BatteryRead)) exhausted?.Invoke();
        return null;
    }

    internal static (int? Percent, ChargingState Charging)? Parse(ReadOnlySpan<byte> frame, bool cable)
    {
        if (frame.Length != Query.Length || !frame.StartsWith(Prefix) ||
            !frame.Slice(S.IdentityOffset).StartsWith(Identity)) return null;
        byte mode = frame[S.ModeOffset];
        if ((mode & S.ModeMask) != (cable ? S.CableMode : S.ReceiverMode) ||
            (!cable && (mode & S.LinkMask) == 0)) return null;
        byte level = frame[S.LevelOffset], charge = frame[S.ChargeOffset];
        if (level > 100 || (charge != S.Charging && charge != S.Discharging)) return null;
        return (level, ChargingStateMap.FromChargingFlag(charge == S.Charging, level));
    }
}
