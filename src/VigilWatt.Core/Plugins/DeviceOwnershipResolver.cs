using VigilWatt.Core.Hid;

namespace VigilWatt.Core.Plugins;

internal enum DeviceOwnershipOutcome
{
    Unknown,
    Unique,
    Ambiguous,
    Disabled,
}

internal enum DeviceOwnershipReason
{
    None,
    InterfaceMatch,
    ConfirmedShared,
    SharedUnconfirmed,
    Conflict,
}

internal enum OwnershipMatchKind
{
    InterfaceFingerprint,
    SharedSession,
}

internal sealed record DeviceOwnershipCandidate(
    string PluginName,
    string DeviceKey,
    OwnershipMatchKind MatchKind,
    string? SharedSessionGroup = null,
    int SharedPriority = 0)
{
    internal string? Implementation { get; init; }
}

internal sealed record DeviceOwnershipDecision(
    string DevicePath,
    DeviceOwnershipOutcome Outcome,
    string? OwnerPlugin,
    string? RoutedPlugin,
    DeviceOwnershipReason Reason);

/// <summary>
/// 功 能： 按插件提供的纯候选裁决唯一、冲突、未知或关闭路由。
/// 2026/12/21 21:20:00 20211
/// 裁决不开句柄、不发请求、不抢认领，也不依赖插件注册顺序。
/// </summary>
internal sealed class DeviceOwnershipSnapshot
{
    private readonly Dictionary<string, DeviceOwnershipDecision> _byPath;

    private DeviceOwnershipSnapshot(Dictionary<string, DeviceOwnershipDecision> byPath)
        => _byPath = byPath;

    public IReadOnlyCollection<DeviceOwnershipDecision> Decisions => _byPath.Values;

    public static DeviceOwnershipSnapshot Resolve(
        IReadOnlyList<HidDeviceInfo> devices,
        IReadOnlySet<string> enabledPlugins,
        IReadOnlyDictionary<string, string> confirmedSharedOwners,
        IReadOnlyDictionary<string, IReadOnlyList<DeviceOwnershipCandidate>> candidates)
    {
        var result = new Dictionary<string, DeviceOwnershipDecision>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in devices)
        {
            if (result.ContainsKey(info.DevicePath)) continue;
            candidates.TryGetValue(info.DevicePath, out var found);
            result[info.DevicePath] = Decide(
                info, found ?? Array.Empty<DeviceOwnershipCandidate>(),
                enabledPlugins, confirmedSharedOwners);
        }
        return new DeviceOwnershipSnapshot(result);
    }

    public IReadOnlyList<HidDeviceInfo> ForPlugin(
        IReadOnlyList<HidDeviceInfo> devices, string pluginName)
    {
        var routed = new List<HidDeviceInfo>();
        foreach (var info in devices)
        {
            if (!_byPath.TryGetValue(info.DevicePath, out var decision)
                || decision.Outcome == DeviceOwnershipOutcome.Unknown
                || string.Equals(decision.RoutedPlugin, pluginName, StringComparison.OrdinalIgnoreCase))
                routed.Add(info);
        }
        return routed;
    }

    private static DeviceOwnershipDecision Decide(
        HidDeviceInfo info,
        IReadOnlyList<DeviceOwnershipCandidate> found,
        IReadOnlySet<string> enabled,
        IReadOnlyDictionary<string, string> confirmedSharedOwners)
    {
        if (found.Count == 0)
            return new(info.DevicePath, DeviceOwnershipOutcome.Unknown, null, null,
                DeviceOwnershipReason.None);

        if (found.GroupBy(c => c.PluginName, StringComparer.OrdinalIgnoreCase)
            .Any(group => group.Select(c => c.Implementation).Distinct().Count() > 1))
            return new(info.DevicePath, DeviceOwnershipOutcome.Ambiguous, null, null,
                DeviceOwnershipReason.Conflict);

        var byPlugin = found
            .GroupBy(candidate => candidate.PluginName, StringComparer.OrdinalIgnoreCase)
            .Select(group => group
                .OrderBy(candidate => candidate.MatchKind)
                .ThenBy(candidate => candidate.SharedPriority)
                .ThenBy(candidate => candidate.DeviceKey, StringComparer.Ordinal)
                .First())
            .OrderBy(candidate => candidate.PluginName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        string sharedKey = $"{info.DevicePath}\0{info.Product}\0{info.SerialNumber}\0" +
                          $"{info.VendorId:X4}:{info.ProductId:X4}";
        if (confirmedSharedOwners.TryGetValue(sharedKey, out var confirmed))
        {
            var owner = byPlugin.FirstOrDefault(candidate =>
                string.Equals(candidate.PluginName, confirmed, StringComparison.OrdinalIgnoreCase));
            if (owner is null)
                return new(info.DevicePath, DeviceOwnershipOutcome.Unknown, null, null,
                    DeviceOwnershipReason.None);
            bool on = Contains(enabled, owner.PluginName);
            return new(info.DevicePath,
                on ? DeviceOwnershipOutcome.Unique : DeviceOwnershipOutcome.Disabled,
                owner.PluginName, on ? owner.PluginName : null,
                DeviceOwnershipReason.ConfirmedShared);
        }

        if (byPlugin.Count == 1)
        {
            var only = byPlugin[0];
            bool on = Contains(enabled, only.PluginName);
            return new(info.DevicePath,
                on ? DeviceOwnershipOutcome.Unique : DeviceOwnershipOutcome.Disabled,
                only.PluginName, on ? only.PluginName : null,
                DeviceOwnershipReason.InterfaceMatch);
        }

        string? sharedGroup = byPlugin[0].SharedSessionGroup;
        bool shared = sharedGroup is not null
            && byPlugin.All(candidate =>
                candidate.MatchKind == OwnershipMatchKind.SharedSession
                && string.Equals(candidate.SharedSessionGroup, sharedGroup, StringComparison.Ordinal));
        if (!shared)
            return new(info.DevicePath, DeviceOwnershipOutcome.Ambiguous, null, null,
                DeviceOwnershipReason.Conflict);

        var holder = byPlugin
            .OrderBy(candidate => candidate.SharedPriority)
            .ThenBy(candidate => candidate.PluginName, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(candidate => Contains(enabled, candidate.PluginName));
        return holder is null
            ? new(info.DevicePath, DeviceOwnershipOutcome.Disabled, null, null,
                DeviceOwnershipReason.SharedUnconfirmed)
            : new(info.DevicePath, DeviceOwnershipOutcome.Ambiguous, null, holder.PluginName,
                DeviceOwnershipReason.SharedUnconfirmed);
    }

    private static bool Contains(IReadOnlySet<string> names, string name)
        => names.Contains(name)
           || names.Any(value => string.Equals(value, name, StringComparison.OrdinalIgnoreCase));
}
