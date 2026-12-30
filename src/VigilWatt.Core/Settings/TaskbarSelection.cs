namespace VigilWatt.Core.Settings;

/// <summary>旧名称可代表多台尚未上线的设备。显式选择后才按通道 ID 保存。</summary>
public sealed record TaskbarSelection(string[] DeviceIds, string[] PendingLegacyNames, string[] LegacyExcludedIds)
{
    public void Validate()
    {
        if (DeviceIds == null || PendingLegacyNames == null || LegacyExcludedIds == null ||
            DeviceIds.Any(string.IsNullOrWhiteSpace) || PendingLegacyNames.Any(string.IsNullOrWhiteSpace) ||
            LegacyExcludedIds.Any(string.IsNullOrWhiteSpace))
            throw new System.Text.Json.JsonException("任务栏选择字段无效");
    }

    public static TaskbarSelection Read(AppSettings settings) =>
        settings.TaskbarBatterySelectionV2 ?? new([], (settings.TaskbarBatterySelectedDevices ?? [])
            .Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), []);

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsAll => DeviceIds.Length == 0 && PendingLegacyNames.Length == 0;

    public bool Selected(string id, string legacy) => DeviceIds.Contains(id, StringComparer.Ordinal)
        || (!LegacyExcludedIds.Contains(id, StringComparer.Ordinal)
            && PendingLegacyNames.Contains(legacy, StringComparer.OrdinalIgnoreCase));

    public TaskbarSelection Rename(string id, string before, string after)
    {
        if (PendingLegacyNames.Length == 0 || Selected(id, before) == Selected(id, after)) return this;
        return Selected(id, before)
            ? this with { DeviceIds = [.. DeviceIds, id] }
            : this with { LegacyExcludedIds = [.. LegacyExcludedIds, id] };
    }
}
