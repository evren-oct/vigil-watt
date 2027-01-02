using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Protocol;

namespace VigilWatt.Core.Plugins.Mchose;

/// <summary>账本里的一台型号；candidate 只用于显示/证据，不能声明 supported。</summary>
internal sealed record MchoseModelSpec(
    string Id,
    string Model,
    string Kind,
    string Protocol,
    string IdentificationPath,
    string Status,
    byte? KeyboardV3Flags,
    CapabilitySet Capabilities,
    IReadOnlySet<ActiveOperation> ActiveOperations,
    string Source)
{
    public bool IsActive => string.Equals(Status, "active", StringComparison.Ordinal);
    public bool IsCandidate => string.Equals(Status, "candidate", StringComparison.Ordinal);
}

/// <summary>一条 HID 接口身份；只有 kind=device 允许直接给型号。</summary>
internal sealed record MchoseIdentitySpec(
    ushort VendorId,
    ushort ProductId,
    int? UsagePage,
    int? Usage,
    int? InputLength,
    int? OutputLength,
    int? FeatureLength,
    int? FeatureLengthMin,
    byte? ReportId,
    string? PathContains,
    int Priority,
    string Kind,
    string? ModelId,
    string? TransportId,
    bool Runtime,
    string Source)
{
    public bool Matches(HidDeviceInfo info)
        => info.VendorId == VendorId
           && info.ProductId == ProductId
           && (UsagePage is null || info.UsagePage == UsagePage)
           && (Usage is null || info.Usage == Usage)
           && (InputLength is null || info.InputReportLength == InputLength)
           && (OutputLength is null || info.OutputReportLength == OutputLength)
           && (FeatureLength is not { } featureLength || featureLength == 0
               || info.FeatureReportLength == featureLength)
           && (FeatureLengthMin is not { } minFeature || info.FeatureReportLength >= minFeature)
           && (ReportId is null || info.OutputReportId == ReportId)
           && (string.IsNullOrEmpty(PathContains)
               || info.DevicePath.Contains(PathContains, StringComparison.OrdinalIgnoreCase));
}

/// <summary>接收器/传输通道；sharedBy 多型号时不能单独产生型号。</summary>
internal sealed record MchoseTransportSpec(
    string Id,
    ushort VendorId,
    ushort ProductId,
    string Role,
    string[] Protocols,
    string[] SharedBy,
    ushort? IdentityCommand,
    byte[] KeyboardV3FlagsCandidates,
    bool ReceiverOnly,
    string DisplayName,
    string Status,
    CapabilitySet Capabilities,
    IReadOnlySet<ActiveOperation> ActiveOperations,
    string Source,
    string Note,
    string Uniqueness)
{
    public bool IsActive => string.Equals(Status, "active", StringComparison.Ordinal);
    public bool IsCandidate => string.Equals(Status, "candidate", StringComparison.Ordinal);
    public bool IsShared => SharedBy.Length > 1;
}

/// <summary>跨品牌共用指纹；ACK 前只能识别中，不能声明能力。</summary>
internal sealed record MchoseFingerprintSpec(
    ushort VendorId,
    ushort ProductId,
    int? UsagePage,
    int? Usage,
    int? InputLength,
    int? OutputLength,
    int? FeatureLength,
    byte? ReportId,
    string ModelId,
    string Protocol,
    bool RequireAck,
    string Source)
{
    public bool Matches(HidDeviceInfo info)
        => info.VendorId == VendorId
           && info.ProductId == ProductId
           && (UsagePage is null || info.UsagePage == UsagePage)
           && (Usage is null || info.Usage == Usage)
           && (InputLength is null || info.InputReportLength == InputLength)
           && (OutputLength is null || info.OutputReportLength == OutputLength)
           && (FeatureLength is not { } featureLength || featureLength == 0
               || info.FeatureReportLength == featureLength)
           && (ReportId is null || info.OutputReportId == ReportId);
}

