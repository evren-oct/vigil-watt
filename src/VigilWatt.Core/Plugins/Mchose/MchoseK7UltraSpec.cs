using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace VigilWatt.Core.Plugins.Mchose;

/// <summary>
/// 功 能： 加载 K7 Ultra 的品牌专属 Feature 规格；帧、码表与窗口全部来自 JSON。
/// 2026/12/05 12:00:00 20211
/// 只做数据校验与转换，不发帧；见 docs/hardware/brands/mchose.md §7。
/// </summary>
internal sealed class MchoseK7UltraSpec
{
    public const string ResourceName =
        "VigilWatt.Core.Plugins.Mchose.specs.mchose-k7-ultra.protocols.json";

    private static readonly Lazy<MchoseK7UltraSpec> Current = new(Load);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static MchoseK7UltraSpec Instance => Current.Value;

    public string ProtocolName { get; }
    public byte ReportId { get; }
    public byte[] QueryPayload { get; }
    public int ResponseLength { get; }
    public int PayloadOffset { get; }
    public int PayloadLength { get; }
    public byte PayloadXor { get; }
    public int WindowMs { get; }
    public int Attempts { get; }
    public int PollIntervalMs { get; }
    public NotificationSpec Notification { get; }
    public int[] InterfacePages { get; }
    public int MinFeatureLength { get; }
    public int MinBattery { get; }
    public int MaxBattery { get; }
    public int FullAt { get; }
    public FieldsSpec Fields { get; }

    private MchoseK7UltraSpec(RootDto root)
    {
        var feature = root.Feature
            ?? throw new InvalidOperationException($"{ResourceName}: 缺少 feature");
        ProtocolName = root.Protocol?.Trim()
            ?? throw new InvalidOperationException($"{ResourceName}: 缺少 protocol");
        ReportId = ToByte(feature.ReportId, "feature.reportId");
        QueryPayload = ParseHex(feature.QueryPayloadHex, "feature.queryPayloadHex");
        ResponseLength = Positive(feature.ResponseLength, "feature.responseLength");
        PayloadOffset = NonNegative(feature.PayloadOffset, "feature.payloadOffset");
        PayloadLength = Positive(feature.PayloadLength, "feature.payloadLength");
        PayloadXor = ToByte(feature.PayloadXor, "feature.payloadXor");
        WindowMs = Positive(feature.WindowMs, "feature.windowMs");
        Attempts = Positive(feature.Attempts, "feature.attempts");
        PollIntervalMs = Positive(feature.PollIntervalMs, "feature.pollIntervalMs");
        Notification = new NotificationSpec(
            feature.Notification?.ReportId is { } reportId ? ToByte(reportId, "feature.notification.reportId") : null,
            ParseHex(feature.Notification?.PrefixHex, "feature.notification.prefixHex"),
            feature.Notification?.AllowMissingReportId ?? false);
        InterfacePages = feature.InterfacePages?.ToArray()
            ?? throw new InvalidOperationException($"{ResourceName}: 缺少 feature.interfacePages");
        MinFeatureLength = Positive(feature.MinFeatureLength, "feature.minFeatureLength");
        MinBattery = NonNegative(feature.MinBattery, "feature.minBattery");
        MaxBattery = Positive(feature.MaxBattery, "feature.maxBattery");
        FullAt = Positive(feature.FullAt, "feature.fullAt");
        Fields = BuildFields(feature.Fields);

        if (QueryPayload.Length == 0)
            throw new InvalidOperationException($"{ResourceName}: queryPayloadHex 不能为空");
        if (Notification.Prefix.Length == 0)
            throw new InvalidOperationException($"{ResourceName}: notification.prefixHex 不能为空");
        if (ResponseLength < PayloadOffset + PayloadLength)
            throw new InvalidOperationException($"{ResourceName}: responseLength 小于 payload 范围");
        if (InterfacePages.Length == 0)
            throw new InvalidOperationException($"{ResourceName}: interfacePages 不能为空");
        if (MinBattery > MaxBattery || FullAt < MinBattery || FullAt > MaxBattery)
            throw new InvalidOperationException($"{ResourceName}: 电量范围非法");
        if (Fields.Vid is null || Fields.Pid is null || Fields.Firmware is null
            || Fields.ConnectMode is null || Fields.ConnectStatus is null
            || Fields.Battery is null || Fields.Charge is null)
            throw new InvalidOperationException($"{ResourceName}: feature.fields 缺少必需字段");
        ValidateField(Fields.Vid!, "vid", 2);
        ValidateField(Fields.Pid!, "pid", 2);
        ValidateField(Fields.Firmware!, "firmware", 4);
        ValidateField(Fields.ConnectMode!, "connectMode", 1);
        ValidateField(Fields.ConnectStatus!, "connectStatus", 1);
        ValidateField(Fields.Battery!, "battery", 1);
        ValidateField(Fields.Charge!, "charge", 1);
    }

    private void ValidateField(K7Field field, string name, int width)
    {
        if (field.Offset < 0 || field.Offset + width > PayloadLength)
            throw new InvalidOperationException($"{ResourceName}: fields.{name} 超出 payloadLength");
    }

