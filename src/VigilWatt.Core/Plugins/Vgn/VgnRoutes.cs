using System.Text.Json;
using System.Text.Json.Serialization;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Vgn;

/// <summary>
/// 功 能：按官方目录、接口与单项证据选择 VGN 读取方式。
/// 2026/12/24 23:04:00 Codex
/// </summary>
internal static class VgnRoutes
{
    internal sealed record Rule(string Header, int MinSize, int MaxSize, int Level, int[][] Checks,
        string Kind = "Mouse", bool Feature = false, int? OutputSize = null, int[]? Sizes = null,
        string? Request = null, string? RequestChecksum = null, string? Checksum = null,
        int? ChecksumAt = null, int? Charge = null, int Mask = 255, int? Charging = null,
        int LevelMask = 255, Dictionary<int,int>? Levels = null, int? RejectEcho = null,
        string? Alternate = null)
    {
        public byte[] Signature { get; } = Convert.FromHexString(Header);
        public bool Fits(int size) => size >= MinSize && size <= MaxSize && (Sizes == null || Sizes.Contains(size));
    }

    internal sealed record Entry(string Id, string Family, string[] Models, string Path,
        ushort? Page, ushort? Usage, int[] Web, int[] Desktop, string? Legacy = null,
        string? Listen = null, string? Query = null, string? Evidence = null, string? BatteryRead = null,
        string? Product = null, ushort? Version = null, string? PassiveFallback = null)
    {
        public string Protocol => "vgn/" + (Query ?? Listen);
        public bool Feature => Query != null && Data.Rules[Query].Feature;
        public bool Enabled => Query != null && BatteryRead == "supported" && !string.IsNullOrWhiteSpace(Evidence)
            && Listen == null && Legacy == null;
    }

    private sealed record Table(Dictionary<string, Rule> Rules, Entry[] Devices);
    private static readonly Table Data = Load();
    private static readonly Dictionary<(ushort, ushort), Entry> Index = Data.Devices.ToDictionary(
        row => (Convert.ToUInt16(row.Id[..4], 16), Convert.ToUInt16(row.Id[5..], 16)));