/// <summary>
/// 功 能： 嵌入的 mchose.identities.json 账本——型号、接口身份、传输通道与共用指纹的唯一加载点。
/// 2026/12/13 12:00:00 20211
/// 只做数据校验与查询，不碰句柄、不发帧；见 docs/architecture/mchose-vendor-identity-plan.md §4。
/// </summary>
internal static class MchoseIdentityLedger
{
    public const string ResourceName = "VigilWatt.Core.Plugins.Mchose.specs.mchose.identities.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    private static readonly Lazy<LedgerData> Data = new(Load);

    public static IReadOnlyList<MchoseModelSpec> Models => Data.Value.Models;
    public static IReadOnlyList<MchoseIdentitySpec> Identities => Data.Value.Identities;
    public static IReadOnlyList<MchoseTransportSpec> Transports => Data.Value.Transports;
    public static IReadOnlyList<MchoseFingerprintSpec> Fingerprints => Data.Value.Fingerprints;

    public static MchoseModelSpec? Model(string? id)
        => id is not null && Data.Value.ModelsById.TryGetValue(id, out var model) ? model : null;

    public static MchoseTransportSpec? Transport(string? id)
        => id is not null && Data.Value.TransportsById.TryGetValue(id, out var transport) ? transport : null;

    public static IReadOnlyList<MchoseIdentitySpec> Match(HidDeviceInfo info)
        => Data.Value.Identities.Where(identity => identity.Matches(info)).ToList();

    public static MchoseFingerprintSpec? MatchFingerprint(HidDeviceInfo info)
        => Data.Value.Fingerprints.FirstOrDefault(fingerprint => fingerprint.Matches(info));

    /// <summary>按本体 VID/PID 找型号；同 PID 多接口时优先 active，再按 priority。</summary>
    public static bool TryGetModelByDevicePid(ushort vendorId, ushort productId, out MchoseModelSpec model)
    {
        model = null!;
        var candidates = Data.Value.Identities
            .Where(identity => identity.Kind == "device"
                               && identity.VendorId == vendorId
                               && identity.ProductId == productId)
            .Select(identity => Model(identity.ModelId))
            .Where(candidate => candidate is not null)
            .Cast<MchoseModelSpec>()
            .OrderByDescending(candidate => candidate.IsActive)
            .ThenBy(candidate => candidate.Id, StringComparer.Ordinal)
            .ToList();
        if (candidates.Count == 0) return false;
        model = candidates[0];
        return true;
    }

    public static bool HasMultipleDeviceInterfaces(string modelId, ushort vendorId, ushort productId)
        => Data.Value.Identities.Count(identity =>
            identity.Kind == "device"
            && string.Equals(identity.ModelId, modelId, StringComparison.Ordinal)
            && identity.VendorId == vendorId
            && identity.ProductId == productId) > 1;

    public static bool TryGetTransportByPid(ushort vendorId, ushort productId, out MchoseTransportSpec transport)
    {
        transport = null!;
        var found = Data.Value.Transports.FirstOrDefault(
            candidate => candidate.VendorId == vendorId && candidate.ProductId == productId);
        if (found is null) return false;
        transport = found;
        return true;
    }

