using System.Text.Json;
using System.Text.Json.Serialization;
using VigilWatt.Core.Hid;

namespace VigilWatt.Core.Plugins.Atk;

/// <summary>
/// 功 能：把已登记的设备身份与实际电量集合绑定，官方配置页不能单独授权查询。
/// 2026/12/25 20:26:00 Codex
/// </summary>
internal static class AtkRoutes
{
    internal enum Family { Mouse, Via, Register }

    internal sealed record Entry(string Pid, Family Family, string Group, bool Receiver,
        string? Model = null, string? Collection = null, string? Request = null);

    private sealed record Rule(string Protocol, ushort Page, ushort Usage, int Size, byte Report);
    private sealed record Catalog(string Vendor, Dictionary<Family, Rule> Rules, Entry[] Devices);

    private static readonly Catalog Data = Load();
    private static readonly Dictionary<string, Entry> Index = Data.Devices.ToDictionary(
        row => "pid_" + row.Pid, StringComparer.OrdinalIgnoreCase);

    private static Catalog Load()
    {
        using var stream = typeof(AtkRoutes).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Atk.atk-catalog.json") ?? throw new InvalidDataException("Missing ATK catalog");
        var data = JsonSerializer.Deserialize<Catalog>(stream, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            Converters = { new JsonStringEnumConverter<Family>(allowIntegerValues: false) }
        }) ?? throw new InvalidDataException("Empty ATK catalog");
        foreach (var row in data.Devices)
        {
            var rule = data.Rules[row.Family];
            if (row.Pid.Length != 4 || !row.Pid.All(Uri.IsHexDigit) ||
                (row.Family == Family.Register
                    ? row.Collection == null || row.Request == null || rule.Size != AtkFf05Codec.ReportLength ||
                      !AtkFf05Codec.ValidRequest(row.Request, rule.Report)
                    : row.Request != null || row.Collection != null))
                throw new InvalidDataException($"Invalid ATK route {row.Pid}");
        }
        return data;
    }

    internal static string Protocol(Family family) => Data.Rules[family].Protocol;

    internal static Entry? FromPath(string path)
    {
        var parts = path.Split('#');
        if (parts.Length < 3 || !parts[0].Equals(@"\\?\hid", StringComparison.OrdinalIgnoreCase)) return null;
        var tokens = parts[1].Split('&');
        if (tokens.Length < 3 || !tokens[0].Equals("vid_" + Data.Vendor, StringComparison.OrdinalIgnoreCase)
            || !Index.TryGetValue(tokens[1], out var row)) return null;
        if (row.Collection != null && !string.Join("&", tokens.Skip(2))
            .Equals(row.Collection, StringComparison.OrdinalIgnoreCase)) return null;
        return row;
    }

    internal static Entry? Resolve(HidDeviceInfo info)
    {
        if (info.VendorId != Convert.ToUInt16(Data.Vendor, 16) || FromPath(info.DevicePath) is not { } row ||
            info.ProductId != Convert.ToUInt16(row.Pid, 16)) return null;
        var rule = Data.Rules[row.Family];
        // VIA 可能未枚举到编号。仅允许进入候选，发送前必须再次读取句柄描述符。
        bool reportMatches = info.OutputReportId == rule.Report ||
            (row.Family == Family.Via && info.OutputReportId == null);
        return info.UsagePage == rule.Page && info.Usage == rule.Usage && reportMatches
            && info.InputReportLength == rule.Size && info.OutputReportLength == rule.Size ? row : null;
    }
}
