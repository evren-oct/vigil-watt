using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Mchose;

/// <summary>KeyboardV3 一条 0x0900 应答的字段；Connection/Charging 未映射时是 Unknown。</summary>
internal readonly record struct MchoseKeyboardV3Reading(
    int Percent,
    ChargingState Charging,
    ConnectionKind Connection,
    ushort VendorId,
    ushort ProductId);

/// <summary>
/// 功 能： 加载 keyboard-v3 的帧/字段/码表规格；flags 允许为 null（未获真机前不发查询）。
/// 2026/12/13 12:00:00 20211
/// 规格在 specs/mchose.protocols.json 的顶层 keyboardV3，见 docs/architecture/mchose-vendor-identity-plan.md §6.2。
/// </summary>
internal sealed class MchoseKeyboardV3Spec
{
    public const string ResourceName = "VigilWatt.Core.Plugins.Mchose.specs.mchose.protocols.json";

    private static readonly Lazy<MchoseKeyboardV3Spec> Current = new(Load);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    public static MchoseKeyboardV3Spec Instance => Current.Value;

    public string ProtocolName { get; }
    public byte ReportId { get; }
    public byte Version { get; }
    public byte? Flags { get; }
    public int FrameLength { get; }
    public int PayloadOffset { get; }
    public ushort IdentityCommand { get; }
    public int MinPayloadLength { get; }
    public int[] TryOffsets { get; }
    public int MinPercent { get; }
    public int MaxPercent { get; }
    public FieldSpec Vid { get; }
    public FieldSpec Pid { get; }
    public FieldSpec ConnectStatus { get; }
    public FieldSpec ChargeStatus { get; }
    public FieldSpec Battery { get; }
    public FieldSpec GameMode { get; }
    public Dictionary<int, string> ConnectMap { get; }
    public Dictionary<int, string> ChargeMap { get; }

    private MchoseKeyboardV3Spec(RootDto root)
    {
        var dto = root.KeyboardV3
            ?? throw new InvalidOperationException($"{ResourceName}: 缺少 keyboardV3");
        ProtocolName = Required(dto.Protocol, "keyboardV3.protocol");
        ReportId = ToByte(dto.ReportId, "keyboardV3.reportId");
        Version = ToByte(dto.Version, "keyboardV3.version");
        Flags = dto.Flags is { } flags ? ToByte(flags, "keyboardV3.flags") : null;
        FrameLength = Positive(dto.FrameLength, "keyboardV3.frameLength");
        PayloadOffset = NonNegative(dto.PayloadOffset, "keyboardV3.payloadOffset");
        IdentityCommand = ParseHexUShort(dto.IdentityCommand, "keyboardV3.identityCommand");

        var response = dto.Response
            ?? throw new InvalidOperationException($"{ResourceName}: 缺少 keyboardV3.response");
        MinPayloadLength = Positive(response.MinPayloadLength, "keyboardV3.response.minPayloadLength");
        TryOffsets = response.TryOffsets is { Length: > 0 } offsets ? offsets : [0, 1];
        MinPercent = response.ValidPercent?.Min ?? 1;
        MaxPercent = response.ValidPercent?.Max ?? 100;
        if (MinPercent < 0 || MaxPercent > 100 || MinPercent > MaxPercent)
            throw new InvalidOperationException($"{ResourceName}: keyboardV3.response.validPercent 非法");

        var fields = response.Fields
            ?? throw new InvalidOperationException($"{ResourceName}: 缺少 keyboardV3.response.fields");
        Vid = BuildField(fields.Vid, "vid");
        Pid = BuildField(fields.Pid, "pid");
        ConnectStatus = BuildField(fields.ConnectStatus, "connectStatus");
        ChargeStatus = BuildField(fields.ChargeStatus, "chargeStatus");
        Battery = BuildField(fields.Battery, "battery");
        GameMode = BuildField(fields.GameMode, "gameMode");
        ConnectMap = BuildMap(response.ConnectMap, "connectMap");
        ChargeMap = BuildMap(response.ChargeMap, "chargeMap");

        if (PayloadOffset < 8 || PayloadOffset + MinPayloadLength > FrameLength)
            throw new InvalidOperationException($"{ResourceName}: keyboardV3 payload 范围非法");
    }

