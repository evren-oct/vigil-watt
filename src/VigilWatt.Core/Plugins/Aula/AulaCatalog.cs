using System.Text.Json;
using System.Text.Json.Serialization;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Inphic;

namespace VigilWatt.Core.Plugins.Aula;

/// <summary>
/// 功 能：狼蛛接口路由与电量帧判定，目录证据见 docs/hardware/brands/aula.md。
/// 2026/12/25 08:39:00 Codex
/// </summary>
internal static class AulaCatalog
{
    internal sealed record Route(string Key, string Name, DeviceKind Kind, string Id, string[] Interfaces,
        ushort Page, ushort Usage, string Transport, int Size, string Header, int Level, string Evidence,
        string? Product = null, string? Manufacturer = null, ushort? Version = null, string? Request = null,
        int? Sequence = null, int? Charge = null, int? Flag = null, int? Online = null, int? Full = null,
        int? TagOffset = null, string[]? Tags = null, int? ChecksumStart = null, bool SuppressCharging100 = false,
        string? NextRequest = null, string? NextHeader = null)
    {
        public bool Passive => Transport == "listen";
        public bool Feature => Transport == "feature";
        public byte[] Prefix { get; } = Convert.FromHexString(Header);
        public byte[][] ModelTags { get; } = Tags?.Select(t => Convert.FromHexString(t)).ToArray() ?? [];
        public byte[] Build(byte sequence = 0, bool next = false)
        {
            var hex = next ? NextRequest : Request;
            if (Passive || hex == null || (Sequence != null && sequence == 0))
                throw new InvalidOperationException("AULA battery request not available");
            var frame = new byte[Size];
            Convert.FromHexString(hex).CopyTo(frame, 0);
            if (Sequence is int index) frame[index] = sequence;
            return frame;
        }
    }

    private sealed record Alias(string Name, string[] Prefixes, int TagOffset, string Tag,
        int StatusOffset, string Status, string Evidence, string OriginalTag, string OriginalName);
    internal sealed record HeadsetLayout(string Prefix, int Link, int Level)
    {
        public byte[] Signature { get; } = Convert.FromHexString(Prefix);
    }

    internal sealed record Headset(string Id, string AlternateId, string AlternateProduct, ushort Page,
        ushort Usage, int Size, string Header, int SilenceSeconds, HeadsetLayout[] Layouts)
    {
        public byte[] Signature { get; } = Convert.FromHexString(Header);
    }

    private sealed record Catalog(Alias SharedIn9, Route[] Routes, Headset Headset, Dictionary<string,string[]> Reserved);
    internal static Headset G9 => Data.Headset;
    private static readonly Catalog Data = Load();

