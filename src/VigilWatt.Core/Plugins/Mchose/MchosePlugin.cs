using System.Collections.Concurrent;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Compx;
using VigilWatt.Core.Plugins.Protocol;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Mchose;

/// <summary>
/// 功 能： 迈从 (MCHOSE) 2.4G 插件；身份由 MchoseIdentityResolver 决定，协议由注册表分派。
/// 2026/10/06 15:53:36 xliu
/// 帧结构见 docs/hardware/brands/mchose.md；身份规则见 docs/architecture/mchose-vendor-identity-plan.md。
/// </summary>
public sealed class MchosePlugin : BatteryPluginBase
{
    private const string SettingsKey = "Mchose";
    private const string ProtocolKeyboardV1 = "keyboard-v1";
    private const string ProtocolKeyboardV3 = "keyboard-v3";
    private const string ProtocolMouseV2 = "mouse-v2";
    private const string Protocol0x4D = Mchose0x4DCodec.ProtocolName;
    private const byte InvalidPercentFloor = MchoseV1Codec.InvalidPercentFloor;

    private static ProtocolEngine Engine => MchoseSpecs.Engine;

    public override string Name => SettingsKey;
    public override string DisplayName => "迈从";
    public override string DisplayNameEn => "MCHOSE";
    public override DeviceKind Kind => DeviceKind.Unknown;

    protected override bool SupportsPassiveListen => true;
    public override bool SupportsDiscoveryProbe => true;
    protected override TimeSpan ProbeCooldown => TimeSpan.FromSeconds(10);

    protected override OfflinePolicy Offline { get; } = new()
    {
        Silence = TimeSpan.Zero,
        CountPollFailures = false,
    };

    private readonly MchoseIdentityResolver _resolver = MchoseIdentityResolver.Default;
    private readonly MchoseIdentityCache _cache = new();
    private readonly MchoseKeyboardV3Handler _keyboardV3 = new();

    private readonly ConcurrentDictionary<long, ConnectionKind> KnownProbeConnection = new();
    private readonly ConcurrentDictionary<long, bool> _pushOnly = new();
    private readonly ConcurrentDictionary<long, int> PointerProbeAttempts = new();

    protected override TimeSpan ResolveProbeCooldown(HidDeviceInfo info)
        => Resolve(info).Family is MchoseProtocolFamily.MouseA5 or MchoseProtocolFamily.K7Ultra
            ? TimeSpan.FromSeconds(30)
            : base.ResolveProbeCooldown(info);

    protected override bool IsCandidate(HidDeviceInfo info) => Resolve(info).Claimable;

    protected override int MinValidPercent(HidDeviceInfo info)
        => MchoseProtocolRegistry.Of(Resolve(info).Protocol)?.Handler switch
        {
            MchoseProtocolHandler.K7Ultra => 1,
            MchoseProtocolHandler.MouseA5 => 0,
            _ => base.MinValidPercent(info),
        };

    internal (string Protocol, int? Percent, ChargingState Charging)? ProbeForTest(HidDeviceHandle handle)
    {
        AuthorizeHandle(handle, handle.Info, null);
        return Probe(handle);
    }

    internal string DeviceIdForTest(HidDeviceInfo info) => BuildDeviceId(info);

    internal string DisplayNameForTest(HidDeviceInfo info) => BuildDisplayName(info);

    internal string DisplayNameForTest(HidDeviceHandle handle) => BuildDisplayName(handle);

    internal MchoseResolution ResolveForTest(HidDeviceInfo info) => Resolve(info);

    internal MchoseIdentityCache CacheForTest => _cache;

    internal ReceiverIdentity? ReceiverIdentityForTest(HidDeviceInfo info) => ReceiverIdentityOf(info);

    internal bool ApplyIdentityForTest(DeviceStatus status, HidDeviceInfo info)
        => ApplyIdentity(status, info);

    internal bool ApplyIdentityForTest(DeviceStatus status, HidDeviceHandle handle)
        => ApplyIdentity(status, handle);

    /// <summary>纯静态身份解析；会话内自报身份必须走句柄重载。</summary>
    private MchoseResolution Resolve(HidDeviceInfo info)
        => _resolver.Resolve(info);

    /// <summary>自报身份从当前会话缓存补进来；同路径新会话看不到旧值。</summary>
    private MchoseResolution Resolve(HidDeviceHandle handle)
    {
        var info = handle.Info;
        MchoseReportedIdentity? reported = _cache.TryGetReported(handle, out var cached)
            ? cached
            : null;
        var resolution = _resolver.Resolve(info, reported);

        if (resolution.State == MchoseResolutionState.SharedFingerprint
            && _cache.TryGetProtocol(handle, out var protocol)
            && string.Equals(protocol, resolution.Protocol, StringComparison.Ordinal))
        {
            var model = MchoseIdentityLedger.Model(resolution.ModelId);
            return resolution with
            {
                State = MchoseResolutionState.ReportedModel,
                Confidence = MchoseConfidence.Reported,
                Capabilities = model?.Capabilities ?? CapabilitySet.Empty,
                ActiveOperations = model?.ActiveOperations ?? new HashSet<ActiveOperation>(),
                AllowsCapabilityQuery = true,
            };
        }
        return resolution;
    }

    protected override DeviceKind ResolveKind(string protocol)
        => MchoseProtocolRegistry.KindOf(protocol);

    internal override bool AllowsRequest(HidDeviceHandle handle, ActiveOperation operation, HidRequest r)
    {
        var resolution = Resolve(handle);
        var info = handle.Info;
        var data = r.Data.Span;
        if (resolution.Protocol == "mchose-k7-ultra")
            return r.Length == MchoseK7UltraCodec.ResponseLength &&
                r.IsFeature(MchoseK7UltraCodec.ReportId, MchoseK7UltraCodec.BuildBatteryQueryPayload());
        if (resolution.Protocol == "mouse-a5")
            return r.Length == MchoseA5Codec.PayloadLength + 1 &&
                r.IsFeature(MchoseA5Codec.ReportId, MchoseA5Codec.BuildBatteryQueryPayload());
        if (r.Kind != HidTransfer.Output) return false;
        if (resolution.Protocol == ProtocolKeyboardV1)
            return r.IsOutput(MchoseV1Codec.BuildFrame(operation == ActiveOperation.IdentityQuery
                ? MchoseV1Codec.SessionCmd : MchoseV1Codec.BatteryQueryCmd, 1));
        if (resolution.Protocol == ProtocolMouseV2)
            return r.IsOutput(MchoseMouseCodec.BuildPokeFrame(info.OutputReportLength));
        if (resolution.Protocol == Protocol0x4D)
        {
            if (operation == ActiveOperation.RateRead) return r.IsOutput(Mchose0x4DCodec.BuildPerformanceQuery());
            if (operation == ActiveOperation.DpiRead)
                return data.Length == Mchose0x4DCodec.FrameLength && data[9] <= Mchose0x4DCodec.DirectionY &&
                    r.IsOutput(Mchose0x4DCodec.BuildDpiQuery(data[8], data[9]));
            return r.IsOutput(Mchose0x4DCodec.BuildDeviceInfoQuery());
        }
        if (resolution.Protocol == ProtocolKeyboardV3)
        {
            var spec = MchoseKeyboardV3Handler.Spec;
            if (data.Length != spec.FrameLength) return false;
            if (KeyboardV3FlagsOf(resolution) is byte flags ? data[2] != flags :
                !KeyboardV3FlagsCandidatesOf(resolution).Contains(data[2])) return false;
            return r.IsOutput(Mchose0x4DFrame.Build(
                spec.ReportId, spec.Version, spec.IdentityCommand, data[2], data[7]));
        }
        if (resolution.Protocol is { } protocol && Engine.SpecOf(protocol)?.Active is { } active)
            return QueryRunner.BuildFrame(active.Query, info.OutputReportId, info.OutputReportLength) is { } frame &&
                r.IsOutput(frame);
        return operation == ActiveOperation.IdentityQuery && (r.IsOutput(Mchose0x4DCodec.BuildDeviceInfoQuery()) ||
            r.IsOutput(MchoseV1Codec.BuildFrame(MchoseV1Codec.SessionCmd, 1)));
    }

