using System.Text.Json;
using System.Text.Json.Serialization;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Ganss;

/// <summary>
/// 功 能： 仅匹配有外部实录的 GS3075T，隔离共用集合上的其他键盘。
/// 2026/12/29 10:50:00 Codex
/// </summary>
internal static class GanssSonix
{
    private sealed record Spec(string Model, string Protocol, ushort Vid, ushort Pid, string Product,
        string Collection, ushort Page, ushort Usage, int Size, string Query, string Header,
        int Level, int Charge, byte Charging, byte Full, byte Discharging,
        string BatteryRead, string ChargingRead, bool AllowBatteryQuery, string Evidence);

    private static readonly Spec Route = Load();
    private static readonly byte[] Header = Convert.FromHexString(Route.Header);
    internal static string Model => Route.Model;
    internal static string Protocol => Route.Protocol;
    internal static bool Authorized => Route.AllowBatteryQuery && Route.BatteryRead == "supported";
    internal static readonly CapabilitySet Capabilities = CapabilitySet.Create(
        new Dictionary<DeviceCapability, CapabilityState>
        {
            [DeviceCapability.BatteryRead] = CapabilityState.Supported,
            [DeviceCapability.ChargingRead] = CapabilityState.Supported
        });

    private static Spec Load()
    {
        using var stream = typeof(GanssSonix).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Ganss.ganss-catalog.json")!;
        var s = JsonSerializer.Deserialize<Spec>(stream, new JsonSerializerOptions
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        }) ?? throw new InvalidDataException();
        var query = Convert.FromHexString(s.Query);
        var header = Convert.FromHexString(s.Header);
        if (query.Length < 2 || query.Length > s.Size || header.Length < 2 || header[0] != query[0] ||
            header[1] == query[1] || s.Level < header.Length || s.Level >= s.Size ||
            s.Charge < header.Length || s.Charge >= s.Size || s.Charge == s.Level ||
            s.Charging == s.Full || s.Charging == s.Discharging || s.Full == s.Discharging ||
            string.IsNullOrWhiteSpace(s.Product) || string.IsNullOrWhiteSpace(s.Evidence) ||
            s.BatteryRead != "supported" || s.ChargingRead != "supported")
            throw new InvalidDataException("Invalid GANSS route");
        return s;
    }

    internal static bool Matches(HidDeviceInfo info)
        => info.VendorId == Route.Vid && info.ProductId == Route.Pid &&
           info.UsagePage == Route.Page && info.Usage == Route.Usage &&
           info.InputReportLength == Route.Size && info.OutputReportLength == Route.Size &&
           info.OutputReportId == Header[0] && Route.Product.Equals(info.Product.Trim(), StringComparison.OrdinalIgnoreCase) &&
           info.DevicePath.Split('#') is [var bus, var id, ..] &&
           (bus.Equals(@"\\?\hid", StringComparison.OrdinalIgnoreCase) || bus.Equals("HID", StringComparison.OrdinalIgnoreCase)) &&
           id.Equals($"{info.VidPid}&{Route.Collection}", StringComparison.OrdinalIgnoreCase);

    // ReadInput 超时后句柄保留未完成读。发包前丢弃已排队的旧回复，持续有流量则跳过本轮。
    internal static async Task<bool> WaitForQuietAsync(HidDeviceHandle handle)
    {
        for (int i = 0; i < 4; i++)
        {
            var pending = await handle.ReadInputResultAsync(TimeSpan.FromMilliseconds(10)).ConfigureAwait(false);
            if (pending.TimedOut) return true;
            if (pending.Data == null) return false;
        }
        return false;
    }

    internal static byte[] Query()
    {
        var bytes = new byte[Route.Size];
        Convert.FromHexString(Route.Query).CopyTo(bytes, 0);
        return bytes;
    }

    internal static (int Percent, ChargingState Charging)? Decode(ReadOnlySpan<byte> frame)
    {
        if (frame.Length != Route.Size || !frame.StartsWith(Header) || frame[Route.Level] is 0 or > 100)
            return null;
        byte state = frame[Route.Charge], level = frame[Route.Level];
        return (level, state == Route.Charging ? ChargingState.Charging :
            state == Route.Full && level == 100 ? ChargingState.Full :
            state == Route.Discharging ? ChargingState.Discharging : ChargingState.Unknown);
    }
}
