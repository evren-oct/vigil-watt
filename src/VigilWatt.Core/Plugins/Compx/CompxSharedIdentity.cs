using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using VigilWatt.Core.Hid;

namespace VigilWatt.Core.Plugins.Compx;

internal enum CompxSharedBrand
{
    Unknown,
    Aula,
    Lingbao,
    Mchose,
}

/// <summary>
/// 功 能： 记录 3554:FA09 共享指纹经受限会话 ACK 确认后的唯一归属。
/// 2026/12/21 21:20:00 20211
/// 未确认时不得据此授权任何品牌查询；规则见 docs/hardware/safety.md §3。
/// </summary>
internal static class CompxSharedIdentity
{
    private const string ResourceName =
        "VigilWatt.Core.Plugins.Compx.specs.compx-shared.identities.json";
    private static readonly (ushort Vid, ushort Pid, ushort Page, ushort Usage, int In, int Out) Fingerprint;
    private static readonly Dictionary<ushort, CompxSharedBrand> Models;
    public static ushort AulaF99ProModelCode { get; }
    public static ushort AulaF99ModelCode { get; }
    public static ushort LingbaoK98ModelCode { get; }

    private readonly record struct ConfirmedOwner(string Owner, long SessionId);

    private static readonly ConcurrentDictionary<string, ConfirmedOwner> Confirmed =
        new(StringComparer.OrdinalIgnoreCase);

    // 失败探测只交接下次握手的路由，不交接旧会话许可或电量。
    private static readonly ConcurrentDictionary<string, ConfirmedOwner> Handoffs =
        new(StringComparer.OrdinalIgnoreCase);

    static CompxSharedIdentity()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"嵌入资源缺失: {ResourceName}");
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        var fingerprint = root.GetProperty("fingerprint");
        Fingerprint = (
            ParseHex(fingerprint.GetProperty("vid").GetString()),
            ParseHex(fingerprint.GetProperty("pid").GetString()),
            ParseHex(fingerprint.GetProperty("usagePage").GetString()),
            ParseHex(fingerprint.GetProperty("usage").GetString()),
            fingerprint.GetProperty("inputLength").GetInt32(),
            fingerprint.GetProperty("outputLength").GetInt32());

        Models = [];
        foreach (var property in root.GetProperty("models").EnumerateObject())
        {
            var model = ParseHex(property.Name);
            Models[model] = Enum.Parse<CompxSharedBrand>(property.Value.GetString()!, ignoreCase: true);
        }
        AulaF99ProModelCode = ModelOf(CompxSharedBrand.Aula, first: false);
        AulaF99ModelCode = ModelOf(CompxSharedBrand.Aula, first: true);
        LingbaoK98ModelCode = ModelOf(CompxSharedBrand.Lingbao, first: true);
    }

    public static bool IsSharedFingerprint(HidDeviceInfo info)
        => info.VendorId == Fingerprint.Vid && info.ProductId == Fingerprint.Pid
           && info.UsagePage == Fingerprint.Page && info.Usage == Fingerprint.Usage
           && info.InputReportLength >= Fingerprint.In && info.OutputReportLength >= Fingerprint.Out;

    public static CompxSharedBrand Classify(ushort modelCode)
        => Models.TryGetValue(modelCode, out var brand) ? brand : CompxSharedBrand.Unknown;

    public static string PluginName(CompxSharedBrand brand) => brand switch
    {
        CompxSharedBrand.Aula => "Aula",
        CompxSharedBrand.Lingbao => "Lingbao",
        CompxSharedBrand.Mchose => "Mchose",
        _ => "",
    };

    public static void Record(HidDeviceHandle handle, CompxSharedBrand brand)
    {
        if (handle.IsDisposed || !handle.IsOperationAllowed(ActiveOperation.IdentityQuery)) return;
        var owner = PluginName(brand);
        if (owner.Length == 0 || !IsSharedFingerprint(handle.Info)) return;
        var next = new ConfirmedOwner(owner, handle.SessionId);
        Confirmed.AddOrUpdate(KeyOf(handle.Info), next,
            (_, prior) => prior.SessionId > next.SessionId ? prior : next);
    }

    public static IReadOnlyDictionary<string, string> Snapshot()
        => Confirmed.ToDictionary(
            pair => pair.Key, pair => pair.Value.Owner, StringComparer.OrdinalIgnoreCase);

    internal static void HandOffFailedProbe(HidDeviceHandle handle, string holder)
    {
        if (!IsSharedFingerprint(handle.Info)) return;
        var key = KeyOf(handle.Info);
        if (Confirmed.TryGetValue(key, out var current) && current.SessionId == handle.SessionId
            && !string.Equals(holder, current.Owner, StringComparison.OrdinalIgnoreCase)
            && Confirmed.TryRemove(new KeyValuePair<string, ConfirmedOwner>(key, current)))
            Handoffs.AddOrUpdate(key, current, (_, prior) =>
                prior.SessionId > current.SessionId ? prior : current);
    }

    internal static IReadOnlyDictionary<string, string> RoutingSnapshot()
    {
        var routes = Handoffs.ToDictionary(p => p.Key, p => p.Value.Owner, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in Confirmed) routes[key] = value.Owner;
        return routes;
    }

    internal static void BeginProbe(HidDeviceInfo info, string holder)
    {
        if (!IsSharedFingerprint(info)) return;
        var key = KeyOf(info);
        if (Handoffs.TryGetValue(key, out var route) && route.Owner == holder)
            Handoffs.TryRemove(new KeyValuePair<string, ConfirmedOwner>(key, route));
    }

    internal static void PruneHandoffs(IReadOnlyList<HidDeviceInfo> devices)
    {
        if (devices.Count == 0 || Handoffs.IsEmpty) return;
        var seen = devices.Where(IsSharedFingerprint).Select(KeyOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var route in Handoffs)
            if (!seen.Contains(route.Key)) Handoffs.TryRemove(route);
    }

    public static void Forget(HidDeviceHandle handle)
    {
        var key = KeyOf(handle.Info);
        if (Confirmed.TryGetValue(key, out var current) && current.SessionId == handle.SessionId)
            Confirmed.TryRemove(new KeyValuePair<string, ConfirmedOwner>(key, current));
    }

    internal static void RecordForTests(HidDeviceInfo info, CompxSharedBrand brand)
    {
        var owner = PluginName(brand);
        if (owner.Length > 0) Confirmed[KeyOf(info)] = new(owner, 0);
    }

    public static void ResetForTests()
    {
        Confirmed.Clear();
        Handoffs.Clear();
    }

    public static string KeyOf(HidDeviceInfo info)
        => $"{info.DevicePath}\0{info.Product}\0{info.SerialNumber}\0{info.VendorId:X4}:{info.ProductId:X4}";

    private static ushort ParseHex(string? text)
        => Convert.ToUInt16(text?.StartsWith("0x", StringComparison.OrdinalIgnoreCase) == true
            ? text[2..]
            : text, 16);

    private static ushort ModelOf(CompxSharedBrand brand, bool first)
        => Models.Where(pair => pair.Value == brand).Select(pair => pair.Key).Order().ElementAt(first ? 0 : 1);
}