    protected override bool AllowsActiveOperation(
        HidDeviceHandle handle, ActiveOperation operation)
    {
        var resolution = Resolve(handle);
        if (operation == ActiveOperation.IdentityQuery)
            return MchoseActiveQueryPolicy.AllowsIdentityQuery(resolution)
                   || MchoseActiveQueryPolicy.AllowsSharedIdentityProbe(resolution)
                   || MchoseActiveQueryPolicy.Allows(resolution, ProtocolKeyboardV1, operation);
        return resolution.Protocol is { } protocol
               && MchoseActiveQueryPolicy.Allows(resolution, protocol, operation);
    }

    internal override IReadOnlyList<DeviceOwnershipCandidate> CreateOwnershipCandidates(
        HidDeviceInfo info)
        => CompxSharedIdentity.IsSharedFingerprint(info) && IsCandidate(info)
            ? [new DeviceOwnershipCandidate(
                Name, CompxSharedIdentity.KeyOf(info), OwnershipMatchKind.SharedSession,
                "compx-shared", 2)]
            : base.CreateOwnershipCandidates(info);

    protected override TelemetryValue<ConnectionKind> ConnectionOfProbe(HidDeviceHandle handle)
    {
        if (KnownProbeConnection.TryGetValue(handle.SessionId, out var probed))
            return ProbeReported(probed);
        var resolution = Resolve(handle.Info);
        return resolution.State == MchoseResolutionState.ExactTransport
               && resolution.TransportId is not null
            ? TelemetryValue<ConnectionKind>.Inferred(ConnectionKind.Wireless24G, DateTimeOffset.Now)
            : TelemetryValue<ConnectionKind>.Unknown;
    }

    protected override CapabilitySet CapabilitiesOf(HidDeviceInfo info)
    {
        var resolution = Resolve(info);
        return resolution.Claimable ? resolution.Capabilities : CapabilitySet.Empty;
    }

    protected override CapabilitySet CapabilitiesOf(HidDeviceHandle handle)
    {
        var resolution = Resolve(handle);
        return resolution.Claimable ? resolution.Capabilities : CapabilitySet.Empty;
    }

    protected override void FillIdentitySnapshot(DeviceStatus status, HidDeviceInfo info)
        => ApplyIdentity(status, info);

    protected override void FillIdentitySnapshot(DeviceStatus status, HidDeviceHandle handle)
        => ApplyIdentity(status, handle);

    private bool ApplyIdentity(DeviceStatus status, HidDeviceInfo info)
        => ApplyIdentity(status, Resolve(info), null, info);

    private bool ApplyIdentity(DeviceStatus status, HidDeviceHandle handle)
        => ApplyIdentity(status, Resolve(handle), handle, handle.Info);

    private bool ApplyIdentity(
        DeviceStatus status, MchoseResolution resolution, HidDeviceHandle? handle, HidDeviceInfo info)
    {
        bool changed = false;
        bool resolved = resolution.Claimable && resolution.State != MchoseResolutionState.ReportedUnresolved;
        bool protocolChanged = resolved
            && !string.IsNullOrEmpty(resolution.Protocol)
            && !string.Equals(status.Protocol, resolution.Protocol, StringComparison.Ordinal);
        if (resolved)
        {
            if (protocolChanged)
            {
                status.Protocol = resolution.Protocol!;
                changed = true;
            }
            if (!SameCapabilities(status.Capabilities, resolution.Capabilities))
            {
                status.Capabilities = resolution.Capabilities;
                changed = true;
            }
        }
        else if (status.Capabilities != CapabilitySet.Empty)
        {
            status.Capabilities = CapabilitySet.Empty;
            changed = true;
        }
        if (!resolved && !string.IsNullOrEmpty(status.Protocol))
        {
            status.Protocol = "";
            protocolChanged = true;
            changed = true;
        }
        if (protocolChanged && status.Pointer.HasAny)
        {
            status.Pointer = PointerTelemetry.Empty;
            changed = true;
        }

        if (handle is not null && TryGetIdentity(handle, out var identity))
        {
            var reported = identity.ToReportedIdentity();
            if (status.Reported is { IsValid: true } old && reported is { IsValid: true } next
                && !old.SameDevice(next))
            {
                status.BodyGeneration++;
                status.BatteryPercent = null;
                status.BatterySample = 0;
                status.BatterySampleAt = default;
                status.LastUpdated = default;
                status.Charging = ChargingState.Unknown;
                status.Connection = TelemetryValue<ConnectionKind>.Unknown;
                status.Pointer = PointerTelemetry.Empty;
                status.Name = BuildDisplayName(handle);
            }
            var merged = ReportedIdentity.Merge(status.Reported, reported);
            if (merged != status.Reported)
            {
                status.Reported = merged;
                changed = true;
            }
        }

        if (ReceiverIdentityOf(info) is { } receiver)
        {
            var merged = ReceiverIdentity.Merge(status.Receiver, receiver);
            if (merged != status.Receiver)
            {
                status.Receiver = merged;
                changed = true;
            }
        }

        return changed;
    }

    private static bool SameCapabilities(CapabilitySet left, CapabilitySet right)
        => left.Declared.Count == right.Declared.Count
           && left.Declared.All(pair =>
               right.Declared.TryGetValue(pair.Key, out var state) && state == pair.Value);

    private bool TryGetIdentity(HidDeviceHandle handle, out MchoseDeviceIdentity identity)
    {
        identity = default;
        if (!_cache.TryGetReported(handle, out var reported)) return false;
        var model = MchoseIdentityLedger.TryGetModelByDevicePid(reported.VendorId, reported.ProductId,
            out var found)
            ? found.Model
            : "";
        identity = MchoseDeviceIdentity.FromUsb(handle.Info).WithReported(
            reported.VendorId, reported.ProductId, model);
        return true;
    }

    private static ReceiverIdentity? ReceiverIdentityOf(HidDeviceInfo info)
        => MchoseDeviceCatalog.TryGetTransport(info.VendorId, info.ProductId, out var transport)
           && !string.IsNullOrWhiteSpace(transport.Role)
            ? new ReceiverIdentity(transport.Role, Family: null,
                DisplayName: null, IconKey: null)
            : null;

    protected override string BuildDisplayName(HidDeviceInfo info)
        => DisplayNameFor(Resolve(info), info, ackModel: null);

    protected override string BuildDisplayName(HidDeviceHandle handle)
    {
        var resolution = Resolve(handle);
        string? ackModel = resolution.State == MchoseResolutionState.SharedFingerprint
            && _cache.TryGetModel(handle, out var cached)
            ? cached
            : null;
        return DisplayNameFor(resolution, handle.Info, ackModel);
    }

    /// <summary>两个重载共用，避免只改一处让显示名漂移；ExactTransport 用 transport 的官方显示名。</summary>
    private static string DisplayNameFor(MchoseResolution resolution, HidDeviceInfo info, string? ackModel)
    {
        if (resolution.State is MchoseResolutionState.ReportedUnresolved
            or MchoseResolutionState.SharedFingerprint)
            return ackModel ?? OfficialProductName(info);
        if (resolution.Model.Length > 0) return resolution.Model;
        if (resolution.State == MchoseResolutionState.ExactTransport
            && resolution.TransportDisplayName.Length > 0)
            return resolution.TransportDisplayName;
        return OfficialProductName(info);
    }