    private static LedgerData Load()
    {
        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"嵌入资源缺失: {ResourceName}");
        var root = JsonSerializer.Deserialize<RootDto>(stream, JsonOptions)
            ?? throw new InvalidOperationException($"{ResourceName} 解析失败");
        return Build(root);
    }

    private static LedgerData Build(RootDto root)
    {
        if (root.SchemaVersion != 1)
            throw new InvalidOperationException($"{ResourceName}: schemaVersion 必须为 1");

        var models = (root.Models ?? []).Select(ToModel).ToList();
        var modelsById = new Dictionary<string, MchoseModelSpec>(StringComparer.Ordinal);
        foreach (var model in models)
        {
            if (!modelsById.TryAdd(model.Id, model))
                throw new InvalidOperationException($"{ResourceName}: model id 重复 {model.Id}");
        }

        var transports = (root.Transports ?? []).Select(ToTransport).ToList();
        var transportsById = new Dictionary<string, MchoseTransportSpec>(StringComparer.Ordinal);
        foreach (var transport in transports)
        {
            if (!transportsById.TryAdd(transport.Id, transport))
                throw new InvalidOperationException($"{ResourceName}: transport id 重复 {transport.Id}");
        }

        var identities = (root.Identities ?? []).Select(ToIdentity).ToList();
        foreach (var identity in identities)
        {
            if (identity.Kind == "device" && (identity.ModelId is null || !modelsById.ContainsKey(identity.ModelId)))
                throw new InvalidOperationException(
                    $"{ResourceName}: {identity.VendorId:X4}:{identity.ProductId:X4} 的 device modelId 不存在");
            if (identity.Kind == "transport"
                && (identity.TransportId is null || !transportsById.ContainsKey(identity.TransportId)))
                throw new InvalidOperationException(
                    $"{ResourceName}: {identity.VendorId:X4}:{identity.ProductId:X4} 的 transportId 不存在");
        }

        var fingerprints = (root.Fingerprints ?? []).Select(ToFingerprint).ToList();
        return new LedgerData(models, modelsById, transports, transportsById, identities, fingerprints);
    }

    private static MchoseModelSpec ToModel(ModelDto dto)
    {
        var id = Required(dto.Id, "models[].id");
        var protocol = Required(dto.Protocol, $"{id}.protocol");
        var kind = Required(dto.Kind, $"{id}.kind");
        var path = Required(dto.IdentificationPath, $"{id}.identificationPath");
        var status = Required(dto.Status, $"{id}.status");
        if (status is not ("active" or "candidate"))
            throw new InvalidOperationException($"{ResourceName}: {id}.status 只能是 active/candidate");
        if (path is not ("unique-device-pid" or "reported-identity" or "unique-transport-pid"
            or "shared-fingerprint" or "none"))
            throw new InvalidOperationException($"{ResourceName}: {id}.identificationPath 非法");
        return new MchoseModelSpec(id, Required(dto.Model, $"{id}.model"), kind, protocol, path, status,
            ParseHexByteOptional(dto.KeyboardV3Flags),
            ReadCapabilities(dto.Capabilities, id), ReadActiveOperations(dto.ActiveOperations, id),
            Required(dto.Source, $"{id}.source"));
    }

    private static MchoseIdentitySpec ToIdentity(IdentityDto dto)
    {
        var kind = Required(dto.Kind, "identities[].kind");
        if (kind is not ("device" or "transport" or "accessory" or "unknown"))
            throw new InvalidOperationException($"{ResourceName}: identities[].kind 非法 {kind}");
        return new MchoseIdentitySpec(
            ParseHexRequired(dto.Vid, "identities[].vid"),
            ParseHexRequired(dto.Pid, "identities[].pid"),
            ParseHexOptional(dto.UsagePage),
            ParseHexOptional(dto.Usage),
            dto.InputLength,
            dto.OutputLength,
            dto.FeatureLength,
            dto.FeatureLengthMin,
            ParseHexOptional(dto.ReportId) is { } reportId ? (byte)reportId : null,
            string.IsNullOrWhiteSpace(dto.PathContains) ? null : dto.PathContains.Trim(),
            dto.Priority ?? 0,
            kind,
            string.IsNullOrWhiteSpace(dto.ModelId) ? null : dto.ModelId.Trim(),
            string.IsNullOrWhiteSpace(dto.TransportId) ? null : dto.TransportId.Trim(),
            dto.Runtime ?? true,
            Required(dto.Source, "identities[].source"));
    }

    private static MchoseTransportSpec ToTransport(TransportDto dto)
    {
        var status = Required(dto.Status, "transports[].status");
        if (status is not ("active" or "candidate"))
            throw new InvalidOperationException($"{ResourceName}: transports[].status 只能是 active/candidate");
        return new MchoseTransportSpec(
            Required(dto.Id, "transports[].id"),
            ParseHexRequired(dto.Vid, "transports[].vid"),
            ParseHexRequired(dto.Pid, "transports[].pid"),
            dto.Role?.Trim() ?? "",
            dto.Protocols?.Where(item => !string.IsNullOrWhiteSpace(item)).Select(item => item.Trim()).ToArray() ?? [],
            dto.SharedBy?.Where(item => !string.IsNullOrWhiteSpace(item)).Select(item => item.Trim()).ToArray() ?? [],
            ParseHexOptional(dto.IdentityCommand) is { } command ? (ushort)command : null,
            ParseHexBytes(dto.KeyboardV3FlagsCandidates),
            dto.ReceiverOnly ?? false,
            dto.DisplayName?.Trim() ?? "",
            status,
            ReadCapabilities(dto.Capabilities, dto.Id ?? "transport"),
            ReadActiveOperations(dto.ActiveOperations, dto.Id ?? "transport"),
            Required(dto.Source, "transports[].source"),
            dto.Note?.Trim() ?? "",
            dto.Uniqueness?.Trim() ?? "");
    }

    private static MchoseFingerprintSpec ToFingerprint(FingerprintDto dto)
        => new(
            ParseHexRequired(dto.Vid, "fingerprints[].vid"),
            ParseHexRequired(dto.Pid, "fingerprints[].pid"),
            ParseHexOptional(dto.UsagePage),
            ParseHexOptional(dto.Usage),
            dto.InputLength,
            dto.OutputLength,
            dto.FeatureLength,
            ParseHexOptional(dto.ReportId) is { } reportId ? (byte)reportId : null,
            Required(dto.ModelId, "fingerprints[].modelId"),
            Required(dto.Protocol, "fingerprints[].protocol"),
            dto.RequireAck ?? true,
            Required(dto.Source, "fingerprints[].source"));

    private static CapabilitySet ReadCapabilities(Dictionary<string, string>? declared, string owner)
    {
        if (declared is null || declared.Count == 0) return CapabilitySet.Empty;
        var pairs = new List<KeyValuePair<DeviceCapability, CapabilityState>>(declared.Count);
        foreach (var (name, state) in declared)
        {
            if (!ProtocolSpecLoader.CapabilityNames.TryGetValue(name, out var capability))
                throw new InvalidOperationException($"{ResourceName}: {owner} 的 capabilities.{name} 不是已知能力");
            var parsed = (state ?? "").Trim().ToLowerInvariant() switch
            {
                "supported" => CapabilityState.Supported,
                "unsupported" => CapabilityState.Unsupported,
                "unverified" => CapabilityState.Unverified,
                var other => throw new InvalidOperationException(
                    $"{ResourceName}: {owner} 的 capabilities.{name} 状态 \"{other}\" 非法"),
            };
            pairs.Add(new(capability, parsed));
        }
        return CapabilitySet.Create(pairs);
    }

    private static IReadOnlySet<ActiveOperation> ReadActiveOperations(string[]? declared, string owner)
    {
        var result = new HashSet<ActiveOperation>();
        foreach (var name in declared ?? [])
        {
            if (!ActiveOperationNames.ByName.TryGetValue(name, out var operation))
                throw new InvalidOperationException(
                    $"{ResourceName}: {owner} 的 activeOperations 含未知操作 \"{name}\"");
            result.Add(operation);
        }
        return result;
    }

    private static string Required(string? text, string field)
        => string.IsNullOrWhiteSpace(text)
            ? throw new InvalidOperationException($"{ResourceName}: {field} 不能为空")
            : text.Trim();

    private static ushort ParseHexRequired(string? text, string field)
        => TryParseHex(text, out var value)
            ? (ushort)value
            : throw new InvalidOperationException($"{ResourceName}: {field} 不是合法十六进制");

    private static int? ParseHexOptional(string? text)
        => string.IsNullOrWhiteSpace(text) ? null : TryParseHex(text, out var value) ? value : null;

    private static byte? ParseHexByteOptional(string? text)
        => ParseHexOptional(text) is { } value && value is >= byte.MinValue and <= byte.MaxValue
            ? (byte)value
            : null;

    private static byte[] ParseHexBytes(string[]? values)
        => values is null
            ? []
            : values.Select(value => ParseHexOptional(value))
                .Where(value => value is { } parsed && parsed >= byte.MinValue && parsed <= byte.MaxValue)
                .Select(value => (byte)value!.Value)
                .ToArray();

    private static bool TryParseHex(string? text, out int value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
        return int.TryParse(s, System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture, out value);
    }

    private sealed record LedgerData(
        IReadOnlyList<MchoseModelSpec> Models,
        Dictionary<string, MchoseModelSpec> ModelsById,
        IReadOnlyList<MchoseTransportSpec> Transports,
        Dictionary<string, MchoseTransportSpec> TransportsById,
        IReadOnlyList<MchoseIdentitySpec> Identities,
        IReadOnlyList<MchoseFingerprintSpec> Fingerprints);

    private sealed class RootDto
    {
        public int SchemaVersion { get; set; }
        public string? Brand { get; set; }
        public JsonElement? Source { get; set; }
        public List<ModelDto>? Models { get; set; }
        public List<IdentityDto>? Identities { get; set; }
        public List<TransportDto>? Transports { get; set; }
        public List<FingerprintDto>? Fingerprints { get; set; }
    }

    private sealed class ModelDto
    {
        public string? Id { get; set; }
        public string? Model { get; set; }
        public string? Kind { get; set; }
        public string? Protocol { get; set; }
        public string? IdentificationPath { get; set; }
        public string? Status { get; set; }
        public string? KeyboardV3Flags { get; set; }
        public Dictionary<string, string>? Capabilities { get; set; }
        public string[]? ActiveOperations { get; set; }
        public string? Source { get; set; }
    }

    private sealed class IdentityDto
    {
        public string? Vid { get; set; }
        public string? Pid { get; set; }
        public string? UsagePage { get; set; }
        public string? Usage { get; set; }
        public int? InputLength { get; set; }
        public int? OutputLength { get; set; }
        public int? FeatureLength { get; set; }
        public int? FeatureLengthMin { get; set; }
        public string? ReportId { get; set; }
        public string? PathContains { get; set; }
        public int? Priority { get; set; }
        public string? Kind { get; set; }
        public string? ModelId { get; set; }
        public string? TransportId { get; set; }
        public bool? Runtime { get; set; }
        public string? Source { get; set; }
    }

    private sealed class TransportDto
    {
        public string? Id { get; set; }
        public string? Vid { get; set; }
        public string? Pid { get; set; }
        public string? Role { get; set; }
        public string[]? Protocols { get; set; }
        public string[]? SharedBy { get; set; }
        public string? IdentityCommand { get; set; }
        public string[]? KeyboardV3FlagsCandidates { get; set; }
        public bool? ReceiverOnly { get; set; }
        public string? DisplayName { get; set; }
        public string? Status { get; set; }
        public Dictionary<string, string>? Capabilities { get; set; }
        public string[]? ActiveOperations { get; set; }
        public string? Source { get; set; }
        public string? Note { get; set; }
        public string? Uniqueness { get; set; }
    }

    private sealed class FingerprintDto
    {
        public string? Vid { get; set; }
        public string? Pid { get; set; }
        public string? UsagePage { get; set; }
        public string? Usage { get; set; }
        public int? InputLength { get; set; }
        public int? OutputLength { get; set; }
        public int? FeatureLength { get; set; }
        public string? ReportId { get; set; }
        public string? ModelId { get; set; }
        public string? Protocol { get; set; }
        public bool? RequireAck { get; set; }
        public string? Source { get; set; }
    }
}
