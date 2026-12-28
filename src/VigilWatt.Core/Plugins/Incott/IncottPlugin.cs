using System.Text.Json;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Incott;

/// <summary>
/// 功 能： 因科特接收器每轮先确认型号，避免共用接收器串报电量。
/// 2026/12/28 08:32:00 Codex
/// </summary>
public sealed class IncottPlugin : BatteryPluginBase
{
    private sealed record Spec(string Protocol, string Model, ushort Vid, ushort Pid, ushort Page,
        ushort Usage, string Collection, string Maker, string Product, int Input, int Output,
        int Feature, byte Report, string Identity, string Battery, int Echo, int ModelOffset,
        byte ModelCode, int OnlineOffset, byte OnlineCode, int LevelOffset, byte LevelMask);

    private static Spec Load()
    {
        using var stream = typeof(IncottPlugin).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Incott.incott-catalog.json")!;
        return JsonSerializer.Deserialize<Spec>(stream)!;
    }

    private static readonly Spec S = Load();
    private static readonly byte[] Identity = Convert.FromHexString(S.Identity);
    private static readonly byte[] Battery = Convert.FromHexString(S.Battery);

    public override string Name => "Incott";
    public override string DisplayName => "因科特";
    public override string DisplayNameEn => "INCOTT";
    public override DeviceKind Kind => DeviceKind.Mouse;
    public override bool SupportsDiscoveryProbe => true;
    protected override TimeSpan ProbeCooldown => TimeSpan.FromSeconds(12);
    protected override OfflinePolicy Offline { get; } = new() { Silence = TimeSpan.Zero, CountPollFailures = false };
    protected override string BuildDisplayName(HidDeviceInfo info) => $"{DisplayName} {S.Model}";

    protected override bool IsCandidate(HidDeviceInfo info)
        => info.VendorId == S.Vid && info.ProductId == S.Pid && info.UsagePage == S.Page
            && info.Usage == S.Usage && info.InputReportLength == S.Input && info.OutputReportLength == S.Output
            && info.FeatureReportLength == S.Feature && info.OutputReportId == S.Report
            && info.DevicePath.Contains(S.Collection, StringComparison.OrdinalIgnoreCase)
            && string.Equals(info.Manufacturer, S.Maker, StringComparison.OrdinalIgnoreCase)
            && string.Equals(info.Product, S.Product, StringComparison.OrdinalIgnoreCase);

    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => operation == ActiveOperation.BatteryRead && IsCandidate(info);

    internal override bool AllowsRequest(HidDeviceInfo info, ActiveOperation operation, HidRequest request)
        => AllowsActiveOperation(info, operation) && request.Length == S.Feature &&
            (request.IsFeature(S.Report, Identity) || request.IsFeature(S.Report, Battery));

    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
        => Read(handle) is int percent ? (S.Protocol, percent, ChargingState.Unknown) : null;

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
        => CanWrite(dev) && Read(dev.Handle) is int percent ? (percent, ChargingState.Unknown) : null;

    private static int? Read(HidDeviceHandle handle) => Read(
        command => handle.SetFeature(S.Report, command, ActiveOperation.BatteryRead),
        () => handle.GetFeature(S.Report, ActiveOperation.BatteryRead), Thread.Sleep);

    internal static int? Read(Func<byte[], bool> send, Func<byte[]?> receive, Action<int> wait)
    {
        byte[]? Exchange(byte[] command)
        {
            if (!send(command)) return null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                wait(attempt == 0 ? 30 : 20);
                var frame = receive();
                if (frame == null || frame.Length != S.Feature || frame[0] != S.Report) return null;
                Log.Debug($"因科特 Feature 应答 原始={Log.Hex(frame)}");
                if (frame[S.Echo] == command[0]) return frame;
            }
            return null;
        }

        var model = Exchange(Identity);
        if (model == null || model[S.ModelOffset] != S.ModelCode) return null;
        var status = Exchange(Battery);
        if (status == null || status[S.OnlineOffset] != S.OnlineCode) return null;
        int level = status[S.LevelOffset] & S.LevelMask;
        return level <= 100 ? level : null;
    }
}