    private static string OfficialProductName(HidDeviceInfo info)
    {
        var product = info.Product.Trim();
        return product.Length > 0 ? product : info.VidPid;
    }

    /// <summary>K7 同 SN 的 0xFF01 / 0xFF0B 归一到同一设备 ID；身份规则不变。</summary>
    protected override string BuildDeviceId(HidDeviceInfo info)
        => Resolve(info) is { Family: MchoseProtocolFamily.K7Ultra, State: MchoseResolutionState.ExactModel, ModelId: { } modelId }
           && MchoseIdentityLedger.HasMultipleDeviceInterfaces(modelId, info.VendorId, info.ProductId)
           && !string.IsNullOrWhiteSpace(info.SerialNumber)
            ? $"{Name.ToLowerInvariant()}:k7:{info.SerialNumber}"
            : base.BuildDeviceId(info);

    public override async Task<IReadOnlyList<DeviceStatus>> AttachAsync(
        IReadOnlyList<HidDeviceInfo> availableDevices, DeviceClaimRegistry claims, bool reconcile = true)
    {
        if (availableDevices.Count > 0) Engine.Prune(availableDevices);
        var attached = await base.AttachAsync(availableDevices, claims, reconcile).ConfigureAwait(false);
        var alive = ActiveSessionIds.ToHashSet();
        PruneFlags(KnownProbeConnection, alive);
        PruneFlags(_pushOnly, alive);
        PruneFlags(PointerProbeAttempts, alive);
        _cache.Prune(alive);
        return attached;
    }

    private static void PruneFlags<T>(ConcurrentDictionary<long, T> map, HashSet<long> alive)
    {
        foreach (var key in map.Keys.Where(key => !alive.Contains(key)).ToList())
            map.TryRemove(key, out _);
    }

    public override void Detach()
    {
        _cache.Clear();
        KnownProbeConnection.Clear();
        _pushOnly.Clear();
        PointerProbeAttempts.Clear();
        Engine.Reset();
        base.Detach();
    }

    private const string LogKey0x4DNoPermit = "0x4d-no-permit";
    private const string LogKey0x4DUnverified = "0x4d-unverified";
    private const string LogKey0x4DSilent = "0x4d-silent";
    private const string LogKey0x4DAsleep = "0x4d-asleep";
    private const string LogKeyKbV1Silent = "kbv1-silent";
    private const string LogKeyKbV1ModelUnknown = "kbv1-model-unknown";
    private const string LogKeyMouseSilent = "mouse-silent";
    private const string LogKeyMousePokeFail = "mouse-poke-fail";

    private static string LogKey(HidDeviceHandle handle, string what) => $"{handle.Info.DevicePath}|{what}";

    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
    {
        var resolution = Resolve(handle);
        if (!resolution.Claimable || resolution.Protocol is null) return null;

        if (resolution.State == MchoseResolutionState.SharedFingerprint)
        {
            var shared = TryKeyboardV1(handle, requireKnownModel: true);
            if (shared == null) return null;
            _cache.SetProtocol(handle, ProtocolKeyboardV1);
            return (ProtocolKeyboardV1, shared.Value.Percent, shared.Value.Charging);
        }

        if (resolution.State == MchoseResolutionState.Pending)
        {
            var pendingRead = ProbeIdentityOnly(handle, resolution);
            return (resolution.Protocol, pendingRead?.Percent, pendingRead?.Charging ?? ChargingState.Unknown);
        }

        if (resolution.State == MchoseResolutionState.ReportedUnresolved)
            return (resolution.Protocol, null, ChargingState.Unknown);

        if (resolution.State is MchoseResolutionState.Unknown
            or MchoseResolutionState.Ambiguous)
            return null;

        var probed = ProbeByProtocol(handle, resolution);
        if (probed is not null) return probed;

        // ExactTransport 必须建行；协议没回读数也不能让设备整行消失。
        return resolution.State == MchoseResolutionState.ExactTransport
            ? (resolution.Protocol, null, ChargingState.Unknown)
            : null;
    }

    private (string Protocol, int? Percent, ChargingState Charging)? ProbeByProtocol(
        HidDeviceHandle handle, MchoseResolution resolution)
        => MchoseProtocolRegistry.Of(resolution.Protocol)?.Handler switch
        {
            MchoseProtocolHandler.KeyboardV1 => KeyboardV1(handle),
            MchoseProtocolHandler.KeyboardV3 => ProbeKeyboardV3(handle, resolution),
            MchoseProtocolHandler.Mouse4D => Try0x4D(handle, requireReading: false, resolution),
            MchoseProtocolHandler.MouseV2 => TryMouseV2(handle, resolution),
            MchoseProtocolHandler.CzBlock
                or MchoseProtocolHandler.Gmouse
                or MchoseProtocolHandler.HeadsetV9
                or MchoseProtocolHandler.HeadsetX9 => TrySpec(handle, resolution),
            MchoseProtocolHandler.MouseA5 => ProbeA5(handle, resolution),
            MchoseProtocolHandler.K7Ultra => ProbeK7(handle, resolution),
            _ => null,
        };

    private (string Protocol, int? Percent, ChargingState Charging)? KeyboardV1(HidDeviceHandle handle)
        => TryKeyboardV1(handle, requireKnownModel: false) is { } read
            ? (ProtocolKeyboardV1, read.Percent, read.Charging)
            : null;

    private (string Protocol, int? Percent, ChargingState Charging)? ProbeIdentityOnly(
        HidDeviceHandle handle, MchoseResolution resolution)
        => MchoseProtocolRegistry.Of(resolution.Protocol)?.Handler switch
        {
            MchoseProtocolHandler.KeyboardV3 => ProbeKeyboardV3(handle, resolution, identityOnly: true),
            MchoseProtocolHandler.Mouse4D => Try0x4D(handle, requireReading: false, resolution),
            MchoseProtocolHandler.K7Ultra => ProbeK7(handle, resolution, identityOnly: true),
            _ => null,
        };

    private (string Protocol, int? Percent, ChargingState Charging)? ProbeKeyboardV3(
        HidDeviceHandle handle, MchoseResolution resolution, bool identityOnly = false)
    {
        if (!MchoseActiveQueryPolicy.AllowsIdentityQuery(resolution)
            && !MchoseActiveQueryPolicy.Allows(resolution, ProtocolKeyboardV3))
            return null;

        var read = QueryKeyboardV3(handle, resolution);
        if (read is not { } value) return null;
        var updated = RememberReported(handle, value.VendorId, value.ProductId);
        KnownProbeConnection[handle.SessionId] = value.Connection;
        if (!string.Equals(updated.Protocol, ProtocolKeyboardV3, StringComparison.Ordinal)) return null;
        if (identityOnly && updated.State != MchoseResolutionState.ReportedModel) return null;
        return (ProtocolKeyboardV3, value.Percent, value.Charging);
    }

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
    {
        var resolution = Resolve(dev.Handle);
        if (!resolution.Claimable) return null;
        if (!CanWrite(dev) || _pushOnly.ContainsKey(dev.Handle.SessionId)) return null;

        if (resolution.State == MchoseResolutionState.Pending)
            return PollIdentityOnly(dev, resolution);
        if (resolution.State == MchoseResolutionState.ReportedUnresolved)
            return null;

        return MchoseProtocolRegistry.Of(resolution.Protocol)?.Handler switch
        {
            MchoseProtocolHandler.Mouse4D => Poll0x4D(dev, resolution),
            MchoseProtocolHandler.MouseA5 => PollA5(dev, resolution),
            MchoseProtocolHandler.K7Ultra => PollK7(dev, resolution),
            MchoseProtocolHandler.KeyboardV3 => PollKeyboardV3(dev, resolution),
            MchoseProtocolHandler.KeyboardV1 => PollKeyboardV1Tracked(dev),
            MchoseProtocolHandler.CzBlock
                or MchoseProtocolHandler.Gmouse
                or MchoseProtocolHandler.HeadsetV9
                or MchoseProtocolHandler.HeadsetX9 => PollSpec(dev, resolution),
            MchoseProtocolHandler.MouseV2 => null,
            _ => null,
        };
    }

