using VigilWatt.Core.Hid;
using VigilWatt.Core.Plugins.Compx;
using VigilWatt.Core.Plugins.Vgn;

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
    VgnY2Exact,
    CompxSharedConfirmed,
    CompxSharedUnconfirmed,
}

internal sealed record DeviceOwnershipDecision(
    string DevicePath,
    DeviceOwnershipOutcome Outcome,
    string? OwnerPlugin,
    string? RoutedPlugin,
    DeviceOwnershipReason Reason);

/// <summary>
/// 功 能： 对已知重叠身份做纯归属裁决，输出唯一、冲突、未知或关闭路由。
/// 2026/12/21 21:20:00 20211
/// 裁决不开句柄、不发请求、不抢认领；共享握手由唯一路由持有者执行。
/// </summary>
internal sealed class DeviceOwnershipSnapshot
{
    private static readonly string[] SharedHolders = ["Aula", "Lingbao", "Mchose"];
    private readonly Dictionary<string, DeviceOwnershipDecision> _byPath;

    private DeviceOwnershipSnapshot(Dictionary<string, DeviceOwnershipDecision> byPath)
        => _byPath = byPath;

    public IReadOnlyCollection<DeviceOwnershipDecision> Decisions => _byPath.Values;

    public static DeviceOwnershipSnapshot Resolve(
        IReadOnlyList<HidDeviceInfo> devices,
        IReadOnlySet<string> enabledPlugins,
        IReadOnlyDictionary<string, string> confirmedSharedOwners)
    {
        var result = new Dictionary<string, DeviceOwnershipDecision>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in devices)
        {
            if (result.ContainsKey(info.DevicePath)) continue;
            result[info.DevicePath] = Decide(info, enabledPlugins, confirmedSharedOwners);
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
        HidDeviceInfo info, IReadOnlySet<string> enabled,
        IReadOnlyDictionary<string, string> confirmedSharedOwners)
    {
        if (VgnY2Codec.IsMatch(info.VendorId, info.ProductId, info.UsagePage, info.Usage,
                info.InputReportLength, info.OutputReportLength))
        {
            bool on = Contains(enabled, "Vgn");
            return new(info.DevicePath, on ? DeviceOwnershipOutcome.Unique : DeviceOwnershipOutcome.Disabled,
                "Vgn", on ? "Vgn" : null, DeviceOwnershipReason.VgnY2Exact);
        }

        if (!CompxSharedIdentity.IsSharedFingerprint(info))
            return new(info.DevicePath, DeviceOwnershipOutcome.Unknown, null, null, DeviceOwnershipReason.None);

        if (confirmedSharedOwners.TryGetValue(CompxSharedIdentity.KeyOf(info), out var owner))
        {
            bool on = Contains(enabled, owner);
            return new(info.DevicePath, on ? DeviceOwnershipOutcome.Unique : DeviceOwnershipOutcome.Disabled,
                owner, on ? owner : null, DeviceOwnershipReason.CompxSharedConfirmed);
        }

        var holder = SharedHolders.FirstOrDefault(name => Contains(enabled, name));
        return holder is null
            ? new(info.DevicePath, DeviceOwnershipOutcome.Disabled, null, null,
                DeviceOwnershipReason.CompxSharedUnconfirmed)
            : new(info.DevicePath, DeviceOwnershipOutcome.Ambiguous, null, holder,
                DeviceOwnershipReason.CompxSharedUnconfirmed);
    }

    private static bool Contains(IReadOnlySet<string> names, string name)
        => names.Contains(name) || names.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
}