    private static MchoseKeyboardV3Spec Load()
    {
        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"嵌入资源缺失: {ResourceName}");
        var root = JsonSerializer.Deserialize<RootDto>(stream, JsonOptions)
            ?? throw new InvalidOperationException($"{ResourceName} 解析失败");
        return new MchoseKeyboardV3Spec(root);
    }

    private static FieldSpec BuildField(FieldDto? dto, string name)
    {
        if (dto is null) throw new InvalidOperationException($"{ResourceName}: 缺少 keyboardV3.response.fields.{name}");
        if (dto.Offset < 0) throw new InvalidOperationException($"{ResourceName}: fields.{name}.offset 不能为负");
        return new FieldSpec
        {
            Offset = dto.Offset,
            Type = string.IsNullOrWhiteSpace(dto.Type) ? "u8" : dto.Type.Trim().ToLowerInvariant(),
        };
    }

    private static Dictionary<int, string> BuildMap(Dictionary<string, string>? map, string field)
    {
        var result = new Dictionary<int, string>();
        if (map is null) return result;
        foreach (var (key, value) in map)
        {
            if (!int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code))
                throw new InvalidOperationException($"{ResourceName}: keyboardV3.{field} 的键 \"{key}\" 不是整数");
            result[code] = value.Trim().ToLowerInvariant();
        }
        return result;
    }

    private static string Required(string? text, string field)
        => string.IsNullOrWhiteSpace(text)
            ? throw new InvalidOperationException($"{ResourceName}: {field} 不能为空")
            : text.Trim();

    private static byte ToByte(int? value, string field)
    {
        if (value is not { } number || number < byte.MinValue || number > byte.MaxValue)
            throw new InvalidOperationException($"{ResourceName}: {field} 超出 byte 范围");
        return (byte)number;
    }

    private static int Positive(int? value, string field)
        => value is > 0 ? value.Value : throw new InvalidOperationException($"{ResourceName}: {field} 必须为正数");

    private static int NonNegative(int? value, string field)
        => value is >= 0 ? value.Value : throw new InvalidOperationException($"{ResourceName}: {field} 不能为负");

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

    internal sealed class FieldSpec
    {
        public required int Offset { get; init; }
        public required string Type { get; init; }
    }

    private sealed class RootDto
    {
        public int SchemaVersion { get; set; }
        public KeyboardV3Dto? KeyboardV3 { get; set; }
    }

    private sealed class KeyboardV3Dto
    {
        public string? Protocol { get; set; }
        public int? ReportId { get; set; }
        public int? Version { get; set; }
        public int? Flags { get; set; }
        public int? FrameLength { get; set; }
        public int? PayloadOffset { get; set; }
        public string? IdentityCommand { get; set; }
        public ResponseDto? Response { get; set; }
    }

    private sealed class ResponseDto
    {
        public int[]? TryOffsets { get; set; }
        public int? MinPayloadLength { get; set; }
        public ValidPercentDto? ValidPercent { get; set; }
        public FieldsDto? Fields { get; set; }
        public Dictionary<string, string>? ConnectMap { get; set; }
        public Dictionary<string, string>? ChargeMap { get; set; }
    }

    private sealed class ValidPercentDto
    {
        public int? Min { get; set; }
        public int? Max { get; set; }
    }

    private sealed class FieldsDto
    {
        public FieldDto? Vid { get; set; }
        public FieldDto? Pid { get; set; }
        public FieldDto? ConnectStatus { get; set; }
        public FieldDto? ChargeStatus { get; set; }
        public FieldDto? Battery { get; set; }
        public FieldDto? GameMode { get; set; }
    }

    private sealed class FieldDto
    {
        public int Offset { get; set; }
        public string? Type { get; set; }
    }
}