    private (int? Percent, ChargingState Charging)? PollIdentityOnly(
        TrackedDevice dev, MchoseResolution resolution)
        => MchoseProtocolRegistry.Of(resolution.Protocol)?.Handler switch
        {
            MchoseProtocolHandler.KeyboardV3 => PollKeyboardV3(dev, resolution, identityOnly: true),
            MchoseProtocolHandler.Mouse4D => Poll0x4D(dev, resolution, pending: true),
            MchoseProtocolHandler.K7Ultra => PollK7(dev, resolution, identityOnly: true),
            _ => null,
        };

    private (int? Percent, ChargingState Charging)? PollKeyboardV3(
        TrackedDevice dev, MchoseResolution resolution, bool identityOnly = false)
    {
        if (!MchoseActiveQueryPolicy.AllowsIdentityQuery(resolution)
            && !MchoseActiveQueryPolicy.Allows(resolution, ProtocolKeyboardV3))
            return null;
        var read = QueryKeyboardV3(dev.Handle, resolution);
        if (read is not { } value)
        {
            if (!identityOnly) ReportPollFailure(dev);
            return null;
        }
        ReportPollAnswered(dev);
        var updated = RememberReported(dev.Handle, value.VendorId, value.ProductId);
        KnownProbeConnection[dev.Handle.SessionId] = value.Connection;
        PublishIdentity(dev);
        if (updated.State == MchoseResolutionState.ReportedUnresolved) return null;
        if (!string.Equals(updated.Protocol, ProtocolKeyboardV3, StringComparison.Ordinal)) return null;
        if (identityOnly && updated.State != MchoseResolutionState.ReportedModel) return null;
        SetConnection(dev, value.Connection);
        return (value.Percent, value.Charging);
    }

    private MchoseKeyboardV3Reading? QueryKeyboardV3(HidDeviceHandle handle, MchoseResolution resolution)
    {
        var operation = resolution.State == MchoseResolutionState.Pending
            ? ActiveOperation.IdentityQuery : ActiveOperation.BatteryRead;
        if (KeyboardV3FlagsOf(resolution) is { } flags)
            return _keyboardV3.TryQuery(handle, flags, operation);

        foreach (var candidate in KeyboardV3FlagsCandidatesOf(resolution))
        {
            var read = _keyboardV3.TryQuery(handle, candidate, operation, out bool canContinue);
            if (read is not null) return read;
            if (!canContinue) return null;
        }
        return null;
    }

    private static byte? KeyboardV3FlagsOf(MchoseResolution resolution)
        => MchoseIdentityLedger.Model(resolution.ModelId)?.KeyboardV3Flags;

    private static byte[] KeyboardV3FlagsCandidatesOf(MchoseResolution resolution)
        => MchoseIdentityLedger.Transport(resolution.TransportId)?.KeyboardV3FlagsCandidates ?? [];

    private (int? Percent, ChargingState Charging)? PollKeyboardV1Tracked(TrackedDevice dev)
    {
        var read = PollKeyboardV1(dev);
        if (read.HasValue) ReportPollAnswered(dev);
        else ReportPollFailure(dev);
        return read;
    }

    private void PublishIdentity(TrackedDevice dev)
    {
        var before = dev.Status.BodyGeneration;
        if (!ApplyIdentity(dev.Status, dev.Handle)) return;
        if (before != dev.Status.BodyGeneration)
        {
            dev.Filter = CreateFilter(null, dev.Info);
            dev.OfflineRequested = dev.ConfirmRequested = dev.HandshakeSent = false;
            dev.OfflineCandidateSince = default;
            dev.LastPointerPushTicks = 0;
            dev.ConsecutiveFailures = 0;
            dev.Protocol = dev.Status.Protocol;
        }
        RaiseStatusPushed(dev.Status);
    }

    private MchoseResolution RememberReported(HidDeviceHandle handle, ushort vendorId, ushort productId)
    {
        var info = handle.Info;
        var reported = new MchoseReportedIdentity(vendorId, productId);
        bool changed = !_cache.TryGetReported(handle, out var previous) || previous != reported;
        if (changed)
        {
            KnownProbeConnection.TryRemove(handle.SessionId, out _);
            _cache.ForgetProtocol(handle);
            _cache.ForgetModel(handle);
            PointerProbeAttempts.TryRemove(handle.SessionId, out _);
            _pushOnly.TryRemove(handle.SessionId, out _);
        }
        _cache.SetReported(handle, reported);

        if (MchoseIdentityLedger.TryGetModelByDevicePid(vendorId, productId, out var model)
            && model.IsActive)
            _cache.SetProtocol(handle, model.Protocol);

        var resolution = Resolve(handle);
        if (changed)
        {
            Log.Info($"迈从身份: 自报={vendorId:X4}:{productId:X4} " +
                     $"型号={(resolution.Model.Length == 0 ? "(未收录)" : resolution.Model)} " +
                     $"状态={resolution.State} 枚举={info.VidPid}");
        }
        return resolution;
    }

    private (string Protocol, int? Percent, ChargingState Charging)? TrySpec(
        HidDeviceHandle handle, MchoseResolution resolution)
    {
        var spec = resolution.Protocol is null ? null : Engine.SpecOf(resolution.Protocol);
        if (spec is null || !spec.Interface.Matches(handle.Info)) return null;

        var activeAllowed = MchoseActiveQueryPolicy.Allows(resolution, spec.Name);
        var reading = Engine.ProbeAsync(handle, spec, IsWritesEnabled(SettingsKey), activeAllowed)
            .GetAwaiter().GetResult();
        if (reading is not { } value) return null;

        return resolution.Family == MchoseProtocolFamily.CzBlock
            ? (value.Protocol, MchoseSpecs.ResolveFull(value.Percent, value.Charging).Percent,
                MchoseSpecs.ResolveFull(value.Percent, value.Charging).Charging)
            : value;
    }

    private (int? Percent, ChargingState Charging)? PollSpec(
        TrackedDevice dev, MchoseResolution resolution)
    {
        var outcome = Engine.Poll(dev.Handle, RefOf(dev), dev.Protocol, IsWritesEnabled(SettingsKey),
            activeAllowed: MchoseActiveQueryPolicy.Allows(resolution, dev.Protocol));
        if (outcome.Attempt == PollAttempt.Answered) ReportPollAnswered(dev);
        else if (CountsAsPollFailure(outcome.Attempt)) ReportPollFailure(dev);
        else return null;

        return resolution.Family == MchoseProtocolFamily.CzBlock
            ? MchoseSpecs.ResolveFull(outcome.Percent, outcome.Charging)
            : (outcome.Percent, outcome.Charging);
    }

    internal static bool CountsAsPollFailure(PollAttempt attempt) => attempt == PollAttempt.NoResponse;

    private static DeviceRef RefOf(TrackedDevice dev)
        => new(dev.Status.Id, dev.Info.DevicePath, dev.Info.VendorId, dev.Info.ProductId);

    private (string Protocol, int? Percent, ChargingState Charging)? ProbeA5(
        HidDeviceHandle handle, MchoseResolution resolution)
    {
        if (!MchoseActiveQueryPolicy.Allows(resolution, "mouse-a5")) return null;
        var read = MchoseMouseProtocol.QueryAsync(handle, WritesEnabled).GetAwaiter().GetResult();
        return read is { } value ? ("mouse-a5", value.Percent, value.Charging) : null;
    }

