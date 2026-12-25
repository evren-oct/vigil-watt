using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Mchose;

/// <summary>协议自报的本体 VID/PID；与 USB 枚举身份分开存。</summary>
public readonly record struct MchoseReportedIdentity(ushort VendorId, ushort ProductId);

/// <summary>解析状态；只有 Claimable 的状态才允许插件建行。</summary>
public enum MchoseResolutionState
{
    Unknown,
    Ambiguous,
    ExactModel,
    ExactTransport,
    Pending,
    SharedFingerprint,
    ReportedModel,
    ReportedUnresolved,
}

/// <summary>证据强度；不参与 UI 颜色，只用于日志/诊断。</summary>
public enum MchoseConfidence
{
    Unknown,
    Ambiguous,
    Exact,
    ExactTransport,
    Pending,
    Fingerprint,
    Reported,
}

/// <summary>
/// 一次身份解析的结果。Model 为空表示“没有型号”，不是“型号叫空串”；
/// transport 永远不能通过 Model 字段冒充本体识别。
/// </summary>
public sealed record MchoseResolution(
    MchoseResolutionState State,
    MchoseConfidence Confidence,
    string? ModelId,
    string Model,
    string? Protocol,
    string? TransportId,
    string TransportDisplayName,
    MchoseProtocolFamily Family,
    DeviceKind Kind,
    CapabilitySet Capabilities,
    bool Claimable,
    bool IsCandidate,
    bool AllowsIdentityQuery,
    bool AllowsCapabilityQuery,
    ushort? IdentityCommand,
    IReadOnlySet<ActiveOperation> ActiveOperations)
{
    public string DisplayName => State switch
    {
        MchoseResolutionState.ExactModel or MchoseResolutionState.ReportedModel when Model.Length > 0 => Model,
        MchoseResolutionState.ExactTransport when TransportDisplayName.Length > 0 => TransportDisplayName,
        _ => "",
    };
}

/// <summary>
/// 功 能： 按 identities / transports / fingerprints 解析一条 HID 接口，决定它是否能产生型号。
/// 2026/12/13 12:00:00 20211
/// 纯配置查询，不开句柄、不发帧；算法见 docs/architecture/mchose-vendor-identity-plan.md §5.2。
/// </summary>
public sealed class MchoseIdentityResolver
{
    public static MchoseIdentityResolver Default { get; } = new();

    public MchoseResolution Resolve(HidDeviceInfo info, MchoseReportedIdentity? reported = null)
    {
        var fingerprint = MchoseIdentityLedger.MatchFingerprint(info);
        if (fingerprint is not null)
            return Fingerprint(fingerprint);

        var matches = MchoseIdentityLedger.Match(info);
        if (matches.Count == 0) return Unknown();

        var targets = matches
            .Select(identity => (identity.Kind, identity.ModelId, identity.TransportId))
            .Distinct()
            .ToList();
        if (targets.Count > 1) return Ambiguous();

        var identity = matches.OrderBy(item => item.Priority).First();
        return identity.Kind switch
        {
            "device" => ExactModel(identity),
            "transport" => Transport(identity, reported),
            _ => Unknown(),
        };
    }

    private static MchoseResolution Fingerprint(MchoseFingerprintSpec fingerprint)
    {
        var model = MchoseIdentityLedger.Model(fingerprint.ModelId);
        var protocol = model?.Protocol ?? fingerprint.Protocol;
        return new MchoseResolution(
            MchoseResolutionState.SharedFingerprint,
            MchoseConfidence.Fingerprint,
            model?.Id,
            model?.Model ?? "",
            protocol,
            null,
            "",
            MchoseProtocolRegistry.FamilyOf(protocol),
            MchoseProtocolRegistry.KindOf(protocol),
            CapabilitySet.Empty,
            model?.IsActive == true,
            model?.IsCandidate == true,
            false,
            false,
            null,
            new HashSet<ActiveOperation>());
    }

