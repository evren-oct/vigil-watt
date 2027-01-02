using System.Text.Json;
using System.Text.Json.Serialization;
using VigilWatt.Core.DeviceIcons;
using VigilWatt.Core.Models;

using VigilWatt.Core.Localization;
namespace VigilWatt.Core.Settings;

/// <summary>
/// 功 能： 保存单台设备的名称、图标与产品图配色覆盖值。
/// 2026/10/18 12:19:45 20211
/// </summary>
[JsonConverter(typeof(DeviceCustomizationJsonConverter))]
public sealed class DeviceCustomization
{
    public string? Name { get; set; }
    public DeviceKind? IconKind { get; set; }
    public DeviceIconSelection? Icon { get; internal set; }
    /// <summary>产品图配色 key（如 <c>color-pink-side</c>）；null = 用清单默认色。</summary>
    public string? ImageKey { get; set; }
    /// <summary>改名前的设备原名：离线墓碑不带身份，只能靠它匹配产品图（device-images.md §4）。</summary>
    public string? OriginalName { get; set; }

    [JsonIgnore] internal JsonElement? UnparsedIcon { get; set; }
    [JsonIgnore] internal Dictionary<string, JsonElement>? ExtraData { get; set; }
    [JsonIgnore] public bool HasUnparsedIcon => UnparsedIcon.HasValue;

    public void SetIconSelection(DeviceIconSelection selection)
    {
        if (!selection.IsCanonical)
            throw new ArgumentException(UiText.Get("S_b23e05f46a", UiText.Get("S_b23e05f46a", "显式修改图标必须使用规范化的新选择。")), nameof(selection));
        Icon = selection;
        UnparsedIcon = null;
        IconKind = selection.IsCanonical &&
                   DeviceIconNames.TryParseSource(selection.Source, out var source) &&
                   source == DeviceIconSource.BuiltIn
            ? BuiltInDeviceIconCatalog.LegacyKind(selection.Key)
            : null;
    }

    public bool HasValues() =>
        !string.IsNullOrWhiteSpace(Name) ||
        Icon != null ||
        UnparsedIcon.HasValue ||
        IconKind.HasValue ||
        !string.IsNullOrWhiteSpace(ImageKey);
}

public static class DeviceCustomizationResolver
{
    public static DeviceStatus ApplyName(DeviceStatus source, IReadOnlyDictionary<string, DeviceCustomization> customizations)
    {
        var result = source.Clone();
        if (customizations.TryGetValue(source.Id, out var custom) && !string.IsNullOrWhiteSpace(custom.Name))
            result.Name = custom.Name;
        return result;
    }

    public static DeviceStatus Apply(DeviceStatus source, IReadOnlyDictionary<string, DeviceCustomization> customizations)
    {
        var result = source.Clone();
        if (customizations.TryGetValue(source.Id, out var custom))
        {
            if (!string.IsNullOrWhiteSpace(custom.Name)) result.Name = custom.Name;
        }
        return result;
    }

    public static string DisplayName(string id, string fallback, IReadOnlyDictionary<string, DeviceCustomization> customizations) =>
        customizations.TryGetValue(id, out var custom) && !string.IsNullOrWhiteSpace(custom.Name)
            ? custom.Name
            : fallback;

    public static string? ImageKey(string id, IReadOnlyDictionary<string, DeviceCustomization> customizations) =>
        customizations.TryGetValue(id, out var custom) && !string.IsNullOrWhiteSpace(custom.ImageKey)
            ? custom.ImageKey
            : null;
}

internal sealed class DeviceCustomizationJsonConverter : JsonConverter<DeviceCustomization>
{
    public override DeviceCustomization? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        using var document = JsonDocument.ParseValue(ref reader);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new JsonException(UiText.Get("S_f467a2cf4b", UiText.Get("S_f467a2cf4b", "设备自定义配置必须是对象。")));

        var result = new DeviceCustomization();
        foreach (var property in document.RootElement.EnumerateObject())
        {
            switch (property.Name)
            {
                case "Name":
                    result.Name = ReadNullableString(property.Value, property.Name);
                    break;
                case "IconKind":
                    result.IconKind = ReadLegacyKind(property.Value);
                    break;
                case "ImageKey":
                    result.ImageKey = ReadNullableString(property.Value, property.Name);
                    break;
                case "OriginalName":
                    result.OriginalName = ReadNullableString(property.Value, property.Name);
                    break;
                case "Icon":
                    ReadIcon(result, property.Value, options);
                    break;
                default:
                    result.ExtraData ??= new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                    result.ExtraData[property.Name] = property.Value.Clone();
                    break;
            }
        }
        return result;
    }

    public override void Write(Utf8JsonWriter writer, DeviceCustomization value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        WriteNullableString(writer, "Name", value.Name);
        var legacyKind = LegacyKindForWrite(value);
        if (legacyKind.HasValue)
            writer.WriteNumber("IconKind", (int)legacyKind.Value);
        else
            writer.WriteNull("IconKind");
        WriteNullableString(writer, "ImageKey", value.ImageKey);
        WriteNullableString(writer, "OriginalName", value.OriginalName);
        if (value.Icon != null)
        {
            writer.WritePropertyName("Icon");
            JsonSerializer.Serialize(writer, value.Icon, options);
        }
        else if (value.UnparsedIcon is { } raw)
        {
            writer.WritePropertyName("Icon");
            raw.WriteTo(writer);
        }
        if (value.ExtraData != null)
        {
            foreach (var (name, raw) in value.ExtraData)
            {
                writer.WritePropertyName(name);
                raw.WriteTo(writer);
            }
        }
        writer.WriteEndObject();
    }

    private static DeviceKind? LegacyKindForWrite(DeviceCustomization value)
    {
        if (value.UnparsedIcon.HasValue) return null;
        if (value.Icon == null) return value.IconKind;
        return DeviceIconNames.TryParseSource(value.Icon.Source, out var source) &&
               source == DeviceIconSource.BuiltIn
            ? BuiltInDeviceIconCatalog.LegacyKind(value.Icon.Key)
            : null;
    }

    private static void ReadIcon(DeviceCustomization target, JsonElement value, JsonSerializerOptions options)
    {
        if (value.ValueKind == JsonValueKind.Null) return;
        try
        {
            target.Icon = JsonSerializer.Deserialize<DeviceIconSelection>(value, options);
            target.UnparsedIcon = null;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            target.Icon = null;
            target.UnparsedIcon = value.Clone();
        }
    }

    private static DeviceKind? ReadLegacyKind(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
            return (DeviceKind)number;
        throw new JsonException(UiText.Get("S_189f2f3ceb", UiText.Get("S_189f2f3ceb", "IconKind 必须是数字或 null。")));
    }

    private static string? ReadNullableString(JsonElement value, string name) =>
        value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Null => null,
            _ => throw new JsonException(UiText.Format("S_c0350314e4", "{0} 必须是字符串或 null。", name)),
        };

    private static void WriteNullableString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value == null) writer.WriteNull(name);
        else writer.WriteString(name, value);
    }
}
