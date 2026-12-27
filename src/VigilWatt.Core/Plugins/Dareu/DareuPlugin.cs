using System.Text.Json;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Protocol;

namespace VigilWatt.Core.Plugins.Dareu;

/// <summary>
/// 功 能： 被动识别达尔优鼠标状态，未收到有效帧时不认领。
/// 2026/12/26 23:20:00 Codex
/// </summary>
public sealed class DareuPlugin : BatteryPluginBase
{
    public override string Name => "Dareu";
    public override string DisplayName => "达尔优";
    public override string DisplayNameEn => "Dareu";
    public override DeviceKind Kind => DeviceKind.Mouse;
    protected override bool WritesEnabled => false;
    protected override bool ProbeWrites => false;
    protected override bool SupportsPassiveListen => true;
    protected override OfflinePolicy Offline { get; } = new() { CountPollFailures = false };

    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => false;

    internal static ProtocolEngine CreateReader()
    {
        var engine = ProtocolEngine.Load(
            "VigilWatt.Core.Plugins.Dareu.specs.dareu.protocols.json",
            "VigilWatt.Core.Plugins.Dareu.dareu-catalog.json");
        engine.AllowShapeFallback = false;
        return engine;
    }

    private readonly ProtocolEngine _mouse = CreateReader();

    private static readonly JsonElement Jm = LoadJm();
    private static readonly byte[] StagePrefix = Convert.FromHexString(Jm.GetProperty("stagePrefix").GetString()!);
    private static readonly byte[] RatePrefix = Convert.FromHexString(Jm.GetProperty("ratePrefix").GetString()!);

    private static JsonElement LoadJm()
    {
        using var stream = typeof(DareuPlugin).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Dareu.dareu-catalog.json")!;
        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.GetProperty("jmInput").Clone();
    }

    private static bool TakePair(ref ReadOnlySpan<byte> data, out int value)
    {
        value = default;
        if (data.Length < 2) return false;
        value = data[0];
        bool valid = ((value + data[1]) & byte.MaxValue) == Jm.GetProperty("pairSum").GetInt32();
        data = data[2..];
        return valid;
    }

    internal PointerTelemetry ReadPointer(HidDeviceInfo info, ReadOnlySpan<byte> input, DateTimeOffset now)
    {
        if (!MatchesMouse(info) || input.Length != Jm.GetProperty("size").GetInt32())
            return PointerTelemetry.Empty;
        if (input.StartsWith(StagePrefix))
        {
            var data = input[StagePrefix.Length..];
            if (!TakePair(ref data, out int count) || !TakePair(ref data, out int index)
                || count > Jm.GetProperty("maxStages").GetInt32() || index >= count)
                return PointerTelemetry.Empty;
            return new PointerTelemetry
            {
                DpiLevel = TelemetryValue<int>.Reported(index + 1, now),
                DpiLevelCount = TelemetryValue<int>.Reported(count, now),
            };
        }
        if (!input.StartsWith(RatePrefix)) return PointerTelemetry.Empty;
        var rate = input[RatePrefix.Length..];
        if (!TakePair(ref rate, out int code)
            || !Jm.GetProperty("rateCodes").TryGetProperty(
                code.ToString(System.Globalization.CultureInfo.InvariantCulture), out var hz)
            || !Jm.GetProperty("maxHzByPid").TryGetProperty(info.ProductId.ToString("X4"), out var limit)
            || hz.GetInt32() > limit.GetInt32()) return PointerTelemetry.Empty;
        return new PointerTelemetry { ReportRateSettingHz = TelemetryValue<int>.Reported(hz.GetInt32(), now) };
    }

    internal bool MatchesMouse(HidDeviceInfo info) =>
        info.DevicePath.StartsWith(@"\\?\hid#vid_", StringComparison.OrdinalIgnoreCase)
        && _mouse.Matches(info);

    private (int? Percent, ChargingState Charging, bool Offline)? ReadMouse(TrackedDevice dev, byte[] input)
    {
        if (WritesRevoked || dev.NeedsReprobe || !IsCurrentStatus(dev.Status)) return null;
        var pointer = ReadPointer(dev.Info, input, DateTimeOffset.Now);
        if (pointer.HasAny)
        {
            if (SetPointerTelemetry(dev, pointer))
                VigilWatt.Core.Utils.Log.Info($"达尔优指针更新 {dev.Info.VidPid} 原始={VigilWatt.Core.Utils.Log.Hex(input)}");
            return null;
        }
        var id = new DeviceRef(dev.Status.Id, dev.Info.DevicePath, dev.Info.VendorId, dev.Info.ProductId);
        if (_mouse.Parse(id, dev.Protocol, input) is not { Percent: int level } value) return null;
        if (VigilWatt.Core.Utils.Log.IsEnabled(VigilWatt.Core.Utils.LogLevel.Debug))
            VigilWatt.Core.Utils.Log.Debug($"{Name} 电量 {level}% 原始={VigilWatt.Core.Utils.Log.Hex(input)}");
        return (level, value.Charging, false);
    }

    internal bool HasService(HidDeviceInfo command, IReadOnlyList<HidDeviceInfo> devices)
    {
        if (!MatchesMouse(command) || string.IsNullOrWhiteSpace(command.SerialNumber)) return false;
        var service = _mouse.SpecOf(Jm.GetProperty("serviceSpec").GetString()!)!.Interface;
        return devices.Any(other => other.VendorId == command.VendorId
            && other.ProductId == command.ProductId && other.SerialNumber == command.SerialNumber
            && other.DevicePath.StartsWith(@"\\?\hid#vid_", StringComparison.OrdinalIgnoreCase)
            && service.Matches(other));
    }

    public override Task<IReadOnlyList<DeviceStatus>> AttachAsync(
        IReadOnlyList<HidDeviceInfo> availableDevices, DeviceClaimRegistry claims, bool reconcile = true)
    {
        var verified = availableDevices.Where(info => HasService(info, availableDevices)).ToArray();
        _mouse.Prune(verified);
        return base.AttachAsync(verified, claims, reconcile);
    }

    public override bool IsKnownMatchCandidate(HidDeviceInfo info) => IsCandidate(info);

    protected override bool IsCandidate(HidDeviceInfo info) => MatchesMouse(info);
    protected override string BuildDisplayName(HidDeviceInfo info) =>
        _mouse.DisplayNameOf(info) ?? base.BuildDisplayName(info);

    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
        => ProbeAsync(handle).GetAwaiter().GetResult();

    protected override Task<(string Protocol, int? Percent, ChargingState Charging)?> ProbeAsync(HidDeviceHandle handle)
        => _mouse.ProbeAsync(handle, writesEnabled: false);

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev) => null;

    protected override (int? Percent, ChargingState Charging, bool Offline)? TryParsePassiveInput(
        TrackedDevice dev, byte[] input) => ReadMouse(dev, input);

    public override void Detach()
    {
        base.Detach();
        _mouse.Reset();
    }
}