    private (int? Percent, ChargingState Charging)? PollA5(
        TrackedDevice dev, MchoseResolution resolution)
    {
        if (!MchoseActiveQueryPolicy.Allows(resolution, "mouse-a5")) return null;
        var read = MchoseMouseProtocol.QueryAsync(dev.Handle, WritesEnabled).GetAwaiter().GetResult();
        if (read is not { } value)
        {
            ReportPollFailure(dev);
            return null;
        }
        ReportPollAnswered(dev);
        return (value.Percent, value.Charging);
    }

    private (string Protocol, int? Percent, ChargingState Charging)? ProbeK7(
        HidDeviceHandle handle, MchoseResolution resolution, bool identityOnly = false)
    {
        if (!MchoseActiveQueryPolicy.AllowsIdentityQuery(resolution)
            && !MchoseActiveQueryPolicy.Allows(resolution, MchoseK7UltraCodec.ProtocolName))
            return null;
        var operation = identityOnly ? ActiveOperation.IdentityQuery : ActiveOperation.BatteryRead;
        var read = MchoseK7UltraProtocol.QueryAsync(handle, WritesEnabled, operation)
            .GetAwaiter().GetResult();
        if (read is not { } value || !value.Connected) return null;
        var updated = resolution.TransportId is not null && value.Vid != 0 && value.Pid != 0
            ? RememberReported(handle, value.Vid, value.Pid)
            : resolution;
        KnownProbeConnection[handle.SessionId] = value.Connection;
        if (!string.Equals(updated.Protocol, MchoseK7UltraCodec.ProtocolName, StringComparison.Ordinal))
            return null;
        if (updated.State == MchoseResolutionState.ReportedUnresolved) return null;
        if (identityOnly && (updated.State != MchoseResolutionState.ReportedModel || updated.IsCandidate))
            return null;
        return (MchoseK7UltraCodec.ProtocolName, value.Percent, value.Charging);
    }

    private (int? Percent, ChargingState Charging)? PollK7(
        TrackedDevice dev, MchoseResolution resolution, bool identityOnly = false)
    {
        if (!MchoseActiveQueryPolicy.AllowsIdentityQuery(resolution)
            && !MchoseActiveQueryPolicy.Allows(resolution, MchoseK7UltraCodec.ProtocolName))
            return null;
        var operation = identityOnly ? ActiveOperation.IdentityQuery : ActiveOperation.BatteryRead;
        var read = MchoseK7UltraProtocol.QueryAsync(dev.Handle, WritesEnabled, operation)
            .GetAwaiter().GetResult();
        if (read is not { } value)
        {
            if (!identityOnly) ReportPollFailure(dev);
            return null;
        }
        ReportPollAnswered(dev);
        if (!value.Connected)
        {
            if (!identityOnly) RequestOffline(dev);
            return null;
        }
        var updated = resolution.TransportId is not null && value.Vid != 0 && value.Pid != 0
            ? RememberReported(dev.Handle, value.Vid, value.Pid)
            : resolution;
        if (resolution.TransportId is not null) PublishIdentity(dev);
        if (updated.State == MchoseResolutionState.ReportedUnresolved) return null;
        if (!string.Equals(updated.Protocol, MchoseK7UltraCodec.ProtocolName, StringComparison.Ordinal))
            return null;
        if (identityOnly && (updated.State != MchoseResolutionState.ReportedModel || updated.IsCandidate))
            return null;
        SetConnection(dev, value.Connection);
        return (value.Percent, value.Charging);
    }

    protected override (int? Percent, ChargingState Charging, bool Offline)? TryParsePassiveInput(
        TrackedDevice dev, byte[] input)
    {
        if (dev.Protocol == ProtocolMouseV2)
        {
            var kind = MchoseMouseCodec.ParseStatus(input, out int percent, out bool charging);
            if (kind == MouseV2PushKind.Status)
                return (percent, charging ? ChargingState.Charging : ChargingState.Discharging, false);
            if (kind == MouseV2PushKind.StatusInvalid)
                Log.Debug($"迈从 鼠标 E2 帧电量越界（={percent}）: {Log.Hex(input)}");
            return null;
        }

        if (dev.Protocol == ProtocolKeyboardV1)
        {
            var push = MchoseV1Codec.ParsePush(input);
            if (push.Kind == V1PushKind.Battery)
                return (push.Percent, ParseKeyboardV1Charge(push.ChargeFlag, push.Percent), false);
            if (push.Kind == V1PushKind.StateNotify)
            {
                if (push.Payload == MchoseV1Codec.StatePayloadZero)
                {
                    Log.Info($"迈从 被动收到设备状态通知 payload=0x00，触发一次核实查询: {Log.Hex(input)}");
                    RequestConfirm(dev);
                }
                else
                {
                    Log.Debug($"迈从 被动收到设备状态通知（payload=0x{push.Payload:X2}，仅记录）: {Log.Hex(input)}");
                }
            }
            return null;
        }

        if (dev.Protocol == Protocol0x4D)
        {
            var resolution = Resolve(dev.Handle);
            if (resolution.State is MchoseResolutionState.Pending
                or MchoseResolutionState.SharedFingerprint
                or MchoseResolutionState.ReportedUnresolved
                or MchoseResolutionState.Unknown
                or MchoseResolutionState.Ambiguous)
                return null;

            if (Mchose0x4DCodec.TryParseStatusEvent(input, out var evt))
            {
                if (evt.DpiIndex is { } stage) ApplyDpiStage(dev, stage, input);
                if (evt.Percent is null && evt.ChargeStatus is null) return null;

                int? percent = evt.Percent ?? dev.Status.BatteryPercent;
                if (!percent.HasValue) return null;
                var charging = evt.ChargeStatus is { } raw
                    ? Mchose0x4DCodec.ToChargingState(raw, percent.Value)
                    : dev.Status.Charging;
                return (percent, charging, false);
            }

            var cz = ParseCzPush(input);
            return cz is { } push2
                ? (push2.Percent, push2.Charging ? ChargingState.Charging : ChargingState.Discharging, false)
                : null;
        }

        return null;
    }

    private static readonly TimeSpan ReplyWindow = TimeSpan.FromSeconds(1.2);