    private static MchoseK7UltraSpec Load()
    {
        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"嵌入资源缺失: {ResourceName}");
        var root = JsonSerializer.Deserialize<RootDto>(stream, JsonOptions)
            ?? throw new InvalidOperationException($"{ResourceName} 解析失败");
        return new MchoseK7UltraSpec(root);
    }

    private static FieldsSpec BuildFields(FieldsDto? dto)
    {
        if (dto is null)
            throw new InvalidOperationException($"{ResourceName}: 缺少 feature.fields");
        return new FieldsSpec
        {
            Vid = BuildField(dto.Vid, "vid"),
            Pid = BuildField(dto.Pid, "pid"),
            Firmware = BuildField(dto.Firmware, "firmware"),
            ConnectMode = BuildField(dto.ConnectMode, "connectMode"),
            ConnectStatus = BuildField(dto.ConnectStatus, "connectStatus"),
            Battery = BuildField(dto.Battery, "battery"),
            Charge = BuildField(dto.Charge, "charge"),
        };
    }

    private static K7Field? BuildField(FieldDto? dto, string name)
    {
        if (dto is null) return null;
        if (dto.Offset < 0)
            throw new InvalidOperationException($"{ResourceName}: fields.{name}.offset 不能为负");
        return new K7Field
        {
            Offset = dto.Offset,
            Type = string.IsNullOrWhiteSpace(dto.Type) ? "u8" : dto.Type.Trim().ToLowerInvariant(),
            Mask = dto.Mask ?? 0xFF,
            Bit = dto.Bit ?? 0,
            Map = BuildMap(dto.Map, $"fields.{name}.map"),
            OnMiss = (dto.OnMiss ?? "unknown").Trim().ToLowerInvariant(),
        };
    }

    private static Dictionary<int, string>? BuildMap(
        Dictionary<string, string>? map, string field)
    {
        if (map is null) return null;
        var result = new Dictionary<int, string>();
        foreach (var (key, value) in map)
        {
            if (!int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code))
                throw new InvalidOperationException($"{ResourceName}: {field} 的键 \"{key}\" 不是整数");
            result[code] = value.Trim().ToLowerInvariant();
        }
        return result;
    }

    private static byte[] ParseHex(string? text, string field)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];
        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var result = new byte[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!byte.TryParse(parts[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
                throw new InvalidOperationException($"{ResourceName}: {field} 含非法十六进制 \"{parts[i]}\"");
            result[i] = value;
        }
        return result;
    }

    private static byte ToByte(int? value, string field)
    {
        if (value is not { } number || number < byte.MinValue || number > byte.MaxValue)
            throw new InvalidOperationException($"{ResourceName}: {field} 超出 byte 范围");
        return (byte)number;
    }

    private static int Positive(int? value, string field)
    {
        if (value is not { } number || number <= 0)
            throw new InvalidOperationException($"{ResourceName}: {field} 必须为正数");
        return number;
    }

    private static int NonNegative(int? value, string field)
    {
        if (value is not { } number || number < 0)
            throw new InvalidOperationException($"{ResourceName}: {field} 不能为负");
        return number;
    }

    internal sealed class NotificationSpec(byte? reportId, byte[] prefix, bool allowMissingReportId)
    {
        public byte? ReportId { get; } = reportId;
        public byte[] Prefix { get; } = prefix;
        public bool AllowMissingReportId { get; } = allowMissingReportId;
    }

    internal sealed class FieldsSpec
    {
        public K7Field? Vid { get; init; }
        public K7Field? Pid { get; init; }
        public K7Field? Firmware { get; init; }
        public K7Field? ConnectMode { get; init; }
        public K7Field? ConnectStatus { get; init; }
        public K7Field? Battery { get; init; }
        public K7Field? Charge { get; init; }
    }

    internal sealed class K7Field
    {
        public required int Offset { get; init; }
        public required string Type { get; init; }
        public required int Mask { get; init; }
        public required int Bit { get; init; }
        public Dictionary<int, string>? Map { get; init; }
        public required string OnMiss { get; init; }
    }

    private sealed class RootDto
    {
        public int SchemaVersion { get; set; }
        public string? Protocol { get; set; }
        public FeatureDto? Feature { get; set; }
    }

    private sealed class FeatureDto
    {
        public int? ReportId { get; set; }
        public string? QueryPayloadHex { get; set; }
        public int? ResponseLength { get; set; }
        public int? PayloadOffset { get; set; }
        public int? PayloadLength { get; set; }
        public int? PayloadXor { get; set; }
        public int? WindowMs { get; set; }
        public int? Attempts { get; set; }
        public int? PollIntervalMs { get; set; }
        public NotificationDto? Notification { get; set; }
        public int[]? InterfacePages { get; set; }
        public int? MinFeatureLength { get; set; }
        public int? MinBattery { get; set; }
        public int? MaxBattery { get; set; }
        public int? FullAt { get; set; }
        public FieldsDto? Fields { get; set; }
    }

    private sealed class NotificationDto
    {
        public int? ReportId { get; set; }
        public string? PrefixHex { get; set; }
        public bool AllowMissingReportId { get; set; }
    }

    private sealed class FieldsDto
    {
        public FieldDto? Vid { get; set; }
        public FieldDto? Pid { get; set; }
        public FieldDto? Firmware { get; set; }
        public FieldDto? ConnectMode { get; set; }
        public FieldDto? ConnectStatus { get; set; }
        public FieldDto? Battery { get; set; }
        public FieldDto? Charge { get; set; }
    }

    private sealed class FieldDto
    {
        public int Offset { get; set; }
        public string? Type { get; set; }
        public int? Mask { get; set; }
        public int? Bit { get; set; }
        public Dictionary<string, string>? Map { get; set; }
        public string? OnMiss { get; set; }
    }
}
