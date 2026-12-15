using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Mchose;

/// <summary>
/// 功 能： 迈从主动查询门控——只有能力为 supported 的已解析接口才允许发查询帧。
/// 2026/12/13 12:00:00 20211
/// Pending 只允许身份查询；SharedFingerprint 只允许 ACK 探测。见 docs/hardware/safety.md §3。
/// </summary>
internal static class MchoseActiveQueryPolicy
{
    public static bool Allows(HidDeviceInfo info, string protocol)
        => Allows(MchoseIdentityResolver.Default.Resolve(info), protocol);

    public static bool Allows(MchoseResolution resolution, string protocol)
    {
        if (string.IsNullOrWhiteSpace(protocol)) return false;
        if (!string.Equals(resolution.Protocol, protocol, StringComparison.Ordinal)) return false;

        return resolution.State switch
        {
            MchoseResolutionState.ExactModel
                or MchoseResolutionState.ExactTransport
                or MchoseResolutionState.ReportedModel
                => resolution.Capabilities.Of(DeviceCapability.BatteryRead) == CapabilityState.Supported,
            MchoseResolutionState.SharedFingerprint => true,
            _ => false,
        };
    }

    /// <summary>身份查询独立于能力门控：Pending 还没有型号，不能拿 batteryRead 当放行条件。</summary>
    public static bool AllowsIdentityQuery(MchoseResolution resolution)
        => resolution.State == MchoseResolutionState.Pending
           && resolution.IdentityCommand.HasValue
           && resolution.Claimable;

    public static bool AllowsIdentityQuery(HidDeviceInfo info)
        => AllowsIdentityQuery(MchoseIdentityResolver.Default.Resolve(info));
}