    private (string Protocol, int? Percent, ChargingState Charging)? Try0x4D(
        HidDeviceHandle handle, bool requireReading, MchoseResolution resolution)
    {
        if (handle.Info.OutputReportLength < Mchose0x4DCodec.FrameLength) return null;
        if (!IsWritesEnabled(SettingsKey))
        {
            Log.Once(LogLevel.Info, LogKey(handle, LogKey0x4DNoPermit),
                $"迈从 0x4D: 未开启写入许可，跳过主动查询: {handle.Info.DevicePath}");
            return null;
        }
        Log.ResetOnce(LogKey(handle, LogKey0x4DNoPermit));

        bool identityOnly = MchoseActiveQueryPolicy.AllowsIdentityQuery(resolution);
        if (!identityOnly && !MchoseActiveQueryPolicy.Allows(resolution, Protocol0x4D))
        {
            Log.Once(LogLevel.Debug, LogKey(handle, LogKey0x4DUnverified),
                $"迈从 0x4D: 身份/能力未放行，跳过主动查询: {handle.Info.DevicePath}");
            return null;
        }

        var query = Mchose0x4DCodec.BuildDeviceInfoQuery();
        var operation = identityOnly ? ActiveOperation.IdentityQuery : ActiveOperation.BatteryRead;
        byte[]? lastAnswer = null;
        bool wrote = false;

        for (int attempt = 1; attempt <= (requireReading ? 3 : 2); attempt++)
        {
            if (!handle.WriteOutput(query, TimeSpan.FromMilliseconds(500), operation, quiet: true))
            {
                Log.Debug($"迈从 0x4D 第{attempt}次写失败: {handle.Info.DevicePath}");
                return null;
            }
            wrote = true;

            var deadline = DateTime.UtcNow + ReplyWindow;
            while (DateTime.UtcNow < deadline)
            {
                var input = handle.ReadInput(TimeSpan.FromMilliseconds(250));
                if (input == null) continue;
                if (input.AsSpan().SequenceEqual(query)) continue;
                lastAnswer = input;

                bool identityKnown = Mchose0x4DFrame.TryParseDeviceIdentity(input,
                    out ushort vid, out ushort pid);
                var updated = identityKnown ? RememberReported(handle, vid, pid) : resolution;
                if (identityKnown
                    && !string.Equals(updated.Protocol, Protocol0x4D, StringComparison.Ordinal))
                    continue;

                if (Mchose0x4DCodec.TryParseDeviceInfo(input, out int percent, out byte charge,
                        out byte connect))
                {
                    KnownProbeConnection[handle.SessionId] =
                        Mchose0x4DFrame.ToConnectionKind(connect);
                    Log.ResetOnce(LogKey(handle, LogKey0x4DAsleep));
                    Log.Info($"迈从 0x4D 设备信息: 电量={percent} 充电状态={charge} 连接状态={connect} " +
                             $"原始={Log.Hex(input)}");
                    if (updated.State == MchoseResolutionState.ReportedUnresolved) continue;
                    if (!identityKnown
                        && updated.State is not (MchoseResolutionState.ExactModel
                            or MchoseResolutionState.ReportedModel))
                        continue;
                    return (Protocol0x4D, percent, Mchose0x4DCodec.ToChargingState(charge, percent));
                }

                var push = ParseCzPush(input);
                if (push.HasValue)
                {
                    _pushOnly[handle.SessionId] = true;
                    Log.Info($"迈从 0x4D 收到 CZ 电量推送: 电量={push.Value.Percent} " +
                             $"充电={push.Value.Charging} 原始={Log.Hex(input)}");
                    return (Protocol0x4D, push.Value.Percent,
                        push.Value.Charging ? ChargingState.Charging : ChargingState.Discharging);
                }
            }
            Thread.Sleep(150);
        }

        if (!wrote) return null;
        if (identityOnly) return null;
        if (requireReading)
        {
            Log.Once(LogLevel.Debug, LogKey(handle, LogKey0x4DSilent),
                $"迈从 0x4D 无有效读数（可能是别的通道，回落到后续判据）: {handle.Info.DevicePath} " +
                $"最后应答={(lastAnswer == null ? "(无)" : Log.Hex(lastAnswer))}");
            return null;
        }

        Log.Once(LogLevel.Info, LogKey(handle, LogKey0x4DAsleep),
            $"迈从 0x4D 未拿到设备信息（鼠标多半在睡，唤醒后会由 0x0600 事件补上；" +
            $"恢复应答后会再记一条）: {handle.Info.DevicePath} " +
            $"最后应答={(lastAnswer == null ? "(无)" : Log.Hex(lastAnswer))}");
        return (Protocol0x4D, null, ChargingState.Unknown);
    }

    private (int? Percent, ChargingState Charging)? Poll0x4D(
        TrackedDevice dev, MchoseResolution resolution, bool pending = false)
    {
        if (!pending && !MchoseActiveQueryPolicy.Allows(resolution, Protocol0x4D)) return null;
        var read = Try0x4D(dev.Handle, requireReading: false, resolution);
        PublishIdentity(dev);
        if (read is { } value && value.Percent is int percent)
        {
            ReportPollAnswered(dev);
            if (KnownProbeConnection.TryGetValue(dev.Handle.SessionId, out var connection))
                SetConnection(dev, connection);
            ReadPointerOnce(dev);
            return (percent, value.Charging);
        }
        if (pending) return null;
        if (read is not null)
        {
            ReportPollAnswered(dev);
            return null;
        }
        ReportPollFailure(dev);
        return null;
    }

    private static (int Percent, bool Charging)? ParseCzPush(byte[] input)
    {
        foreach (int off in new[] { 0, 1 })
        {
            if (input.Length < off + 5) continue;
            // protocol-data-exception: CZ 推送签名属于协议流程，偏移/码值在 spec 与文档中
            if (input[off] != 0xFA || input[off + 1] != 0xFB || input[off + 2] != 0x07) continue;
            byte pct = input[off + 3];
            byte chg = input[off + 4];
            if (pct <= InvalidPercentFloor || pct > 100 || chg > 2) return null;
            return (pct, chg == 1);
        }
        return null;
    }

    private (string Protocol, int? Percent, ChargingState Charging)? TryMouseV2(
        HidDeviceHandle handle, MchoseResolution resolution)
    {
        if (!MchoseActiveQueryPolicy.Allows(resolution, ProtocolMouseV2)) return null;

        var push = ListenE2(handle, TimeSpan.FromSeconds(3));
        if (!push.HasValue)
        {
            var poke = MchoseMouseCodec.BuildPokeFrame(handle.Info.OutputReportLength);
            if (!handle.WriteOutput(
                    poke, TimeSpan.FromMilliseconds(500), ActiveOperation.BatteryRead, quiet: true))
            {
                Log.Once(LogLevel.Debug, LogKey(handle, LogKeyMousePokeFail),
                    $"迈从 鼠标触发帧写失败（此接口可能无输出通道）: {handle.Info.DevicePath}");
                return null;
            }
            Log.ResetOnce(LogKey(handle, LogKeyMousePokeFail));
            push = ListenE2(handle, TimeSpan.FromSeconds(3));
        }

        if (push.HasValue)
            return (ProtocolMouseV2, push.Value.Percent,
                push.Value.Charging ? ChargingState.Charging : ChargingState.Discharging);

        Log.Once(LogLevel.Debug, LogKey(handle, LogKeyMouseSilent),
            $"迈从 鼠标探测无响应（鼠标可能在睡；收到 E2 推送后会再记）: {handle.Info.DevicePath}");
        return null;
    }

    private static (int Percent, bool Charging)? ListenE2(HidDeviceHandle handle, TimeSpan window)
    {
        var deadline = DateTime.UtcNow + window;
        while (DateTime.UtcNow < deadline)
        {
            var input = handle.ReadInput(TimeSpan.FromMilliseconds(300));
            if (input == null) continue;
            var kind = MchoseMouseCodec.ParseStatus(input, out int pct, out bool chg);
            if (kind != MouseV2PushKind.Status) continue;
            Log.Info($"迈从 鼠标 E2 状态帧: 电量={pct} 充电={chg} 原始={Log.Hex(input)}");
            return (pct, chg);
        }
        return null;
    }

    private (int? Percent, ChargingState Charging)? PollKeyboardV1(TrackedDevice dev)
    {
        if (!IsWritesEnabled(SettingsKey)) return null;
        if (!MchoseActiveQueryPolicy.Allows(Resolve(dev.Handle), ProtocolKeyboardV1)) return null;

        if (SendKeyboardV1Frame(dev.Handle, MchoseV1Codec.BatteryQueryCmd, 0x01, // protocol-data-exception: V1 参数
                ActiveOperation.BatteryRead) != HidWriteOutcome.Completed) return null;
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(1.2);
        while (DateTime.UtcNow < deadline)
        {
            var input = dev.Handle.ReadInput(TimeSpan.FromMilliseconds(300));
            if (input == null) continue;
            var read = InterpretV1Input(input, out bool stop);
            if (stop) return read;
        }
        return null;
    }

