using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Mchose;

/// <summary>
/// 功 能： 迈从 A5 V2 Ultra 的电量查询流程（反码 Feature 0x11，见 MchoseA5Codec）。
/// 2026/10/19 21:04:08 kaniu
/// 型号/接口归属由 MchoseIdentityResolver 决定；这里只保留 Feature 读写流程。
/// </summary>
internal static class MchoseMouseProtocol
{
    public static async Task<(int? Percent, ChargingState Charging)?> QueryAsync(
        HidDeviceHandle handle, bool writesEnabled)
    {
        int length = MchoseA5Codec.PayloadLength + 1;
        if (!writesEnabled || !handle.SetFeature(MchoseA5Codec.ReportId,
                MchoseA5Codec.BuildBatteryQueryPayload(), ActiveOperation.BatteryRead, length))
            return null;
        var deadline = DateTime.UtcNow.AddMilliseconds(600);
        while (DateTime.UtcNow < deadline)
        {
            var notification = await handle.ReadInputAsync(TimeSpan.FromMilliseconds(100)).ConfigureAwait(false);
            if (notification == null || !MchoseA5Codec.IsBatteryNotification(notification)) continue;
            var input = handle.GetFeature(MchoseA5Codec.ReportId, ActiveOperation.BatteryRead, length);
            if (input != null && MchoseA5Codec.TryParse(input, out int percent, out var charging))
                return (percent, charging);
        }
        return null;
    }
}
