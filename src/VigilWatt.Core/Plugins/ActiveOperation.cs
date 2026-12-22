namespace VigilWatt.Core.Plugins;

/// <summary>
/// 功 能： 可单独授权的主机主动操作，与设备能力状态分开记录。
/// 2026/12/21 20:49:28 20211
/// </summary>
public enum ActiveOperation
{
    BatteryRead,
    ChargingRead,
    DpiRead,
    DpiLevelRead,
    RateRead,
    ConnectionRead,
    IdentityQuery,
    DiscoveryProbe,
    ManualDiagnostic,
}

internal static class ActiveOperationNames
{
    public static readonly IReadOnlyDictionary<string, ActiveOperation> ByName =
        new Dictionary<string, ActiveOperation>(StringComparer.Ordinal)
        {
            ["batteryRead"] = ActiveOperation.BatteryRead,
            ["chargingRead"] = ActiveOperation.ChargingRead,
            ["dpiRead"] = ActiveOperation.DpiRead,
            ["dpiLevelRead"] = ActiveOperation.DpiLevelRead,
            ["rateRead"] = ActiveOperation.RateRead,
            ["connectionRead"] = ActiveOperation.ConnectionRead,
            ["identityQuery"] = ActiveOperation.IdentityQuery,
            ["discoveryProbe"] = ActiveOperation.DiscoveryProbe,
            ["manualDiagnostic"] = ActiveOperation.ManualDiagnostic,
        };
}
