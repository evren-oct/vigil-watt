using System.Text.Json;
using System.Text.Json.Serialization;

using VigilWatt.Core.Localization;
namespace VigilWatt.Core.Settings;

public enum DeviceIconSource
{
    Auto,
    BuiltIn,
    Custom,
}

public enum DeviceIconColorMode
{
    Original,
    Battery,
}

public static class DeviceIconNames
{
    public const string Auto = "Auto";
    public const string BuiltIn = "BuiltIn";
    public const string Custom = "Custom";
    public const string Original = "Original";
    public const string Battery = "Battery";

    public static string ToText(DeviceIconSource source) => source switch
    {
        DeviceIconSource.Auto => Auto,
        DeviceIconSource.BuiltIn => BuiltIn,
        DeviceIconSource.Custom => Custom,
        _ => Auto,
    };

    public static string ToText(DeviceIconColorMode mode) =>
        mode == DeviceIconColorMode.Battery ? Battery : Original;

    public static bool TryParseSource(string? text, out DeviceIconSource source)
    {
        if (string.Equals(text, Auto, StringComparison.OrdinalIgnoreCase))
        {
            source = DeviceIconSource.Auto;
            return true;
        }
        if (string.Equals(text, BuiltIn, StringComparison.OrdinalIgnoreCase))
        {
            source = DeviceIconSource.BuiltIn;
            return true;
        }
        if (string.Equals(text, Custom, StringComparison.OrdinalIgnoreCase))
        {
            source = DeviceIconSource.Custom;
            return true;
        }
        source = default;
        return false;
    }

    public static bool TryParseColorMode(string? text, out DeviceIconColorMode mode)
    {
        if (string.Equals(text, Original, StringComparison.OrdinalIgnoreCase))
        {
            mode = DeviceIconColorMode.Original;
            return true;
        }
        if (string.Equals(text, Battery, StringComparison.OrdinalIgnoreCase))
        {
            mode = DeviceIconColorMode.Battery;
            return true;
        }
        mode = default;
        return false;
    }
}

/// <summary>
/// 功 能： 单台设备的图标来源与参数，未知内容保留原始 JSON。
/// 2026/12/19 18:05:00 20211
/// </summary>
[JsonConverter(typeof(DeviceIconSelectionJsonConverter))]
public sealed class DeviceIconSelection
{
    public string? Source { get; private set; }
    public string? Key { get; private set; }
    public string? AssetId { get; private set; }
    public string? ColorMode { get; private set; }

    [JsonIgnore] public bool IsCanonical { get; private set; }
    [JsonIgnore] internal JsonElement Raw { get; private set; }

    public static DeviceIconSelection Auto() => new()
    {
        Source = DeviceIconNames.Auto,
        IsCanonical = true,
    };

    public static DeviceIconSelection BuiltIn(string key) => new()
    {
        Source = DeviceIconNames.BuiltIn,
        Key = key,
        IsCanonical = true,
    };

    public static DeviceIconSelection Custom(string assetId, DeviceIconColorMode colorMode) => new()
    {
        Source = DeviceIconNames.Custom,
        AssetId = assetId,
        ColorMode = DeviceIconNames.ToText(colorMode),
        IsCanonical = true,
    };

    internal static DeviceIconSelection Parse(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new JsonException(UiText.Get("S_ea8e2eea01", UiText.Get("S_ea8e2eea01", "设备图标配置必须是对象。")));

        var result = new DeviceIconSelection { Raw = element.Clone() };
        foreach (var property in element.EnumerateObject())
        {
            switch (property.Name)
            {
                case "Source":
                    result.Source = ReadString(property.Value, property.Name);
                    break;
                case "Key":
                    result.Key = ReadString(property.Value, property.Name);
                    break;
                case "AssetId":
                    result.AssetId = ReadString(property.Value, property.Name);
                    break;
                case "ColorMode":
                    result.ColorMode = ReadString(property.Value, property.Name);
                    break;
            }
        }
        return result;
    }

    private static string? ReadString(JsonElement value, string name) =>
        value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Null => null,
            _ => throw new JsonException(UiText.Format("S_351d11bb36", "设备图标字段 {0} 必须是字符串或 null。", name)),
        };

    internal void Write(Utf8JsonWriter writer)
    {
        if (!IsCanonical && Raw.ValueKind == JsonValueKind.Object)
        {
            Raw.WriteTo(writer);
            return;
        }

        writer.WriteStartObject();
        if (DeviceIconNames.TryParseSource(Source, out var source))
        {
            writer.WriteString("Source", DeviceIconNames.ToText(source));
            if (source == DeviceIconSource.BuiltIn && Key != null)
                writer.WriteString("Key", Key);
            else if (source == DeviceIconSource.Custom)
            {
                if (AssetId != null) writer.WriteString("AssetId", AssetId);
                if (DeviceIconNames.TryParseColorMode(ColorMode, out var mode))
                    writer.WriteString("ColorMode", DeviceIconNames.ToText(mode));
            }
        }
        else
        {
            if (Source != null) writer.WriteString("Source", Source);
            if (Key != null) writer.WriteString("Key", Key);
            if (AssetId != null) writer.WriteString("AssetId", AssetId);
            if (ColorMode != null) writer.WriteString("ColorMode", ColorMode);
        }
        writer.WriteEndObject();
    }
}

internal sealed class DeviceIconSelectionJsonConverter : JsonConverter<DeviceIconSelection>
{
    public override DeviceIconSelection? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        using var document = JsonDocument.ParseValue(ref reader);
        return DeviceIconSelection.Parse(document.RootElement);
    }

    public override void Write(Utf8JsonWriter writer, DeviceIconSelection value, JsonSerializerOptions options) =>
        value.Write(writer);
}
