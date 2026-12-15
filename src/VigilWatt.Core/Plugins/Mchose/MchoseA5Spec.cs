using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace VigilWatt.Core.Plugins.Mchose;

/// <summary>
/// 功 能： 加载 A5 V2 Ultra Feature 帧常量；VID/PID/reportId/码表不再写在 codec 里。
/// 2026/12/13 12:00:00 20211
/// 数据在 specs/mchose.protocols.json 的顶层 mouseA5，见 docs/hardware/brands/mchose.md §6。
/// </summary>
internal sealed class MchoseA5Spec
{
    public const string ResourceName = "VigilWatt.Core.Plugins.Mchose.specs.mchose.protocols.json";

    private static readonly Lazy<MchoseA5Spec> Current = new(Load);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
    };

    public static MchoseA5Spec Instance => Current.Value;

    public ushort VendorId { get; }
    public ushort ProductId { get; }
    public byte ReportId { get; }
    public int PayloadLength { get; }
    public byte QueryFirstByte { get; }
    public byte NotificationReportId { get; }
    public byte[] NotificationPrefix { get; }
    public ushort[] BodyVendorIds { get; }
    public ushort[] BodyProductIds { get; }

    private MchoseA5Spec(RootDto root)
    {
        var dto = root.MouseA5
            ?? throw new InvalidOperationException($"{ResourceName}: 缺少 mouseA5");
        VendorId = ParseHexUShort(dto.Vid, "mouseA5.vid");
        ProductId = ParseHexUShort(dto.Pid, "mouseA5.pid");
        ReportId = ToByte(dto.ReportId, "mouseA5.reportId");
        PayloadLength = dto.PayloadLength is > 0
            ? dto.PayloadLength.Value
            : throw new InvalidOperationException($"{ResourceName}: mouseA5.payloadLength 必须为正数");
        QueryFirstByte = ParseHexByte(dto.QueryFirstByte, "mouseA5.queryFirstByte");
        NotificationReportId = ToByte(dto.NotificationReportId, "mouseA5.notificationReportId");
        NotificationPrefix = ParseHexBytes(dto.NotificationPrefix, "mouseA5.notificationPrefix");
        BodyVendorIds = ParseHexUShorts(dto.BodyVids, "mouseA5.bodyVids");
        BodyProductIds = ParseHexUShorts(dto.BodyPids, "mouseA5.bodyPids");
    }

    private static MchoseA5Spec Load()
    {
        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"嵌入资源缺失: {ResourceName}");
        var root = JsonSerializer.Deserialize<RootDto>(stream, JsonOptions)
            ?? throw new InvalidOperationException($"{ResourceName} 解析失败");
        return new MchoseA5Spec(root);
    }

    private static byte ToByte(int? value, string field)
    {
        if (value is not { } number || number < byte.MinValue || number > byte.MaxValue)
            throw new InvalidOperationException($"{ResourceName}: {field} 超出 byte 范围");
        return (byte)number;
    }

    private static ushort ParseHexUShort(string? text, string field)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidOperationException($"{ResourceName}: {field} 不能为空");
        var s = text.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
        return ushort.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new InvalidOperationException($"{ResourceName}: {field} 不是合法十六进制");
    }

    private static byte ParseHexByte(string? text, string field)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidOperationException($"{ResourceName}: {field} 不能为空");
        var s = text.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
        return byte.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new InvalidOperationException($"{ResourceName}: {field} 不是合法十六进制");
    }

    private static byte[] ParseHexBytes(string? text, string field)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var result = new byte[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            result[i] = ParseHexByte(parts[i], field);
        return result;
    }

    private static ushort[] ParseHexUShorts(string[]? values, string field)
        => values is null ? [] : values.Select(value => ParseHexUShort(value, field)).ToArray();

    private sealed class RootDto
    {
        public int SchemaVersion { get; set; }
        public MouseA5Dto? MouseA5 { get; set; }
    }

    private sealed class MouseA5Dto
    {
        public string? Vid { get; set; }
        public string? Pid { get; set; }
        public int? ReportId { get; set; }
        public int? PayloadLength { get; set; }
        public string? QueryFirstByte { get; set; }
        public int? NotificationReportId { get; set; }
        public string? NotificationPrefix { get; set; }
        public string[]? BodyVids { get; set; }
        public string[]? BodyPids { get; set; }
    }
}