    private static Catalog Load()
    {
        using var file = typeof(AulaCatalog).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Aula.aula-catalog.json") ?? throw new InvalidDataException("Missing AULA catalog");
        var catalog = JsonSerializer.Deserialize<Catalog>(file, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            Converters = { new JsonStringEnumConverter<DeviceKind>() }
        }) ?? throw new InvalidDataException("Empty AULA catalog");
        var h = catalog.Headset;
        if (h.Layouts.Length == 0 || h.Layouts.Any(l => l.Level >= h.Size || l.Link >= h.Size ||
                l.Link < 0 || l.Level < 0 || !l.Signature.AsSpan().StartsWith(h.Signature)))
            throw new InvalidDataException("Invalid AULA headset layout");
        var keys = new HashSet<string>();
        foreach (var r in catalog.Routes)
        {
            int?[] offsets = [r.Level, r.Charge, r.Flag, r.Sequence, r.TagOffset, r.Online, r.ChecksumStart];
            if (!keys.Add(r.Key) || string.IsNullOrWhiteSpace(r.Evidence) || r.Interfaces.Length == 0 ||
                r.Transport is not ("output" or "feature" or "listen") || r.Passive != (r.Request == null) ||
                r.Feature != r.Sequence.HasValue || (!r.Passive && string.IsNullOrWhiteSpace(r.Product)) ||
                r.Prefix.Length == 0 || r.Prefix.Length > r.Size || offsets.Any(i => i < 0 || i >= r.Size) ||
                r.TagOffset.HasValue != (r.ModelTags.Length > 0) ||
                r.ModelTags.Any(t => t.Length == 0 || r.TagOffset + t.Length > r.Size) ||
                (r.NextRequest == null) != (r.NextHeader == null) ||
                (r.NextRequest != null && (r.Feature || r.Passive)))
                throw new InvalidDataException($"Invalid AULA route {r.Key}");
            if (!r.Passive) _ = r.Build(1);
            if (r.NextRequest != null) _ = r.Build(next: true);
        }
        return catalog;
    }

    internal static DeviceKind? Kind(string protocol)
        => Data.Routes.FirstOrDefault(r => r.Key == protocol)?.Kind;

    // 商品名已确认的共享接收器不能被另一个品牌的宽泛 MI 匹配兜底。
    internal static bool Reserved(ushort vid, ushort pid, string product)
        => Data.Reserved.TryGetValue($"{vid:X4}:{pid:X4}", out var names)
            && names.Contains(product.Trim(), StringComparer.OrdinalIgnoreCase);

    internal static Route? Match(HidDeviceInfo info)
    {
        string id = $"{info.VendorId:X4}:{info.ProductId:X4}";
        foreach (var r in Data.Routes)
        {
            if (r.Id != id || r.Page != info.UsagePage || r.Usage != info.Usage ||
                (r.Product != null && !r.Product.Equals(info.Product.Trim(), StringComparison.OrdinalIgnoreCase)) ||
                (r.Manufacturer != null && !r.Manufacturer.Equals(info.Manufacturer.Trim(), StringComparison.OrdinalIgnoreCase)) ||
                (r.Version != null && r.Version != info.Version)) continue;
            var parts = info.DevicePath.Split('#');
            if (parts.Length < 3 || parts[2].Length == 0) return null;
            string hardware = parts[1].ToLowerInvariant();
            string prefix = $"vid_{info.VendorId:x4}&pid_{info.ProductId:x4}&";
            if (!hardware.StartsWith(prefix, StringComparison.Ordinal)) return null;
            var suffix = hardware[prefix.Length..];
            if (!r.Interfaces.Contains(suffix) &&
                !(suffix.Length == 11 && suffix.AsSpan(5, 4).SequenceEqual("&col") &&
                  char.IsAsciiHexDigit(suffix[9]) && char.IsAsciiHexDigit(suffix[10]) &&
                  r.Interfaces.Contains(suffix[..5]))) continue;
            if (r.Feature)
                return info.FeatureReportLength == r.Size && info.InputReportLength == 0 &&
                    info.OutputReportLength == 0 ? r : null;
            if (info.InputReportLength != r.Size || info.OutputReportLength != r.Size) continue;
            if (r.Passive || info.OutputReportId == r.Build()[0]) return r;
        }
        return null;
    }

    internal static string? SharedName(byte[]? frame)
    {
        var alias = Data.SharedIn9;
        if (frame == null || frame.Length != InphicIn9Codec.ReportLength ||
            !InphicIn9Codec.TryParse(frame, out _, out _) ||
            !alias.Prefixes.Any(p => frame.AsSpan().StartsWith(Convert.FromHexString(p))) ||
            !frame.AsSpan(alias.StatusOffset).StartsWith(Convert.FromHexString(alias.Status))) return null;
        var tag = frame.AsSpan(alias.TagOffset);
        if (tag.StartsWith(Convert.FromHexString(alias.Tag))) return alias.Name;
        return tag.StartsWith(Convert.FromHexString(alias.OriginalTag)) ? alias.OriginalName : null;
    }

    internal static (int? Percent, ChargingState Charging)? Decode(Route r, byte[] frame, byte sequence = 0)
    {
        if (frame.Length != r.Size || !frame.AsSpan().StartsWith(r.Prefix) ||
            (r.Sequence is int pos && (sequence == 0 || frame[pos] != sequence)) ||
            (r.Online is int online && frame[online] != 1) ||
            (r.Flag is int flag && frame[flag] > 1) ||
            (r.TagOffset is int tag && !r.ModelTags.Any(t => frame.AsSpan(tag).StartsWith(t)))) return null;
        if (r.ChecksumStart is int start)
        {
            int sum = 0;
            foreach (var value in frame.AsSpan(start, frame.Length - start - 1)) sum += value;
            if (unchecked((byte)sum) != frame[^1]) return null;
        }
        int percent = frame[r.Level];
        if (percent is < 1 or > 100) return null;
        if (r.Charge is not int charge) return (percent, ChargingState.Unknown);
        int state = frame[charge];
        if (state == r.Full) return percent == 100 ? (100, ChargingState.Full) : null;
        if (state > 1) return null;
        if (state == 1 && percent == 100 && r.SuppressCharging100) return (null, ChargingState.Charging);
        return (percent, state == 1 ? ChargingState.Charging : ChargingState.Discharging);
    }
}
