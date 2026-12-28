using System.Text.Json;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.GWolves;

/// <summary>
/// 功 能： 游狼鼠标按已登记身份选择唯一的状态查询，不跨协议试探。
/// 2026/12/28 08:50:00 Codex
/// </summary>
public sealed class GWolvesPlugin : BatteryPluginBase
{
    private sealed record Route(string Protocol, string Command, int Wait, string Format);
    private sealed record Layout(string[] Headers, string Mask, int Level, int Charge);
    private sealed record Catalog(int Vendor, int Page, int Usage, int Length, byte Report,
        Dictionary<string, string[]> Devices, Dictionary<string, Route> Routes,
        Dictionary<string, Layout> Formats, byte Charging, byte Discharging);
    private sealed record Device(string Model, Route Route, Layout Layout, byte[] Payload, byte[][] Headers, byte[] Mask);

    private static Catalog Load()
    {
        using var file = typeof(GWolvesPlugin).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.GWolves.gwolves-catalog.json")!;
        return JsonSerializer.Deserialize<Catalog>(file)!;
    }

    private static readonly Catalog S = Load();
    private static readonly Dictionary<ushort, Device> Devices = S.Devices.ToDictionary(
        item => Convert.ToUInt16(item.Key, 16), item =>
        {
            var route = S.Routes[item.Value[1]];
            var layout = S.Formats[route.Format];
            var payload = new byte[S.Length - 1];
            Convert.FromHexString(route.Command).CopyTo(payload, 0);
            return new Device(item.Value[0], route, layout, payload,
                layout.Headers.Select(h => Convert.FromHexString(h)).ToArray(), Convert.FromHexString(layout.Mask));
        });

    public override string Name => "GWolves";
    public override string DisplayName => "游狼";
    public override string DisplayNameEn => "G-Wolves";
    public override DeviceKind Kind => DeviceKind.Mouse;
    public override bool SupportsDiscoveryProbe => true;
    protected override TimeSpan ProbeCooldown => TimeSpan.FromSeconds(12);
    protected override OfflinePolicy Offline { get; } = new() { Silence = TimeSpan.Zero, CountPollFailures = false };
    protected override string BuildDisplayName(HidDeviceInfo info) => $"{DisplayNameEn} {Devices[info.ProductId].Model}";

    protected override bool IsCandidate(HidDeviceInfo info)
        => info.VendorId == S.Vendor && Devices.ContainsKey(info.ProductId) && info.UsagePage == S.Page
            && info.Usage == S.Usage && info.FeatureReportLength == S.Length;
    public override bool IsKnownMatchCandidate(HidDeviceInfo info) => IsCandidate(info);
    protected override bool CanReuseRoute(HidDeviceInfo opened, HidDeviceInfo current)
        => IsCandidate(current) && opened.SerialNumber == current.SerialNumber;
    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => operation == ActiveOperation.BatteryRead && IsCandidate(info);
    internal override bool AllowsRequest(HidDeviceInfo info, ActiveOperation operation, HidRequest request)
        => AllowsActiveOperation(info, operation) && request.Length == S.Length
            && request.IsFeature(S.Report, Devices[info.ProductId].Payload);

    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
        => Read(handle) is { } result ? (Devices[handle.Info.ProductId].Route.Protocol, result.Percent, result.Charging) : null;
    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
        => CanWrite(dev) ? Read(dev.Handle) : null;

    private static (int? Percent, ChargingState Charging)? Read(HidDeviceHandle handle)
    {
        var device = Devices[handle.Info.ProductId];
        if (!handle.SetFeature(S.Report, device.Payload, ActiveOperation.BatteryRead)) return null;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            Thread.Sleep(device.Route.Wait);
            var frame = handle.GetFeature(S.Report, ActiveOperation.BatteryRead);
            if (frame == null) return null;
            if (Parse(handle.Info.ProductId, frame) is not { } value) continue;
            Log.InfoOnChange($"gwolves:{handle.Info.DevicePath}", $"{value.Percent}/{value.Charging}",
                $"游狼 {device.Model} 电量={value.Percent}% 充电={value.Charging} 原始={Log.Hex(frame[..(device.Layout.Level + 1)])}");
            return value;
        }
        return null;
    }

    internal static (int? Percent, ChargingState Charging)? Parse(ushort pid, byte[] frame)
    {
        if (!Devices.TryGetValue(pid, out var device) || frame.Length != S.Length || frame[0] != S.Report) return null;
        bool matches = device.Headers.Any(header =>
        {
            for (int i = 0; i < header.Length; i++)
                if ((frame[i + 1] & device.Mask[i]) != header[i]) return false;
            return true;
        });
        if (!matches) return null;
        byte level = frame[device.Layout.Level], charge = frame[device.Layout.Charge];
        if (level is < 1 or > 100 || (charge != S.Charging && charge != S.Discharging)) return null;
        return (level, ChargingStateMap.FromChargingFlag(charge == S.Charging, level));
    }
}