    private static Table Load()
    {
        using var stream = typeof(VgnRoutes).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Vgn.vgn-catalog.json") ?? throw new InvalidDataException("Missing VGN catalog");
        var table = JsonSerializer.Deserialize<Table>(stream, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        }) ?? throw new InvalidDataException("Empty VGN catalog");
        foreach (var rule in table.Rules.Values)
        {
            if (rule.MinSize < 1 || rule.MaxSize < rule.MinSize || rule.Signature.Length == 0 ||
                rule.Signature.Length > rule.MinSize || rule.Level < 0 || rule.Level >= rule.MinSize ||
                rule.Checks.Any(c => c.Length < 3 || c[0] < 0 || c[0] >= rule.MinSize) ||
                (rule.Alternate != null && !table.Rules.ContainsKey(rule.Alternate)) ||
                (rule.Checksum == "tail" && (rule.ChecksumAt == null || rule.ChecksumAt < 0 || rule.ChecksumAt >= rule.MinSize)) ||
                rule.Charge < 0 || rule.Charge >= rule.MinSize ||
                rule.Checksum is not (null or "sum" or "vendor17" or "tail") ||
                rule.RequestChecksum is not (null or "sum" or "complement") ||
                (rule.Request != null && (rule.MinSize != rule.MaxSize ||
                    Convert.FromHexString(rule.Request).Length is 0 || rule.Request.Length > rule.MinSize * 2)))
                throw new InvalidDataException($"Invalid VGN rule {rule.Header}");
        }
        foreach (var row in table.Devices)
        {
            if (row.Id.Length != 9 || row.Id[4] != ':' ||
                ((row.Query != null || row.Listen != null) &&
                    (row.Page == null || row.Usage == null || string.IsNullOrWhiteSpace(row.Path))) ||
                (row.Query != null && (!row.Enabled || !table.Rules.TryGetValue(row.Query, out var query) ||
                    query.Request == null)) ||
                (row.PassiveFallback != null && (!row.Enabled || string.IsNullOrWhiteSpace(row.Product) ||
                    !table.Rules.TryGetValue(row.PassiveFallback, out var fallback) || fallback.Feature)) ||
                (row.Listen != null && (row.Legacy != null || !table.Rules.ContainsKey(row.Listen))))
                throw new InvalidDataException($"Invalid VGN entry {row.Id}");
        }
        return table;
    }

    internal static Entry? Find(ushort vid, ushort pid) => Index.GetValueOrDefault((vid, pid));

    internal static DeviceKind Kind(string protocol)
        => protocol.StartsWith("vgn/", StringComparison.Ordinal) && Data.Rules.TryGetValue(protocol[4..], out var rule)
            ? Enum.Parse<DeviceKind>(rule.Kind) : DeviceKind.Mouse;

    internal static Rule? ForInput(string mode, int size)
    {
        if (!Data.Rules.TryGetValue(mode, out var rule)) return null;
        if (rule.Fits(size)) return rule;
        return rule.Alternate != null && Data.Rules[rule.Alternate].Fits(size) ? Data.Rules[rule.Alternate] : null;
    }

    internal static bool MatchesPath(Entry row, string path)
    {
        var parts = path.Split('#');
        if (parts.Length < 3 || string.IsNullOrEmpty(row.Path)) return false;
        var tokens = parts[1].ToLowerInvariant().Split('&');
        if (tokens.Length < 3 || tokens[0] != "vid_" + row.Id[..4].ToLowerInvariant() ||
            tokens[1] != "pid_" + row.Id[5..].ToLowerInvariant()) return false;
        // 未知附加集合或总线标记不能丢弃后继续命中。
        return tokens.Skip(2).SequenceEqual(row.Path.Split('&'));
    }

    internal static Entry? Resolve(HidDeviceInfo info)
    {
        var row = Find(info.VendorId, info.ProductId);
        if (row == null || row.Legacy != null || row.Page != info.UsagePage || row.Usage != info.Usage ||
            !MatchesPath(row, info.DevicePath) || (row.Version != null && row.Version != info.Version) ||
            (row.Product != null && !row.Product.Equals(info.Product.Trim(), StringComparison.OrdinalIgnoreCase)
                && (row.PassiveFallback == null || !string.IsNullOrWhiteSpace(info.Product))))
            return null;

        if (row.Enabled)
        {
            var rule = Data.Rules[row.Query!];
            if (rule.Feature) return info.FeatureReportLength == rule.MinSize ? row : null;
            if (info.InputReportLength == rule.MinSize && info.OutputReportLength == rule.MinSize &&
                info.OutputReportId == Convert.FromHexString(rule.Request!)[0] &&
                (row.Product == null || !string.IsNullOrWhiteSpace(info.Product))) return row;
            if (row.PassiveFallback == null) return null;
            row = row with { Query = null, BatteryRead = null, Listen = row.PassiveFallback };
        }
        if (row.Listen == null || ForInput(row.Listen, info.InputReportLength) is not { } passive) return null;
        return passive.OutputSize == null || passive.OutputSize == info.OutputReportLength ? row : null;
    }

    internal static byte[] Request(Entry row)
    {
        if (!row.Enabled || !ReferenceEquals(row, Index.GetValueOrDefault(
                (Convert.ToUInt16(row.Id[..4], 16), Convert.ToUInt16(row.Id[5..], 16)))))
            throw new InvalidOperationException("No battery query for this identity");
        var rule = Data.Rules[row.Query!];
        var buffer = new byte[rule.MinSize];
        Convert.FromHexString(rule.Request!).CopyTo(buffer, 0);
        if (rule.RequestChecksum == "sum") buffer[^1] = Sum(buffer);
        if (rule.RequestChecksum == "complement") buffer[^1] = (byte)(255 - Sum(buffer));
        return buffer;
    }

    internal static byte Sum(ReadOnlySpan<byte> data)
    {
        int sum = 0;
        foreach (byte b in data) sum += b;
        return unchecked((byte)sum);
    }

    internal static string Display(HidDeviceInfo info)
    {
        var row = Find(info.VendorId, info.ProductId);
        if (row == null) return "VGN";
        string name = info.Product.Trim();
        if (row.Models.Length == 1 && row.Models[0] != "VGN USB Receiver") return row.Models[0];
        if (row.Legacy != null && row.Product != null)
        {
            foreach (var model in row.Models)
            {
                string product = model.Replace(" 2.4G Dongle", "", StringComparison.OrdinalIgnoreCase);
                if (model.Equals(name, StringComparison.OrdinalIgnoreCase) ||
                    product.Equals(name, StringComparison.OrdinalIgnoreCase)) return product;
            }
            return "键盘（型号未知）";
        }
        return row.Models.FirstOrDefault() ?? (name.Length == 0 ? "VGN" : name);
    }
}
