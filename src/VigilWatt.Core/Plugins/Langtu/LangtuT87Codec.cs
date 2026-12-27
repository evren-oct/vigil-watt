using System.Text.Json;
using System.Text.Json.Serialization;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Langtu;

/// <summary>
/// 功 能：狼途 T87 接收器的接口与首包电量解析。
/// 2026/11/17 16:40:00 meish
/// 2026/12/26 10:55:00 Codex 按实测集合和设备自报身份收紧匹配。
/// </summary>
internal static class LangtuT87Codec
{
    private sealed record Route(string Id, string Product, string Collection, ushort Page, ushort Usage,
        int Size, string Protocol, string Request, string Reply, int BodyOffset, string Body,
        int Level, int Charge, byte Discharging, byte Charging, string Evidence);

    private static readonly Route Data = Load();
    private static readonly byte[] Header = Convert.FromHexString(Data.Reply);
    private static readonly byte[] Body = Convert.FromHexString(Data.Body);
    internal static string Protocol => Data.Protocol;

    private static Route Load()
    {
        using var stream = typeof(LangtuT87Codec).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Langtu.langtu-catalog.json") ?? throw new InvalidDataException("Missing Langtu route");
        var r = JsonSerializer.Deserialize<Route>(stream, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        }) ?? throw new InvalidDataException("Empty Langtu route");
        int payload = r.Size - 1 - Convert.FromHexString(r.Reply).Length;
        if (string.IsNullOrWhiteSpace(r.Evidence) || string.IsNullOrWhiteSpace(r.Product) ||
            r.Request.Length == 0 || Convert.FromHexString(r.Request).Length > r.Size || r.Reply.Length == 0 ||
            r.Body.Length == 0 || r.BodyOffset < 0 || r.BodyOffset + Convert.FromHexString(r.Body).Length > payload ||
            r.Level < 0 || r.Level >= payload || r.Charge < 0 || r.Charge >= payload || r.Discharging == r.Charging)
            throw new InvalidDataException("Invalid Langtu route");
        return r;
    }

    internal static bool Matches(HidDeviceInfo info)
    {
        var parts = info.DevicePath.Split('#');
        return $"{info.VendorId:X4}:{info.ProductId:X4}" == Data.Id &&
            Data.Product.Equals(info.Product.Trim(), StringComparison.OrdinalIgnoreCase) &&
            parts.Length >= 3 && parts[0].Equals(@"\\?\hid", StringComparison.OrdinalIgnoreCase) &&
            parts[1].Equals($"vid_{info.VendorId:X4}&pid_{info.ProductId:X4}&{Data.Collection}",
                StringComparison.OrdinalIgnoreCase) &&
            info.UsagePage == Data.Page && info.Usage == Data.Usage &&
            info.InputReportLength == Data.Size && info.OutputReportLength == Data.Size &&
            info.OutputReportId == 0;
    }

    internal static byte[] BuildInfoRequest()
    {
        var frame = new byte[Data.Size];
        Convert.FromHexString(Data.Request).CopyTo(frame, 0);
        return frame;
    }

    internal static (int Percent, ChargingState Charging)? Decode(ReadOnlySpan<byte> frame)
    {
        if (frame.Length == Data.Size && frame[0] == 0) frame = frame[1..];
        if (frame.Length != Data.Size - 1 || !frame.StartsWith(Header)) return null;
        var payload = frame[Header.Length..];
        if (!payload[Data.BodyOffset..].StartsWith(Body)) return null;
        int percent = payload[Data.Level];
        if (percent > 100) return null;
        byte flag = payload[Data.Charge];
        var state = flag == Data.Charging ? ChargingState.Charging
            : flag == Data.Discharging ? ChargingState.Discharging : ChargingState.Unknown;
        return (percent, state);
    }
}
