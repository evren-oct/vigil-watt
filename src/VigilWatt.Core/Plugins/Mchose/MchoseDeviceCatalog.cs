using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Mchose;

/// <summary>
/// 功 能： 迈从运行目录的兼容门面——型号/传输/能力委托 identities 账本，回报率表仍读 catalog。
/// 2026/12/13 12:00:00 20211
/// candidate 条目不进入 TryGet/Entries；见 docs/architecture/mchose-vendor-identity-plan.md §4.5。
/// </summary>
internal static class MchoseDeviceCatalog
{
    public readonly record struct Entry(
        string Id, string Model, string Protocol, CapabilitySet Capabilities, string Status)
    {
        public MchoseProtocolFamily Family => MchoseInterfaceClassifier.FamilyOf(Protocol);
        public bool IsActive => string.Equals(Status, "active", StringComparison.Ordinal);
    }

    public readonly record struct TransportEntry(
        string Id, string Role, string Protocol, string Note, CapabilitySet Capabilities,
        string DisplayName, string Status)
    {
        public MchoseProtocolFamily Family => MchoseInterfaceClassifier.FamilyOf(Protocol);
        public bool IsActive => string.Equals(Status, "active", StringComparison.Ordinal);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly Lazy<RateData> Rates = new(LoadRates);

    /// <summary>按本体 VID/PID 查 active 型号；candidate 不返回。</summary>
    public static bool TryGet(ushort vendorId, ushort productId, out Entry entry)
    {
        entry = default;
        if (!MchoseIdentityLedger.TryGetModelByDevicePid(vendorId, productId, out var model)
            || !model.IsActive) return false;
        entry = new Entry(model.Id, model.Model, model.Protocol, model.Capabilities, model.Status);
        return true;
    }

    /// <summary>按 VID/PID 查 active 传输通道；candidate（如 0x1017）不返回。</summary>
    public static bool TryGetTransport(ushort vendorId, ushort productId, out TransportEntry entry)
    {
        entry = default;
        if (!MchoseIdentityLedger.TryGetTransportByPid(vendorId, productId, out var transport)
            || !transport.IsActive) return false;
        entry = new TransportEntry(transport.Id, transport.Role,
            transport.Protocols.FirstOrDefault() ?? "", transport.Note,
            transport.Capabilities, transport.DisplayName, transport.Status);
        return true;
    }

    public static IReadOnlyCollection<Entry> Entries
        => MchoseIdentityLedger.Models
            .Where(model => model.IsActive
                            && MchoseIdentityLedger.Identities.Any(identity =>
                                identity.Kind == "device" && identity.ModelId == model.Id))
            .Select(model => new Entry(model.Id, model.Model, model.Protocol, model.Capabilities, model.Status))
            .ToList();

    public static IReadOnlyCollection<TransportEntry> TransportEntries
        => MchoseIdentityLedger.Transports
            .Where(transport => transport.IsActive)
            .Select(transport => new TransportEntry(transport.Id, transport.Role,
                transport.Protocols.FirstOrDefault() ?? "", transport.Note,
                transport.Capabilities, transport.DisplayName, transport.Status))
            .ToList();

    /// <summary>本体目录能力：只有 kind=device 且型号 active 才给。</summary>
    public static CapabilitySet CapabilitiesOfDevice(HidDeviceInfo info)
    {
        foreach (var identity in MchoseIdentityLedger.Match(info))
        {
            if (identity.Kind != "device") continue;
            var model = MchoseIdentityLedger.Model(identity.ModelId);
            if (model is { IsActive: true }) return model.Capabilities;
        }
        return CapabilitySet.Empty;
    }

    /// <summary>传输通道能力：只认 kind=transport 且通道 active，不跨接口借用。</summary>
    public static CapabilitySet CapabilitiesOf(HidDeviceInfo info)
    {
        foreach (var identity in MchoseIdentityLedger.Match(info))
        {
            if (identity.Kind != "transport") continue;
            var transport = MchoseIdentityLedger.Transport(identity.TransportId);
            if (transport is { IsActive: true }) return transport.Capabilities;
        }
        return CapabilitySet.Empty;
    }

    /// <summary>
    /// 回报率表：先按**本体型号 PID** 找槽位表，再用**USB 枚举 PID** 选槽，最后按表名取 Hz。
    /// 两个 PID 不能混——dongle 的 PID 反推不出型号（官方也是先认型号、再按 PID 选槽）。
    /// </summary>
    public static bool TryGetRateTable(ushort modelPid, ushort usbPid, out IReadOnlyList<int> hz)
        => TryGetRateTable(modelPid, usbPid, out _, out hz);

    public static bool TryGetRateTable(ushort modelPid, ushort usbPid,
        out string tableName, out IReadOnlyList<int> hz)
    {
        tableName = "";
        hz = [];
        if (!Rates.Value.Profiles.TryGetValue(modelPid, out var slots)) return false;
        if (!slots.TryGetValue(usbPid, out var name)) return false;
        if (!Rates.Value.Tables.TryGetValue(name, out var table)) return false;

        tableName = name;
        hz = table;
        return true;
    }

    public static bool TryGetSettingHz(ushort modelPid, ushort usbPid, int index, out int hz)
    {
        hz = 0;
        if (!TryGetRateTable(modelPid, usbPid, out var table)) return false;
        if (index < 0 || index >= table.Count) return false;
        hz = table[index];
        return true;
    }

    private static RateData LoadRates()
    {
        var asm = Assembly.GetExecutingAssembly();
        const string name = "VigilWatt.Core.Plugins.Mchose.mchose-catalog.json";
        using var stream = asm.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"嵌入资源缺失: {name}");
        var dto = JsonSerializer.Deserialize<CatalogDto>(stream, JsonOptions)
            ?? throw new InvalidOperationException("mchose-catalog.json 解析失败");

        var tables = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var (tableName, values) in dto.RateTables ?? [])
            if (values is { Length: > 0 }) tables[tableName.Trim()] = values;

        var profiles = new Dictionary<ushort, Dictionary<ushort, string>>();
        foreach (var (modelText, slots) in dto.RateProfiles ?? [])
        {
            if (!TryParseHex(modelText, out var model) || slots is null) continue;
            var byPid = new Dictionary<ushort, string>();
            foreach (var (pidText, table) in slots)
                if (TryParseHex(pidText, out var pid) && !string.IsNullOrWhiteSpace(table))
                    byPid[pid] = table.Trim();
            if (byPid.Count > 0) profiles[model] = byPid;
        }
        return new RateData(tables, profiles);
    }

    private static bool TryParseHex(string? text, out ushort value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
        return ushort.TryParse(s, System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture, out value);
    }

    private sealed record RateData(
        Dictionary<string, int[]> Tables,
        Dictionary<ushort, Dictionary<ushort, string>> Profiles);

    private sealed class CatalogDto
    {
        [JsonPropertyName("rateTables")] public Dictionary<string, int[]>? RateTables { get; set; }
        [JsonPropertyName("rateProfiles")] public Dictionary<string, Dictionary<string, string>>? RateProfiles { get; set; }
    }
}