    private (int? Percent, ChargingState Charging)? TryKeyboardV1(
        HidDeviceHandle handle, bool requireKnownModel)
    {
        if (!IsWritesEnabled(SettingsKey)) return null;
        var resolution = Resolve(handle);
        if (!resolution.Claimable
            || (!MchoseActiveQueryPolicy.Allows(resolution, ProtocolKeyboardV1)
                && !MchoseActiveQueryPolicy.AllowsSharedIdentityProbe(resolution))) return null;

        if (SendKeyboardV1Frame(handle, MchoseV1Codec.SessionCmd, 0x01, // protocol-data-exception: V1 会话参数
                ActiveOperation.IdentityQuery) != HidWriteOutcome.Completed)
            return null;
        (int? Percent, ChargingState Charging)? sessionRead = null;
        bool modelKnown = false;
        var deadline0 = DateTime.UtcNow + TimeSpan.FromSeconds(1.2);
        while (DateTime.UtcNow < deadline0)
        {
            var input = handle.ReadInput(TimeSpan.FromMilliseconds(300));
            if (input == null) continue;

            var read = InterpretV1Input(input, out bool stop);
            if (stop && (!requireKnownModel || modelKnown)) sessionRead ??= read;

            if (requireKnownModel && CompxSessionAck.TryGetModelCode(input, out ushort modelCode))
            {
                var sharedBrand = CompxSharedIdentity.Classify(modelCode);
                if (sharedBrand == CompxSharedBrand.Unknown && MchoseMouseCodec.ModelFromSessionAck(input) != null)
                    sharedBrand = CompxSharedBrand.Mchose;
                CompxSharedIdentity.Record(handle, sharedBrand);
                if (sharedBrand is CompxSharedBrand.Aula or CompxSharedBrand.Lingbao)
                    return null;
                if (sharedBrand == CompxSharedBrand.Mchose)
                {
                    modelKnown = true;
                    _cache.SetModel(handle, "G75 Pro");
                }
            }

            var model = MchoseMouseCodec.ModelFromSessionAck(input);
            if (model != null)
            {
                _cache.SetModel(handle, model);
                modelKnown = true;
                Log.Info($"迈从 会话 ACK 识别型号: {model} 原始={Log.Hex(input)}");
            }
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"迈从 会话ACK: {Log.Hex(input)}");

            if (sessionRead != null && (!requireKnownModel || modelKnown))
            {
                if (resolution.State == MchoseResolutionState.SharedFingerprint)
                    _cache.SetProtocol(handle, ProtocolKeyboardV1);
                Log.Info("迈从 会话期间即收到电量推送，直接采用");
                Log.ResetOnce(LogKey(handle, LogKeyKbV1Silent));
                return sessionRead;
            }
        }

        if (requireKnownModel && !modelKnown)
        {
            Log.Once(LogLevel.Debug, LogKey(handle, LogKeyKbV1ModelUnknown),
                $"迈从 共用指纹的接收器型号不在迈从表里，接口留给 AULA 插件: {handle.Info.DevicePath}");
            return null;
        }
        if (sessionRead != null)
        {
            if (resolution.State == MchoseResolutionState.SharedFingerprint)
                _cache.SetProtocol(handle, ProtocolKeyboardV1);
            return sessionRead;
        }

        if (requireKnownModel && modelKnown)
            _cache.SetProtocol(handle, ProtocolKeyboardV1);

        for (int attempt = 1; attempt <= 2; attempt++)
        {
            var write = SendKeyboardV1Frame(handle, MchoseV1Codec.BatteryQueryCmd, 0x01, // protocol-data-exception: V1 参数
                ActiveOperation.BatteryRead);
            if (write != HidWriteOutcome.Completed)
            {
                Log.Debug($"迈从 keyboard-v1 第{attempt}次写失败: {handle.Info.DevicePath}");
                if (write == HidWriteOutcome.FailedBeforeSend) continue;
                return null;
            }

            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(1.2);
            while (DateTime.UtcNow < deadline)
            {
                var input = handle.ReadInput(TimeSpan.FromMilliseconds(300));
                if (input == null) continue;
                var read = InterpretV1Input(input, out bool stop);
                if (stop)
                {
                    if (resolution.State == MchoseResolutionState.SharedFingerprint)
                        _cache.SetProtocol(handle, ProtocolKeyboardV1);
                    Log.ResetOnce(LogKey(handle, LogKeyKbV1Silent));
                    return read;
                }
            }
        }

