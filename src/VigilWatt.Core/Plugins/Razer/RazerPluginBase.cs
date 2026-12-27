using System.Runtime.CompilerServices;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Razer;

/// <summary>
/// 功 能： 雷蛇品牌协议编排，复用同一目录、按已确认的节拍路由不同通道。
/// 2026/12/23 15:31:38 agent
/// </summary>
public abstract class RazerPluginBase : BatteryPluginBase
{
    private readonly object _gate = new();
    private readonly TimeProvider _time;
    private readonly Dictionary<string, long> _lastQuery = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, RateStamp> _radioQueries = new(StringComparer.Ordinal);
    private readonly HashSet<string> _blockedPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConditionalWeakTable<HidDeviceHandle, RazerSession> _sessions = new();

    protected RazerPluginBase() : this(TimeProvider.System) { }

    internal RazerPluginBase(TimeProvider time) => _time = time;

    public override string Name => "Razer";
    protected override string ClaimId => FastGroup ? "Razer:fast" : "Razer:main";
    public override string DisplayName => "雷蛇";
    public override string DisplayNameEn => "RAZER";
    protected abstract bool FastGroup { get; }
    public override bool SupportsDiscoveryProbe => FastGroup;
    protected override TimeSpan ProbeCooldown => FastGroup ? TimeSpan.FromSeconds(8) : base.ProbeCooldown;
    protected override bool NullPercentMeansOffline => false;
    protected override TimeSpan ResolveProbeCooldown(HidDeviceInfo info)
        => Binding(info) is { } binding && binding.Wire.MinPollIntervalMs > 0
            ? TimeSpan.FromMilliseconds(binding.Wire.MinPollIntervalMs) : base.ResolveProbeCooldown(info);
    protected override OfflinePolicy Offline { get; } = new() { CountPollFailures = false };

    private RazerBinding? Binding(HidDeviceInfo info)
    {
        var binding = RazerCatalog.Instance.Resolve(info);
        return binding is not null && binding.Wire.FastDiscovery == FastGroup ? binding : null;
    }

