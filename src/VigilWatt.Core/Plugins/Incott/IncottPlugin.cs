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
    private sealed record Model(byte Code, string Name, string Protocol, string BatteryRead,
        bool AllowBatteryQuery, string Evidence)
    {
        internal bool Verified => BatteryRead == "supported" && !string.IsNullOrWhiteSpace(Evidence);
    }

    private sealed record Spec(bool IdentityQuery, int GuardOffset, byte Guard, Model[] Models, ushort Vid, ushort Pid, ushort Page,
        ushort Usage, string Collection, string Maker, string Product, int Input, int Output,
        int Feature, byte Report, string Identity, string Battery, int Echo, int ModelOffset,
        int OnlineOffset, byte OnlineCode, int LevelOffset, byte LevelMask);

    private static Spec Load()
    {
        using var stream = typeof(IncottPlugin).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Incott.incott-catalog.json")!;
        var spec = JsonSerializer.Deserialize<Spec>(stream, new JsonSerializerOptions
        {
            UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
        }) ?? throw new InvalidDataException();
        if (spec.Models is not { Length: > 0 } ||
            spec.Models.DistinctBy(m => m.Code).Count() != spec.Models.Length ||
            spec.Models.Any(m => string.IsNullOrWhiteSpace(m.Name) || string.IsNullOrWhiteSpace(m.Protocol) ||
                m.BatteryRead is not ("supported" or "unsupported" or "unverified") ||
                (m.AllowBatteryQuery && !m.Verified)) ||
            spec.Feature < 2 || Convert.FromHexString(spec.Identity).Length != spec.Feature - 1 ||
            Convert.FromHexString(spec.Battery).Length != spec.Feature - 1 || Convert.FromHexString(spec.Identity)[0] == Convert.FromHexString(spec.Battery)[0] ||
            new[] { spec.Echo, spec.GuardOffset, spec.ModelOffset, spec.OnlineOffset, spec.LevelOffset }.Any(i => i <= 0 || i >= spec.Feature))
            throw new InvalidDataException("Invalid Incott report");
        return spec;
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
    protected override string BuildDisplayName(HidDeviceHandle handle)
        => _bound.TryGetValue(handle, out var model) ? $"{DisplayName} {model.Name}" : DisplayName;

    protected override bool IsCandidate(HidDeviceInfo info)
        => info.VendorId == S.Vid && info.ProductId == S.Pid && info.UsagePage == S.Page
            && info.Usage == S.Usage && info.InputReportLength == S.Input && info.OutputReportLength == S.Output
            && info.FeatureReportLength == S.Feature && info.OutputReportId == S.Report
            && info.DevicePath.Split('#') is [_, var id, ..] &&
            id.Equals($"VID_{S.Vid:X4}&PID_{S.Pid:X4}{S.Collection.TrimEnd('#')}", StringComparison.OrdinalIgnoreCase)
            && string.Equals(info.Manufacturer, S.Maker, StringComparison.OrdinalIgnoreCase)
            && string.Equals(info.Product, S.Product, StringComparison.OrdinalIgnoreCase);

    private static readonly CapabilitySet BatteryCapability =
        CapabilitySet.Create(
        new Dictionary<DeviceCapability, CapabilityState> { [DeviceCapability.BatteryRead] = CapabilityState.Supported });

    // 许可只属于本次已通过型号检查的句柄，不从接收器 PID 推导。
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<HidDeviceHandle, Model> _bound = new();

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<HidDeviceHandle, object> _reading = new();

    protected override CapabilitySet CapabilitiesOf(HidDeviceHandle handle)
        => _bound.TryGetValue(handle, out var model) && model.Verified ? BatteryCapability : CapabilitySet.Empty;

    protected override bool CanReuseRoute(HidDeviceInfo opened, HidDeviceInfo current)
        => IsCandidate(current) && opened.Version == current.Version && opened.SerialNumber == current.SerialNumber;

    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => operation == ActiveOperation.IdentityQuery && IsCandidate(info) && S.IdentityQuery && S.Models.Any(m => m.AllowBatteryQuery && m.Verified);

    protected override bool AllowsActiveOperation(HidDeviceHandle handle, ActiveOperation operation)
        => AllowsActiveOperation(handle.Info, operation) || (operation == ActiveOperation.BatteryRead &&
            _reading.TryGetValue(handle, out _) && _bound.TryGetValue(handle, out var model) &&
            model.AllowBatteryQuery && IsCandidate(handle.Info) && CapabilitiesOf(handle).Of(DeviceCapability.BatteryRead) == CapabilityState.Supported);

    internal override bool AllowsRequest(HidDeviceInfo info, ActiveOperation operation, HidRequest request)
        => AllowsActiveOperation(info, operation) && request.Length == S.Feature && request.IsFeature(S.Report, Identity);

    internal override bool AllowsRequest(HidDeviceHandle handle, ActiveOperation operation, HidRequest request)
        => AllowsActiveOperation(handle, operation) && request.Length == S.Feature &&
            request.IsFeature(S.Report, operation == ActiveOperation.IdentityQuery ? Identity : Battery);

    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
        => ReadDevice(handle) is int percent && _bound.TryGetValue(handle, out var model)
            ? (model.Protocol, percent, ChargingState.Unknown) : null;

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
    {
        if (!CanWrite(dev)) return null;
        var level = ReadDevice(dev.Handle, () => ReportQueryFailure(dev, false), () => RequestReprobe(dev));
        if (level == null) return null;
        ReportPollAnswered(dev);
        return (level, ChargingState.Unknown);
    }

    private int? ReadDevice(HidDeviceHandle handle, Action? exhausted = null, Action? replaced = null)
    {
        _bound.TryGetValue(handle, out var previous);
        var op = ActiveOperation.IdentityQuery;
        try
        {
            return ReadCore(command => handle.SetFeature(S.Report, command, op),
                () => handle.GetFeature(S.Report, op), Thread.Sleep,
                model =>
                {
                    _bound.GetValue(handle, _ => model);
                    _reading.GetOrCreateValue(handle);
                    op = ActiveOperation.BatteryRead;
                },
                () => { if (handle.IsOperationAllowed(op)) exhausted?.Invoke(); }, () =>
                {
                    _bound.Remove(handle);
                    replaced?.Invoke();
                }, previous);
        }
        finally { _reading.Remove(handle); }
    }

    internal static int? Read(Func<byte[], bool> send, Func<byte[]?> receive, Action<int> wait,
        Action? confirmed = null, Action? exhausted = null, Action? replaced = null)
        => ReadCore(send, receive, wait, _ => confirmed?.Invoke(), exhausted, replaced, null);

    private static int? ReadCore(Func<byte[], bool> send, Func<byte[]?> receive, Action<int> wait,
        Action<Model> confirmed, Action? exhausted, Action? replaced, Model? previous)
    {
        byte[]? Exchange(byte[] command)
        {
            if (!send([.. command])) return null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                wait(attempt == 0 ? 30 : 20);
                var frame = receive();
                if (frame == null || frame.Length != S.Feature || frame[0] != S.Report) return null;
                if (frame[S.Echo] == command[0]) return frame;
            }
            exhausted?.Invoke();
            return null;
        }

        var reply = Exchange(Identity);
        if (reply == null) return null;
        var model = S.Models.SingleOrDefault(m => m.Code == reply[S.ModelOffset]);
        if (reply[S.GuardOffset] != S.Guard || model == null || !model.Verified || !model.AllowBatteryQuery ||
            (previous != null && previous.Code != model.Code))
        {
            // 单次异常不判离线，释放本体并重新探测。
            replaced?.Invoke();
            return null;
        }
        confirmed(model);
        var status = Exchange(Battery);
        if (status == null || status[S.OnlineOffset] != S.OnlineCode) return null;
        int level = status[S.LevelOffset] & S.LevelMask;
        return level <= 100 ? level : null;
    }
}