        Log.Once(LogLevel.Debug, LogKey(handle, LogKeyKbV1Silent),
            $"迈从 keyboard-v1 两次询问无响应（键盘多半在睡；恢复应答后会再记一条）: {handle.Info.DevicePath}");
        return null;
    }

    private static HidWriteOutcome SendKeyboardV1Frame(
        HidDeviceHandle handle, byte cmd, byte param, ActiveOperation operation)
    {
        if (handle.Info.OutputReportLength < MchoseV1Codec.FrameLength)
            return HidWriteOutcome.NotAttempted;
        return handle.WriteOutputDetailed(
            MchoseV1Codec.BuildFrame(cmd, param), TimeSpan.FromMilliseconds(500), operation).Outcome;
    }

    private static (int? Percent, ChargingState Charging)? InterpretV1Input(byte[] input, out bool stop)
    {
        stop = false;

        var push = MchoseV1Codec.ParsePush(input);
        switch (push.Kind)
        {
            case V1PushKind.Battery:
                stop = true;
                Log.Info($"迈从 0A 电量推送: 电量={push.Percent} 标志=0x{push.ChargeFlag:X2} 原始={Log.Hex(input)}");
                return (push.Percent, ParseKeyboardV1Charge(push.ChargeFlag, push.Percent));

            case V1PushKind.StateNotify:
                Log.Debug($"迈从 收到设备状态通知（payload=0x{push.Payload:X2}，语义未明仅记录）: {Log.Hex(input)}");
                return null;

            case V1PushKind.BatteryInvalid:
                Log.Debug($"迈从 忽略异常电量帧（电量={push.Percent}）: {Log.Hex(input)}");
                return null;

            case V1PushKind.Other:
                Log.Debug($"迈从 忽略非电量推送帧（类型=0x{push.Type:X2}）: {Log.Hex(input)}");
                return null;
        }

        switch (MchoseV1Codec.ParseBatteryResponse(input, out int pct, out byte flag))
        {
            case V1ResponseKind.Battery:
                Log.Info($"迈从 keyboard-v1 解析: 电量={pct} 状态字节=0x{flag:X2} 原始={Log.Hex(input)}");
                stop = true;
                return (pct, ParseKeyboardV1Charge(flag, pct));

            case V1ResponseKind.InvalidBattery:
                Log.Debug($"迈从 keyboard-v1 电量占位/越界: {Log.Hex(input)}");
                return null;

            default:
                return null;
        }
    }

    private static ChargingState ParseKeyboardV1Charge(byte flag, int percent)
        // protocol-data-exception: 0x10 是 V1 会话协议的充电位，见 docs/hardware/brands/mchose.md §1.3
        => ChargingStateMap.FromChargingFlag((flag & 0x10) != 0, percent); // protocol-data-exception: V1 充电位

    private void ApplyDpiStage(TrackedDevice dev, byte stage, byte[] raw)
    {
        Log.Info($"迈从 0x4D 档位事件: stage={stage} 设备={dev.Info.VidPid} 原始={Log.Hex(raw)}");
        SetPointerTelemetry(dev, new PointerTelemetry
        {
            DpiLevel = TelemetryValue<int>.Reported(stage, DateTimeOffset.Now),
        });
    }

    private const int PointerProbeDone = -1;
    private const int PointerProbeMaxAttempts = 3;

    private void ReadPointerOnce(TrackedDevice dev)
        => ReadPointerOnce(dev, Resolve(dev.Handle));

    private void ReadPointerOnce(TrackedDevice dev, MchoseResolution resolution)
    {
        var handle = dev.Handle;
        var path = handle.Info.DevicePath;

        int attempts = PointerProbeAttempts.GetOrAdd(handle.SessionId, 0);
        if (attempts < 0 || attempts >= PointerProbeMaxAttempts) return;
        PointerProbeAttempts[handle.SessionId] = attempts + 1;
        bool lastChance = attempts + 1 >= PointerProbeMaxAttempts;
        bool rateAllowed = MchoseActiveQueryPolicy.Allows(
            resolution, Protocol0x4D, ActiveOperation.RateRead);
        bool dpiAllowed = MchoseActiveQueryPolicy.Allows(
            resolution, Protocol0x4D, ActiveOperation.DpiRead);
        if (!rateAllowed && !dpiAllowed)
        {
            PointerProbeAttempts[handle.SessionId] = PointerProbeDone;
            return;
        }

        bool rateOk = false;
        if (rateAllowed)
        {
            rateOk = TryReadPerformance(handle, true, out var rate, out var rateRaw);
            if (rateOk) ReportRate(dev, rate, rateRaw);
            else LogProbeFailure(lastChance,
                $"迈从 0x4D 性能配置读取无应答（命令 0x0002，设备 {handle.Info.VidPid}）: {path}");
        }

        bool dpiOk = false;
        if (dpiAllowed)
        {
            dpiOk = TryReadDpi(handle, true, 0, Mchose0x4DCodec.DirectionX, out var xAxis, out var xRaw);
            if (!dpiOk)
            {
                LogProbeFailure(lastChance,
                    $"迈从 0x4D DPI 读取无应答（命令 0x0003 档 0 方向 X，设备 {handle.Info.VidPid}）: {path}");
            }
            else
            {
                Log.Info($"迈从 0x4D DPI(X): 设备={handle.Info.VidPid} 档={xAxis.ProfileIndex} " +
                         $"档数={xAxis.DpiSum} 当前档={xAxis.ActiveIndex} 有Y={xAxis.HasY} " +
                         $"值=[{string.Join(",", xAxis.Values)}] 原始={Log.Hex(xRaw)}");

                if (Mchose0x4DCodec.ShouldReadYAxis(xParsed: true, xAxis.HasY))
                {
                    if (TryReadDpi(handle, true, xAxis.ProfileIndex, Mchose0x4DCodec.DirectionY,
                            out var yAxis, out var yRaw))
                        Log.Info($"迈从 0x4D DPI(Y): 设备={handle.Info.VidPid} 档={yAxis.ProfileIndex} " +
                                 $"值=[{string.Join(",", yAxis.Values)}] 原始={Log.Hex(yRaw)}");
                    else
                        Log.Debug($"迈从 0x4D DPI(Y) 读取无应答，X 结果保留: {path}");
                }
            }
        }

        if ((!rateAllowed || rateOk) && (!dpiAllowed || dpiOk))
            PointerProbeAttempts[handle.SessionId] = PointerProbeDone;
    }

    internal void ReadPointerForTest(HidDeviceHandle handle)
        => ReadPointerForTest(handle, Resolve(handle));

    internal void ReadPointerForTest(HidDeviceHandle handle, MchoseResolution resolution)
    {
        var dev = new TrackedDevice
        {
            Info = handle.Info,
            Handle = handle,
            Status = new DeviceStatus
            {
                Id = "mchose:pointer-test",
                Name = "pointer-test",
                Source = DeviceSource.Hid24G,
            },
            Protocol = Protocol0x4D,
            Claim = new ClaimOwner("Mchose", "Mchose", "test"),
            Filter = new BatteryReadingFilter(100, TimeSpan.Zero, 0),
        };
        ReadPointerOnce(dev, resolution);
    }

    private static void LogProbeFailure(bool lastChance, string message)
    {
        if (lastChance) Log.Info(message);
        else Log.Debug(message);
    }

    private void ReportRate(TrackedDevice dev, MchoseRateIndices indices, byte[] raw)
    {
        if (!_cache.TryGetReported(dev.Handle, out var identity))
        {
            Log.Info($"迈从 0x4D 回报率: 设备={dev.Info.VidPid} 自报=(未知) 命令=0x0002 " +
                     $"profile={indices.ProfileIndex} usb={indices.UsbRateIndex} g={indices.GRateIndex} " +
                     $"dpi={indices.DpiIndex} 不发布=型号不明 原始={Log.Hex(raw)}");
            return;
        }

        var decision = MchoseRatePolicy.Decide(identity.ProductId, dev.Info.ProductId,
            indices.UsbRateIndex, indices.GRateIndex, out int hz, out string table);

        string outcome = decision switch
        {
            MchoseRateDecision.Publish => $"发布={hz}Hz 表={table}",
            MchoseRateDecision.IndicesDiffer => "不发布=两个 index 不一致（语义未确认）",
            MchoseRateDecision.NoTable => "不发布=目录里没有这张表",
            _ => $"不发布=index {indices.UsbRateIndex} 超出表 {table} 范围",
        };

        Log.Info($"迈从 0x4D 回报率: 设备={dev.Info.VidPid} 自报={identity.ProductId:X4} 命令=0x0002 " +
                 $"profile={indices.ProfileIndex} usb={indices.UsbRateIndex} g={indices.GRateIndex} " +
                 $"dpi={indices.DpiIndex} {outcome} 原始={Log.Hex(raw)}");

        if (decision != MchoseRateDecision.Publish) return;

        SetPointerTelemetry(dev, new PointerTelemetry
        {
            ReportRateSettingHz = TelemetryValue<int>.Inferred(hz, DateTimeOffset.Now),
        });
    }

    private static bool TryReadPerformance(HidDeviceHandle handle, bool allowed,
        out MchoseRateIndices indices, out byte[] raw)
    {
        indices = default;
        raw = [];
        if (handle.Info.OutputReportLength < Mchose0x4DCodec.FrameLength) return false;
        if (!allowed) return false;

        var query = Mchose0x4DCodec.BuildPerformanceQuery();
        if (!handle.WriteOutput(
                query, TimeSpan.FromMilliseconds(500), ActiveOperation.RateRead, quiet: true)) return false;

        var deadline = DateTime.UtcNow + ReplyWindow;
        while (DateTime.UtcNow < deadline)
        {
            var input = handle.ReadInput(TimeSpan.FromMilliseconds(250));
            if (input == null) continue;
            if (input.AsSpan().SequenceEqual(query)) continue;
            if (Mchose0x4DCodec.TryParsePerformance(input, out indices))
            {
                raw = input;
                return true;
            }
        }
        return false;
    }

    private static bool TryReadDpi(HidDeviceHandle handle, bool allowed, byte profile, byte direction,
        out MchoseDpiReading reading, out byte[] raw)
    {
        reading = default;
        raw = [];
        if (handle.Info.OutputReportLength < Mchose0x4DCodec.FrameLength) return false;
        if (!allowed) return false;

        var query = Mchose0x4DCodec.BuildDpiQuery(profile, direction);
        if (!handle.WriteOutput(
                query, TimeSpan.FromMilliseconds(500), ActiveOperation.DpiRead, quiet: true)) return false;

        var deadline = DateTime.UtcNow + ReplyWindow;
        while (DateTime.UtcNow < deadline)
        {
            var input = handle.ReadInput(TimeSpan.FromMilliseconds(250));
            if (input == null) continue;
            if (input.AsSpan().SequenceEqual(query)) continue;
            if (Mchose0x4DCodec.TryParseDpi(input, out reading))
            {
                raw = input;
                return true;
            }
        }
        return false;
    }
}
