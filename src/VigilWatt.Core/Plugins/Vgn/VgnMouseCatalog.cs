using System.Text.Json;
using System.Text.Json.Serialization;
using VigilWatt.Core.Hid;

namespace VigilWatt.Core.Plugins.Vgn;

/// <summary>官方鼠标身份与允许执行的电量查询分开。无 query 的记录仅用于识别和排除误认。</summary>
internal static class VgnMouseCatalog
{
    internal const string Kc2 = "vgn-kc2";
    internal const string Y2 = "vgn-y2";
    internal const string F1Pm = "vgn-f1-pm";

    internal sealed record Entry(string Id, string Family, string Model, string? Query = null, byte? ReplyId = null);
    private static readonly Dictionary<(ushort, ushort), Entry> Entries = Load();

    private static Dictionary<(ushort, ushort), Entry> Load()
    {
        using var stream = typeof(VgnMouseCatalog).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Vgn.vgn-mice.json") ?? throw new InvalidDataException("Missing VGN mouse catalog");
        var rows = JsonSerializer.Deserialize<Entry[]>(stream, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        }) ?? throw new InvalidDataException("Empty VGN mouse catalog");
        var result = new Dictionary<(ushort, ushort), Entry>();
        foreach (var row in rows)
        {
            if (row.Id is not { Length: 9 } || row.Id[4] != ':' || row.Model is null ||
                row.Family is not (Kc2 or Y2 or F1Pm) ||
                (row.Query == "turboPlus") != row.ReplyId.HasValue ||
                (row.Query, row.Family) is not ((null, _) or ("turboPlus", Kc2) or ("f1v5", Kc2) or ("f2", Y2)))
                throw new InvalidDataException($"Invalid VGN route: {row.Id}");
            result.Add((Convert.ToUInt16(row.Id[..4], 16), Convert.ToUInt16(row.Id[5..], 16)), row);
        }
        return result;
    }

    internal static Entry? Match(HidDeviceInfo info)
    {
        if (!Entries.TryGetValue((info.VendorId, info.ProductId), out var row)) return null;
        if (row.Family == Kc2)
        {
            if (row.Query == "f1v5")
                return VgnCodec.IsMatch(info.VendorId, info.ProductId, info.UsagePage, info.Usage,
                    info.InputReportLength, info.OutputReportLength) ? row : null;
            if (info.UsagePage != VgnCodec.VendorUsagePage || info.Usage != VgnCodec.VendorUsage ||
                info.InputReportLength != VgnCodec.FrameLength || info.OutputReportLength != VgnCodec.FrameLength)
                return null;
        }
        else if (row.Query == "f2")
            return VgnY2Codec.IsMatch(info.VendorId, info.ProductId, info.UsagePage, info.Usage,
                info.InputReportLength, info.OutputReportLength) ? row : null;
        else if (info.UsagePage != VgnY2Codec.VendorUsagePage || info.Usage != VgnY2Codec.VendorUsage ||
                 info.InputReportLength != VgnY2Codec.FrameLength || info.OutputReportLength != VgnY2Codec.FrameLength)
            return null;
        return row;
    }

    internal static Entry? Active(HidDeviceInfo info)
    {
        var row = Match(info);
        if (row?.Query is null) return null;
        if (row.Query == "turboPlus")
        {
            // 官方路径 mi_01。只核对 HID 硬件 ID，不接受实例串或序列号中的同名片段。
            var parts = info.DevicePath.Split('#');
            if (row.Id != "391D:1A21" || parts.Length < 3 || !parts[1].Split('&').Contains("mi_01", StringComparer.OrdinalIgnoreCase)
                || (info.OutputReportId.HasValue && info.OutputReportId != VgnCodec.ReportId))
                return null;
        }
        return row;
    }

    internal static bool UsesSharedChannel(HidDeviceInfo info)
        => Match(info)?.Family is Y2 or F1Pm;
}
