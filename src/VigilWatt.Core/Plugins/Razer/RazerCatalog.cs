using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Plugins.Protocol;

namespace VigilWatt.Core.Plugins.Razer;

/// <summary>
/// 功 能： 解析雷蛇运行目录及协议族规格，候选账本不进入认领。
/// 2026/12/23 15:31:38 agent
/// </summary>
internal sealed class RazerCatalog
{
    private const string ProtocolResource = "VigilWatt.Core.Plugins.Razer.specs.razer.protocols.json";
    private const string CatalogResource = "VigilWatt.Core.Plugins.Razer.razer-catalog.json";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    public static RazerCatalog Instance { get; } = Load(Read(ProtocolResource), Read(CatalogResource));

    private readonly SpecBundle _bundle;
    private readonly IReadOnlyDictionary<string, RazerWireProfile> _profiles;

    private RazerCatalog(SpecBundle bundle, IReadOnlyDictionary<string, RazerWireProfile> profiles)
    {
        _bundle = bundle;
        _profiles = profiles;
    }

    internal static RazerCatalog Load(string protocols, string catalog)
    {
        using var catalogDocument = JsonDocument.Parse(catalog);
        var identities = new HashSet<(ushort, ushort)>();
        foreach (var row in catalogDocument.RootElement.GetProperty("devices").EnumerateArray())
        {
            if (!ProtocolSpecLoader.TryParseHex(row.GetProperty("vid").GetString(), out var vid)
                || !ProtocolSpecLoader.TryParseHex(row.GetProperty("pid").GetString(), out var pid)
                || !identities.Add((vid, pid)))
                throw new InvalidOperationException("Razer 运行身份非法或重复");
        }

        // 支持列表独立于真机状态；账本的已适配标记必须与真实运行入口一致。
        if (catalogDocument.RootElement.TryGetProperty("identityLedger", out var ledger))
        {
            var ledgerIdentities = new HashSet<(ushort, ushort)>();
            var ledgerSupported = new HashSet<(ushort, ushort)>();
            foreach (var row in ledger.EnumerateArray())
            {
                if (!ProtocolSpecLoader.TryParseHex(row.GetProperty("vid").GetString(), out var vid)
                    || !ProtocolSpecLoader.TryParseHex(row.GetProperty("pid").GetString(), out var pid)
                    || !ledgerIdentities.Add((vid, pid))
                    || row.GetProperty("activeOperations").GetArrayLength() != 0)
                    throw new InvalidOperationException("Razer 证据账本身份重复或混入主动许可");
                var status = row.GetProperty("adaptationStatus").GetString();
                if (status == "supported") ledgerSupported.Add((vid, pid));
                else if (status is not ("pending" or "not-applicable"))
                    throw new InvalidOperationException("Razer 账本适配状态非法");
            }
            if (!ledgerSupported.SetEquals(identities))
                throw new InvalidOperationException("Razer 已适配账本与运行目录不一致");
        }

        var bundle = ProtocolSpecLoader.LoadFromJson(protocols, catalog);
        using var document = JsonDocument.Parse(protocols);
        var profiles = document.RootElement.GetProperty("wireProfiles")
            .Deserialize<Dictionary<string, RazerWireProfile>>(JsonOptions)
            ?? throw new InvalidOperationException("Razer wireProfiles 缺失");

        if (document.RootElement.TryGetProperty("featureVariants", out var rawVariants))
        {
            var variants = rawVariants.Deserialize<Dictionary<string, RazerFeatureVariant>>(JsonOptions)
                ?? throw new InvalidOperationException("Razer featureVariants 缺失");
            // 所有变体只读模板，不允许互相继承或修改原始帧定义。
            var templates = new Dictionary<string, RazerWireProfile>(profiles);
            foreach (var (name, variant) in variants)
            {
                if (!templates.TryGetValue(variant.Template, out var template)
                    || !profiles.TryAdd(name, template.WithFeatureTransaction(variant.TransactionId, variant.WaitMs)))
                    throw new InvalidOperationException($"Razer Feature 变体非法: {name}");
            }
        }

        foreach (var (name, profile) in profiles)
        {
            if (!bundle.Protocols.TryGetValue(name, out var spec)
                || spec.Implementation != SpecImplementation.Code
                || spec.CodeFamily != nameof(RazerSession))
                throw new InvalidOperationException($"Razer 协议族未登记: {name}");
            profile.Validate();
        }
        foreach (var (key, device) in bundle.Devices)
        {
            if (!profiles.TryGetValue(device.Protocol, out var profile)
                || !bundle.Vendors.Contains(key.Item1)
                || !device.ActiveOperations.Contains(ActiveOperation.BatteryRead)
                || ((profile.Advanced is RazerAdvancedKind.RaceMac or RazerAdvancedKind.RaceYs)
                    && device.ActiveOperations.Contains(ActiveOperation.ChargingRead))
                || device.ActiveOperations.Any(operation => operation is not
                    (ActiveOperation.BatteryRead or ActiveOperation.ChargingRead)))
                throw new InvalidOperationException($"Razer 运行目录许可或协议非法: {key}");
        }
        return new RazerCatalog(bundle, profiles);
    }

    internal bool HasModel(string model) => _bundle.Devices.Values.Any(d => d.Model == model);

    public RazerBinding? Resolve(HidDeviceInfo info)
    {
        var key = (info.VendorId, info.ProductId);
        if (!_bundle.Devices.TryGetValue(key, out var entry)
            || !_bundle.DeviceSpecs.TryGetValue(key, out var spec)
            || !spec.Interface.Matches(info)
            || !_profiles.TryGetValue(entry.Protocol, out var profile)
            || !MatchesLengths(info, profile))
            return null;
        return new RazerBinding(entry, spec, profile);
    }

    private static bool MatchesLengths(HidDeviceInfo info, RazerWireProfile wire)
        => wire.Transport == RazerTransportKind.Feature
            ? info.FeatureReportLength == wire.Response.Length
            : info.InputReportLength == wire.Response.Length
              && info.OutputReportLength == wire.Request.Length
              && wire.Request.FixedBytes.TryGetValue(0, out var reportId)
              && info.OutputReportId == reportId;

    public ProtocolSpec? Protocol(string name) => _bundle.Protocols.GetValueOrDefault(name);

    internal RazerWireProfile WireProfileForTest(string name) => _profiles[name];

    private static string Read(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Razer 嵌入资源缺失: {name}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

internal sealed record RazerBinding(DeviceEntry Device, ProtocolSpec Protocol, RazerWireProfile Wire)
{
    public bool Allows(ActiveOperation operation) => Device.ActiveOperations.Contains(operation);
}

internal sealed record RazerFeatureVariant(string Template, byte TransactionId, int WaitMs);
