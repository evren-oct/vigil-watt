using System.Text.Json;
using System.Text.Json.Serialization;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Ausdom;

/// <summary>
/// 功 能：按 G04 被动帧子类型选取电量字段，活动位不作充电位。
/// 2026/10/31 22:50:34 Zen
/// 2026/12/26 15:00:00 Codex 将多种帧头及字段位置转入品牌目录。
/// </summary>
internal static class AusdomCodec
{
    private sealed record Frame(string Prefix, int Level);
    private sealed record Catalog(string Protocol, string Vendor, ushort Page, ushort Usage, int Size,
        Dictionary<string, string> Devices, Frame[] Frames, string Evidence);

    private static readonly Catalog Data = Load();
    private static readonly (byte[] Header, int Level)[] Frames = Data.Frames
        .Select(f => (Convert.FromHexString(f.Prefix), f.Level)).ToArray();

    private static Catalog Load()
    {
        using var stream = typeof(AusdomCodec).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Ausdom.ausdom-catalog.json") ?? throw new InvalidDataException("Missing Ausdom catalog");
        var data = JsonSerializer.Deserialize<Catalog>(stream, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        }) ?? throw new InvalidDataException("Empty Ausdom catalog");
        if (data.Devices.Count == 0 || data.Frames.Length == 0 || string.IsNullOrWhiteSpace(data.Evidence) ||
            data.Frames.Any(f => string.IsNullOrWhiteSpace(f.Prefix) || f.Level >= data.Size ||
                f.Level < Convert.FromHexString(f.Prefix).Length))
            throw new InvalidDataException("Invalid Ausdom catalog");
        return data;
    }

    internal static string Protocol => Data.Protocol;
    internal static string? Model(ushort pid) => Data.Devices.GetValueOrDefault(pid.ToString("X4"));

    internal static bool Matches(HidDeviceInfo info)
        => info.VendorId.ToString("X4") == Data.Vendor && Model(info.ProductId) != null
           && info.UsagePage == Data.Page && info.Usage == Data.Usage && info.InputReportLength == Data.Size;

    internal static (int Percent, ChargingState Charging)? TryParse(ReadOnlySpan<byte> input)
    {
        if (input.Length != Data.Size) return null;
        foreach (var (header, level) in Frames)
        {
            if (!input.StartsWith(header)) continue;
            int percent = input[level];
            return percent is >= 1 and <= 100 ? (percent, ChargingState.Unknown) : null;
        }
        return null;
    }
}
