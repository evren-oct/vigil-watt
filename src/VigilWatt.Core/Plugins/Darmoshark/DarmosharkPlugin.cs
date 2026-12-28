using System.Text.Json;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Darmoshark;

/// <summary>
/// 功 能： 达摩鲨接收器每轮先确认型号，避免共用接收器串报电量。
/// 2026/12/28 08:32:00 Codex
/// </summary>
public sealed class DarmosharkPlugin : BatteryPluginBase
{
    private sealed record Spec(string Protocol, string Model, ushort Vid, ushort Pid, ushort Page,
        ushort Usage, string Collection, string Maker, string Product, int Input, int Output,
        int Feature, byte OutputId, byte Report, string Bond, string Battery, int Echo, string Disconnected,
        string Mouse, int BondOffset, int PairedOffset, int IdentityOffset, int ReadyOffset, byte Ready, int LevelOffset);

    private static Spec Load()
    {
        using var stream = typeof(DarmosharkPlugin).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Darmoshark.darmoshark-catalog.json")!;
        return JsonSerializer.Deserialize<Spec>(stream)!;
    }

    private static readonly Spec S = Load();
    private static readonly byte[] Bond = Convert.FromHexString(S.Bond);
    private static readonly byte[] Battery = Convert.FromHexString(S.Battery);

    public override string Name => "Darmoshark";
    public override string DisplayName => "达摩鲨";
    public override string DisplayNameEn => "Darmoshark";
    public override DeviceKind Kind => DeviceKind.Mouse;
    public override bool SupportsDiscoveryProbe => true;
    protected override TimeSpan ProbeCooldown => TimeSpan.FromSeconds(12);
    protected override OfflinePolicy Offline { get; } = new() { Silence = TimeSpan.Zero, CountPollFailures = false };
    protected override string BuildDisplayName(HidDeviceInfo info) => $"{DisplayName} {S.Model}";

    protected override bool IsCandidate(HidDeviceInfo info)
        => info.VendorId == S.Vid && info.ProductId == S.Pid && info.UsagePage == S.Page
            && info.Usage == S.Usage && info.InputReportLength == S.Input && info.OutputReportLength == S.Output
            && info.FeatureReportLength == S.Feature && info.OutputReportId == S.OutputId
            && info.DevicePath.Contains(S.Collection, StringComparison.OrdinalIgnoreCase)
            && string.Equals(info.Manufacturer, S.Maker, StringComparison.OrdinalIgnoreCase)
            && string.Equals(info.Product, S.Product, StringComparison.OrdinalIgnoreCase);

    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => operation == ActiveOperation.BatteryRead && IsCandidate(info);

    internal override bool AllowsRequest(HidDeviceInfo info, ActiveOperation operation, HidRequest request)
        => AllowsActiveOperation(info, operation) && request.Length == S.Feature &&
            (request.IsFeature(S.Report, Bond) || request.IsFeature(S.Report, Battery));

    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
        => Read(handle) is int percent ? (S.Protocol, percent, ChargingState.Unknown) : null;

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
        => CanWrite(dev) && Read(dev.Handle) is int percent ? (percent, ChargingState.Unknown) : null;

    private static readonly byte[] Mouse = Convert.FromHexString(S.Mouse);
    private static readonly byte[] Disconnected = Convert.FromHexString(S.Disconnected);

    private static int? Read(HidDeviceHandle handle) => Read(
        command => handle.SetFeature(S.Report, command, ActiveOperation.BatteryRead),
        () => handle.GetFeature(S.Report, ActiveOperation.BatteryRead),
        () => handle.ReadInput(TimeSpan.FromMilliseconds(20)));

    internal static int? Read(Func<byte[], bool> send, Func<byte[]?> receive, Func<byte[]?> input)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        byte[]? Exchange(byte[] command)
        {
            if (timer.ElapsedMilliseconds >= 1000 || !send(command)) return null;
            for (int attempt = 0; attempt < 25 && timer.ElapsedMilliseconds < 1000; attempt++)
            {
                if (input().AsSpan().StartsWith(Disconnected) || timer.ElapsedMilliseconds >= 1000) return null;
                var frame = receive();
                if (frame == null || frame.Length != S.Feature || frame[0] != S.Report ||
                    timer.ElapsedMilliseconds >= 1000) return null;
                if (frame[S.Echo] == command[0]) return frame;
            }
            return null;
        }

        // 三种鼠标共用接收器，先用配对信息覆盖上一轮电量缓存。
        var bond = Exchange(Bond);
        if (bond == null || bond[S.PairedOffset] == 0 || !bond.AsSpan(S.BondOffset).StartsWith(Mouse)) return null;
        var status = Exchange(Battery);
        if (status == null || status[S.ReadyOffset] != S.Ready || !status.AsSpan(S.IdentityOffset).StartsWith(Mouse))
            return null;
        Log.Debug($"达摩鲨 M3 身份及电量应答 原始={Log.Hex(status[..(S.LevelOffset + 1)])}");
        return status[S.LevelOffset] <= 100 ? status[S.LevelOffset] : null;
    }
}