    protected override IReadOnlyCollection<string> SkipPathsForThisPass(IReadOnlyList<HidDeviceInfo> availableDevices)
    {
        // 新增目录按已知 MI 和长度路由；仍有多个同身份集合时不轮流试发。
        var ambiguous = availableDevices
            .Where(info => Binding(info)?.Wire.RequireUniqueCollection == true)
            .GroupBy(info => (info.VendorId, info.ProductId,
                Serial: info.SerialNumber?.Trim().ToUpperInvariant() ?? ""))
            .Select(group => group.Select(info => info.DevicePath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray())
            .Where(groupPaths => groupPaths.Length > 1)
            .SelectMany(groupPaths => groupPaths).ToArray();
        // 同系列双通道同时在场，优先有线；不合并跨 PID 设备身份或历史。
        var pairedReceivers = availableDevices.Where(info => Binding(info)?.Wire.CablePeerPid is { } peer
            && UniqueCablePair(info,
                availableDevices.Where(other => other.VendorId == info.VendorId && other.ProductId == info.ProductId
                    && Binding(other) is not null),
                availableDevices.Where(other => other.VendorId == info.VendorId && other.ProductId == peer
                    && Binding(other) is not null))).Select(info => info.DevicePath);
        lock (_gate) return ambiguous.Concat(pairedReceivers).Concat(_blockedPaths)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    protected override bool IsCandidate(HidDeviceInfo info) => Binding(info) is not null;
    public override bool IsKnownMatchCandidate(HidDeviceInfo info) => Binding(info) is not null;
    protected override bool FeatureOnly(HidDeviceInfo info) => Binding(info)?.Wire.FeatureOnly == true;
    protected override int MinValidPercent(HidDeviceInfo info) => Binding(info)?.Wire.MinPercent ?? 2;
    internal override bool AllowsRequest(HidDeviceInfo info, ActiveOperation operation, HidRequest r)
    {
        if (Binding(info)?.Wire is not { } wire) return false;
        if (r.Kind == HidTransfer.GetInput)
            return wire.Advanced == RazerAdvancedKind.RaceYs && r.Id == 2 && r.Length == info.InputReportLength;
        if (wire.Transport == RazerTransportKind.Feature)
            return r.Id == wire.FeatureReportId && r.Length == wire.Response.Length &&
                (r.Kind == HidTransfer.GetFeature || (r.Kind == HidTransfer.SetFeature &&
                 r.Data.Length == wire.Request.Length));
        return r.Kind == HidTransfer.Output && r.Length == wire.Request.Length && r.Id == info.OutputReportId;
    }

    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => Binding(info)?.Allows(operation) == true;
    protected override CapabilitySet CapabilitiesOf(HidDeviceInfo info)
        => Binding(info)?.Device.Capabilities ?? CapabilitySet.Empty;
    protected override DeviceKind ResolveKind(string protocol)
        => RazerCatalog.Instance.Protocol(protocol)?.Kind ?? DeviceKind.Unknown;
    protected override string BuildDisplayName(HidDeviceInfo info)
    {
        var binding = Binding(info);
        if (binding is null || binding.Wire.PreferHidProduct) return base.BuildDisplayName(info);
        return binding.Device.Model.Length > 0 ? binding.Device.Model : base.BuildDisplayName(info);
    }

    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
    {
        var binding = Binding(handle.Info);
        if (!WritesEnabled || binding is null) return null;
        if (!TryBegin(handle.Info, binding)) return null;
        var session = Session(handle, binding);
        RazerPollResult result;
        try { result = session.Read(probe: true); }
        finally { RememberBlock(handle.Info, session); }
        return result.Attempt == RazerAttempt.Answered && (result.Percent.HasValue || binding.Wire.Advanced == RazerAdvancedKind.Avnera)
            ? (binding.Protocol.Name, result.Percent, result.Charging) : null;
    }

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
    {
        var binding = Binding(dev.Handle.Info);
        if (!CanWrite(dev) || binding is null) return null;
        if (!TryBegin(dev.Handle.Info, binding)) return null;
        var session = Session(dev.Handle, binding);
        RazerPollResult result;
        try { result = session.Read(); }
        finally { RememberBlock(dev.Handle.Info, session); }
        if (result.Attempt == RazerAttempt.Answered)
        {
            ReportPollAnswered(dev);
            return (result.Percent, result.Charging);
        }
        if (result.Attempt == RazerAttempt.NoResponse) ReportPollFailure(dev);
        return null;
    }

    private bool TryBegin(HidDeviceInfo info, RazerBinding binding)
    {
        lock (_gate)
        {
            if (_blockedPaths.Contains(info.DevicePath)) return false;
            if (binding.Wire.MinPollIntervalMs <= 0) return true;
            long now = _time.GetTimestamp();
            if (_lastQuery.TryGetValue(info.DevicePath, out var last)
                && _time.GetElapsedTime(last, now).TotalMilliseconds < binding.Wire.MinPollIntervalMs) return false;
            if (binding.Wire.RadioGroup is { } radio)
            {
                if (_radioQueries.TryGetValue(radio, out var previous)
                    && _time.GetElapsedTime(previous.At, now).TotalMilliseconds
                       < Math.Max(previous.IntervalMs, binding.Wire.MinPollIntervalMs))
                    return false;
                _radioQueries[radio] = new RateStamp(now, binding.Wire.MinPollIntervalMs);
            }
            _lastQuery[info.DevicePath] = now;
            return true;
        }
    }

    private void RememberBlock(HidDeviceInfo info, RazerSession session)
    {
        if (session.Blocked) lock (_gate) _blockedPaths.Add(info.DevicePath);
    }

    internal bool BeginForTest(HidDeviceInfo info) => Binding(info) is { } binding && TryBegin(info, binding);
    private RazerSession Session(HidDeviceHandle handle, RazerBinding binding)
        => _sessions.GetValue(handle, h => new RazerSession(binding, CreatePort(h)));

    private protected virtual IRazerPort CreatePort(HidDeviceHandle handle) => new RazerHidPort(handle);

    public override void ObserveFullEnumeration(IReadOnlyCollection<string> presentPaths, bool isComplete)
    {
        if (!isComplete || presentPaths.Count == 0) return;
        var present = new HashSet<string>(presentPaths, StringComparer.OrdinalIgnoreCase);
        lock (_gate) _blockedPaths.RemoveWhere(path => !present.Contains(path));
    }

    public override void Detach()
    {
        base.Detach();
        _sessions.Clear();
    }

    internal string ClaimIdForTest => ClaimId;
    internal IReadOnlyCollection<string> SkipsForTest(IReadOnlyList<HidDeviceInfo> info) => SkipPathsForThisPass(info);
    internal bool CandidateForTest(HidDeviceInfo info) => IsCandidate(info);
    internal bool OperationForTest(HidDeviceInfo info, ActiveOperation op) => AllowsActiveOperation(info, op);
    private readonly record struct RateStamp(long At, long IntervalMs);
}