    private static MchoseResolution ExactModel(MchoseIdentitySpec identity)
    {
        var model = MchoseIdentityLedger.Model(identity.ModelId);
        if (model is null) return Unknown();
        var active = model.IsActive;
        return new MchoseResolution(
            MchoseResolutionState.ExactModel,
            MchoseConfidence.Exact,
            model.Id,
            model.Model,
            model.Protocol,
            null,
            "",
            MchoseProtocolRegistry.FamilyOf(model.Protocol),
            MchoseProtocolRegistry.KindOf(model.Protocol),
            active ? model.Capabilities : CapabilitySet.Empty,
            active,
            model.IsCandidate,
            false,
            active,
            null,
            model.ActiveOperations);
    }

    private static MchoseResolution Transport(MchoseIdentitySpec identity, MchoseReportedIdentity? reported)
    {
        var transport = MchoseIdentityLedger.Transport(identity.TransportId);
        if (transport is null) return Unknown();

        if (reported is { } reportedIdentity
            && MchoseIdentityLedger.TryGetModelByDevicePid(reportedIdentity.VendorId, reportedIdentity.ProductId,
                out var model)
            && transport.SharedBy.Contains(model.Id, StringComparer.Ordinal))
        {
            var active = transport.IsActive && model.IsActive;
            return new MchoseResolution(
                MchoseResolutionState.ReportedModel,
                MchoseConfidence.Reported,
                model.Id,
                model.Model,
                model.Protocol,
                transport.Id,
                transport.DisplayName,
                MchoseProtocolRegistry.FamilyOf(model.Protocol),
                MchoseProtocolRegistry.KindOf(model.Protocol),
                active ? model.Capabilities : CapabilitySet.Empty,
                transport.IsActive,
                model.IsCandidate,
                false,
                active,
                transport.IdentityCommand,
                model.ActiveOperations);
        }

        if (reported is not null)
        {
            return new MchoseResolution(
                MchoseResolutionState.ReportedUnresolved,
                MchoseConfidence.Unknown,
                null,
                "",
                FirstProtocol(transport),
                transport.Id,
                transport.DisplayName,
                MchoseProtocolRegistry.FamilyOf(FirstProtocol(transport)),
                MchoseProtocolRegistry.KindOf(FirstProtocol(transport)),
                CapabilitySet.Empty,
                transport.IsActive,
                false,
                false,
                false,
                transport.IdentityCommand,
                new HashSet<ActiveOperation>());
        }

        var protocol = FirstProtocol(transport);
        var pending = transport.IsShared && transport.IdentityCommand.HasValue && !transport.ReceiverOnly;
        return new MchoseResolution(
            pending ? MchoseResolutionState.Pending : MchoseResolutionState.ExactTransport,
            pending ? MchoseConfidence.Pending : MchoseConfidence.ExactTransport,
            null,
            "",
            protocol,
            transport.Id,
            transport.DisplayName,
            MchoseProtocolRegistry.FamilyOf(protocol),
            MchoseProtocolRegistry.KindOf(protocol),
            pending || !transport.IsActive ? CapabilitySet.Empty : transport.Capabilities,
            transport.IsActive,
            transport.IsCandidate,
            pending && transport.IdentityCommand.HasValue,
            !pending && transport.IsActive,
            transport.IdentityCommand,
            transport.ActiveOperations);
    }

    private static string? FirstProtocol(MchoseTransportSpec transport)
        => transport.Protocols.Length > 0 ? transport.Protocols[0] : null;

    private static MchoseResolution Unknown()
        => new(MchoseResolutionState.Unknown, MchoseConfidence.Unknown, null, "", null, null, "",
            MchoseProtocolFamily.None, DeviceKind.Unknown, CapabilitySet.Empty, false, false, false, false, null,
            new HashSet<ActiveOperation>());

    private static MchoseResolution Ambiguous()
        => new(MchoseResolutionState.Ambiguous, MchoseConfidence.Ambiguous, null, "", null, null, "",
            MchoseProtocolFamily.None, DeviceKind.Unknown, CapabilitySet.Empty, false, false, false, false, null,
            new HashSet<ActiveOperation>());
}
