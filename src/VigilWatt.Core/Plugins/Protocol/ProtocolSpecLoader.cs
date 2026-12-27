using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Protocol;

/// <summary>
/// 功 能： 从内嵌 JSON 加载协议规格与设备目录，做深度合并（extends / override）与加载期校验。
/// 2026/11/01 23:20:00 xliu
/// 校验失败直接抛异常并指明文件+条目+字段：宁可启动失败，不要静默不认领。写法见 docs/dev/protocol-json.md。
/// </summary>
internal static class ProtocolSpecLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>注释与尾随逗号是两份规格 JSON 的既有写法，资源入口与字符串入口必须共用同一份选项。</summary>
    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>加载一套规格；两个参数都是完整的内嵌资源名（命名空间 + 目录 + 文件名）。</summary>
    public static SpecBundle Load(string protocolsResource, string devicesResource)
        => LoadFromJsonCore(ReadObject(protocolsResource), ReadObject(devicesResource), protocolsResource);

    /// <summary>测试接缝：直接喂两份 JSON 文本，走与资源入口完全相同的加载核心（PR-0）。</summary>
    internal static SpecBundle LoadFromJson(string protocolsJson, string devicesJson)
        => LoadFromJsonCore(
            ParseObject(protocolsJson, "<inline>/protocols.json"),
            ParseObject(devicesJson, "<inline>/devices.json"),
            "<inline>");

    /// <summary>加载后处理：继承展开、override 合并、目录装配。两个入口共用，不另写第二份。</summary>
    private static SpecBundle LoadFromJsonCore(
        JsonObject protocolsRoot, JsonObject devicesRoot, string prefix)
    {
        var rawProtocols = ReadProtocols(protocolsRoot, prefix);
        var effective = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        var resolved = ResolveAll(rawProtocols, effective, prefix);
        // 注册顺序即"未收录设备"的探测优先级，必须按 JSON 里的书写顺序保留
        var order = (protocolsRoot["protocols"] as JsonObject)?.Select(kv => kv.Key).ToList() ?? [];

        var vendors = ReadVendors(protocolsRoot);
        var brand = devicesRoot["brand"]?.GetValue<string>() ?? "";
        var devices = new Dictionary<(ushort, ushort), DeviceEntry>();
        var deviceSpecs = new Dictionary<(ushort, ushort), ProtocolSpec>();
        foreach (var (entry, patch) in ReadDevices(devicesRoot, prefix))
        {
            var key = (entry.VendorId, entry.ProductId);
            if (!resolved.TryGetValue(entry.Protocol, out var baseSpec))
                throw new InvalidOperationException(
                    $"{prefix}: {entry.VendorId:X4}:{entry.ProductId:X4} 引用了不存在的协议 \"{entry.Protocol}\"");
            devices[key] = entry;
            // 设备级 override 叠在"已展开 extends"的协议对象上，否则会丢掉继承来的字段
            deviceSpecs[key] = patch is { } p
                ? BuildSpec(entry.Protocol, MergeObject(effective[entry.Protocol], p), prefix)
                : baseSpec;
        }

        ValidatePairs(devices, prefix);

        return new SpecBundle(resolved, devices, deviceSpecs, vendors,
            order.Where(resolved.ContainsKey).Select(k => resolved[k]).ToList(), brand);
    }

    /// <summary>配对组必须双向登记且恰有一条 <c>wired:true</c>；V700diy-75 LRV 的有线 PID 反而更大，不能按大小猜。</summary>
    private static void ValidatePairs(Dictionary<(ushort, ushort), DeviceEntry> devices, string prefix)
    {
        foreach (var (key, entry) in devices)
        {
            if (entry.PairedPid == 0) continue;

            var pairedKey = (entry.VendorId, entry.PairedPid);
            if (!devices.TryGetValue(pairedKey, out var paired))
                throw new InvalidOperationException(
                    $"{prefix}/devices.json: {key.Item1:X4}:{key.Item2:X4} 的 pairedPid " +
                    $"{entry.PairedPid:X4} 未登记");
            if (paired.PairedPid != entry.ProductId)
                throw new InvalidOperationException(
                    $"{prefix}/devices.json: {key.Item1:X4}:{key.Item2:X4} 与 " +
                    $"{pairedKey.Item1:X4}:{pairedKey.Item2:X4} 的 pairedPid 不互指");

            // 每组只查一次：按较小 PID 作为代表，避免同一组报两次
            if (entry.ProductId > paired.ProductId) continue;
            var wiredCount = (entry.Wired ? 1 : 0) + (paired.Wired ? 1 : 0);
            if (wiredCount != 1)
                throw new InvalidOperationException(
                    $"{prefix}/devices.json: 配对组 {key.Item1:X4}:" +
                    $"{Math.Min(entry.ProductId, paired.ProductId):X4} 必须恰有一条 wired:true，当前 {wiredCount} 条");
        }
    }

    private static JsonObject ReadObject(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"嵌入资源缺失: {name}");
        return JsonNode.Parse(stream, nodeOptions: null, DocumentOptions) as JsonObject
            ?? throw new InvalidOperationException($"{name} 根节点不是对象");
    }

    /// <summary>字符串入口的解析：选项与资源入口一致，异常带来源标识以便定位是哪一份 JSON。</summary>
    private static JsonObject ParseObject(string json, string source)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json, nodeOptions: null, DocumentOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"{source} 不是合法 JSON: {ex.Message}", ex);
        }

        return node as JsonObject
            ?? throw new InvalidOperationException($"{source} 根节点不是对象");
    }

    private static Dictionary<string, JsonObject> ReadProtocols(JsonObject root, string prefix)
    {
        if (root["protocols"] is not JsonObject map || map.Count == 0)
            throw new InvalidOperationException($"{prefix}/protocols.json: 缺少非空的 protocols 对象");
        var result = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var (key, value) in map)
        {
            if (value is not JsonObject protocol)
                throw new InvalidOperationException($"{prefix}/protocols.json: 协议 \"{key}\" 不是对象");
            // ProtocolDto 没有 Capabilities，写在这里会被默认的"忽略未知字段"静默吞掉，等于声明不存在
            if (FindCapabilitiesPath(protocol, "") is { } misplaced)
                throw new InvalidOperationException(
                    $"{prefix}/protocols.json: 协议 \"{key}\" 的 {misplaced} 不能声明在协议对象中" +
                    "（同协议多型号共用，会互相串用），必须声明在设备条目上（devices[].capabilities）");
            result[key] = protocol;
        }
        return result;
    }

    private static HashSet<ushort> ReadVendors(JsonObject root)
    {
        var set = new HashSet<ushort>();
        if (root["vendors"] is not JsonArray list) return set;
        foreach (var item in list)
        {
            var text = item?.GetValue<string>();
            if (TryParseHex(text, out var vid)) set.Add(vid);
        }
        return set;
    }

    /// <summary>解析 <c>extends</c> 链：先展开父协议，再把子协议的 override 叠上去。</summary>
    private static Dictionary<string, ProtocolSpec> ResolveAll(
        Dictionary<string, JsonObject> raw, Dictionary<string, JsonObject> effective, string prefix)
    {
        var result = new Dictionary<string, ProtocolSpec>(StringComparer.Ordinal);
        foreach (var name in raw.Keys) ResolveOne(name, raw, effective, result, prefix, []);
        return result;
    }

    private static JsonObject ResolveOne(string name, Dictionary<string, JsonObject> raw,
        Dictionary<string, JsonObject> effective, Dictionary<string, ProtocolSpec> done,
        string prefix, HashSet<string> visiting)
    {
        if (raw[name] is not { } self) throw new InvalidOperationException($"{prefix}: 协议 \"{name}\" 不存在");
        if (!visiting.Add(name)) throw new InvalidOperationException($"{prefix}: 协议 \"{name}\" 的 extends 成环");
        // 已解析的父协议要返回展开后的对象；raw self 可能还带 extends，严格模式下会被当成未知字段
        if (done.ContainsKey(name)) return effective[name];

        var merged = self;
        if (self["extends"]?.GetValue<string>() is { Length: > 0 } parentName)
        {
            if (!raw.ContainsKey(parentName))
                throw new InvalidOperationException($"{prefix}: 协议 \"{name}\" 的 extends 指向不存在的 \"{parentName}\"");
            var parent = ResolveOne(parentName, raw, effective, done, prefix, visiting);
            merged = MergeObject(parent, self);
        }

        effective[name] = merged;
        done[name] = BuildSpec(name, merged, prefix);
        visiting.Remove(name);
        return merged;
    }

    private static ProtocolSpec BuildSpec(string name, JsonObject node, string prefix)
    {
        ProtocolDto dto;
        try
        {
            dto = node.Deserialize<ProtocolDto>(JsonOptions)
                ?? throw new InvalidOperationException("反序列化得到 null");
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"{prefix}: 协议 \"{name}\" JSON 不合法: {ex.Message}", ex);
        }

        var kind = ParseKind(dto.Kind, name, prefix);
        var impl = (dto.Implementation ?? "data").ToLowerInvariant() switch
        {
            "data" => SpecImplementation.Data,
            "code" => SpecImplementation.Code,
            "none" => SpecImplementation.None,
            var other => throw new InvalidOperationException($"{prefix}: 协议 \"{name}\" 的 implementation \"{other}\" 非法"),
        };
        if (impl == SpecImplementation.Code && string.IsNullOrWhiteSpace(dto.CodeFamily))
            throw new InvalidOperationException($"{prefix}: 协议 \"{name}\" 声明 implementation=code 但没给 codeFamily");

        var spec = new ProtocolSpec
        {
            Name = name,
            Kind = kind,
            Implementation = impl,
            CodeFamily = dto.CodeFamily,
            Pollable = dto.Pollable,
            ChargeDebounce = dto.ChargeDebounce,
            Interface = BuildInterface(dto.Interface, name, prefix),
            Passive = dto.Passive is null ? null : BuildFrame(dto.Passive, name, prefix, "passive"),
            Active = dto.Active is null ? null : BuildActive(dto.Active, name, prefix),
            ProbeWindowMs = dto.ProbeWindowMs ?? 5000,
        };

        if (impl == SpecImplementation.Data && spec.Passive is null && spec.Active is null)
            throw new InvalidOperationException($"{prefix}: 协议 \"{name}\" 是 data 实现但既没有 passive 也没有 active");
        ValidateOffsets(spec, name, prefix);
        return spec;
    }

    private static DeviceKind ParseKind(string? text, string name, string prefix)
        => (text ?? "unknown").Trim().ToLowerInvariant() switch
        {
            "mouse" => DeviceKind.Mouse,
            "keyboard" => DeviceKind.Keyboard,
            "headset" => DeviceKind.Headset,
            "speaker" => DeviceKind.Speaker,
            "gamepad" => DeviceKind.Gamepad,
            "unknown" or "base" => DeviceKind.Unknown,
            var other => throw new InvalidOperationException($"{prefix}: 协议 \"{name}\" 的 kind \"{other}\" 非法"),
        };

    private static InterfaceSpec BuildInterface(InterfaceDto? dto, string name, string prefix)
    {
        if (dto is null) throw new InvalidOperationException($"{prefix}: 协议 \"{name}\" 缺少 interface");
        var groups = (dto.AnyOf ?? [])
            .Select(g => BuildInterface(g, name, prefix) with { AnyOf = [] })
            .ToArray();
        return new InterfaceSpec
        {
            UsagePage = ToMatch(dto.UsagePage, name, prefix, "interface.usagePage"),
            Usage = ToMatch(dto.Usage, name, prefix, "interface.usage"),
            InputLength = ToMatch(dto.InputLength, name, prefix, "interface.inputLength"),
            OutputLength = ToMatch(dto.OutputLength, name, prefix, "interface.outputLength"),
            FeatureLength = ToMatch(dto.FeatureLength, name, prefix, "interface.featureLength"),
            ReportId = ToMatch(dto.ReportId, name, prefix, "interface.reportId"),
            PathContains = dto.PathContains,
            AnyOf = groups,
        };
    }

    private static FrameSpec BuildFrame(FrameDto dto, string name, string prefix, string where)
    {
        var prefixBytes = (dto.Prefix ?? []).Select(p => (p.Offset, p.Value)).ToArray();
        // 缺省和 [] 都用 [0, 1]。空数组原样留下时，读取循环一条分支都不会进。
        int[] tryOffsets;
        if (dto.TryOffsets is null || dto.TryOffsets.Length == 0)
            tryOffsets = [0, 1];
        else
            tryOffsets = dto.TryOffsets;
        return new FrameSpec
        {
            TryOffsets = tryOffsets,
            ReportId = dto.ReportId,
            Xor = dto.Xor,
            Prefix = prefixBytes,
            Length = ToMatch(dto.Length, name, prefix, $"{where}.length"),
            Percent = dto.Fields?.Percent is { } p
                ? new PercentSpec
                {
                    Offset = p.Offset,
                    Type = ParseFieldType(p.Type, name, prefix),
                    Mask = BuildMask(p.Mask, name, prefix, $"{where}.percent"),
                    Map = ParsePercentMap(p.Map, name, prefix, $"{where}.percent.map"),
                }
                : null,
            Charge = dto.Fields?.Charge is { } c
                ? BuildCharge(c, name, prefix, where)
                : null,
            Link = dto.Fields?.Link is { } l
                ? new LinkSpec
                {
                    Offset = l.Offset,
                    Bit = l.Bit ?? 7,
                    ConnectedWhenSet = l.ConnectedWhen != 0,
                    Mask = BuildMask(l.Mask, name, prefix, $"{where}.link"),
                    Table = l.Table is null ? null : l.Table.ToDictionary(
                        kv => ParseLinkKey(kv.Key, name, prefix, $"{where}.link.table"),
                        kv => ParseLinkState(kv.Value, name, prefix, $"{where}.link.table")),
                    OnMiss = (l.OnMiss ?? "unknown").Trim().ToLowerInvariant() switch
                    {
                        "up" => LinkState.Up,
                        "down" => LinkState.Down,
                        _ => LinkState.Unknown,
                    },
                    OnlyWhenMode = (l.OnlyWhenMode ?? "").Trim().ToLowerInvariant() switch
                    {
                        "" => null,
                        "wireless2g" => LinkMode.Wireless2G,
                        "wired" => LinkMode.Wired,
                        var other => throw new InvalidOperationException(
                            $"{prefix}: 协议 \"{name}\" link.onlyWhenMode \"{other}\" 非法"),
                    },
                }
                : null,
            Mode = dto.Fields?.LinkMode is { } m
                ? new ModeSpec
                {
                    Offset = m.Offset,
                    Mask = m.Mask ?? 0x0F,
                    Table = m.Map is null ? null : m.Map.ToDictionary(
                        kv => ParseKey(kv.Key, name, prefix),
                        kv => kv.Value.Trim().ToLowerInvariant() switch
                        {
                            "wireless2g" => LinkMode.Wireless2G,
                            "wired" => LinkMode.Wired,
                            var other => throw new InvalidOperationException(
                                $"{prefix}: 协议 \"{name}\" linkMode 映射值 \"{other}\" 非法"),
                        }),
                }
                : null,
            MinPercent = dto.ValidPercent?.Min ?? 1,
            MaxPercent = dto.ValidPercent?.Max ?? 100,
            RequirePercent = dto.RequirePercent,
            ChargeWhenMissing = ParseChargeWhenMissing(dto.ChargeWhenMissing, name, prefix, $"{where}.chargeWhenMissing"),
            FullAt = dto.FullAt,
            Pointer = BuildPointer(dto.Fields, name, prefix),
        };
    }

    /// <summary>五个指针字段全缺就返回 null（绝大多数协议如此），免得每个帧都白读一遍。</summary>
    private static PointerSpec? BuildPointer(FieldsDto? fields, string name, string prefix)
    {
        if (fields is null) return null;
        var spec = new PointerSpec
        {
            DpiX = BuildFieldSpec(fields.DpiX, name, prefix),
            DpiY = BuildFieldSpec(fields.DpiY, name, prefix),
            DpiLevel = BuildFieldSpec(fields.DpiLevel, name, prefix),
            DpiLevelCount = BuildFieldSpec(fields.DpiLevelCount, name, prefix),
            ReportRateSettingHz = BuildFieldSpec(fields.RateHz, name, prefix),
        };
        return spec.DpiX is null && spec.DpiY is null && spec.DpiLevel is null
               && spec.DpiLevelCount is null && spec.ReportRateSettingHz is null
            ? null
            : spec;
    }

    /// <summary>数组 = 下标 → 百分比；对象 = 原始码 → 百分比。未命中由 FrameReader 给 null。</summary>
    private static Dictionary<int, int>? ParsePercentMap(JsonNode? node, string name, string prefix, string where)
    {
        if (node is null) return null;
        var map = new Dictionary<int, int>();

        void Add(int key, JsonNode? valueNode, string keyText)
        {
            if (valueNode is not JsonValue v || !v.TryGetValue<int>(out var value))
                throw new InvalidOperationException(
                    $"{prefix}: 协议 \"{name}\" 的 {where}[{keyText}] 不是整数");
            if (value is < 0 or > 100)
                throw new InvalidOperationException(
                    $"{prefix}: 协议 \"{name}\" 的 {where}[{keyText}]={value} 超出 0..100");
            map[key] = value;
        }

        if (node is JsonArray array)
        {
            if (array.Count > 256)
                throw new InvalidOperationException(
                    $"{prefix}: 协议 \"{name}\" 的 {where} 数组超过 256 项（原始值只有 1 字节）");
            for (int i = 0; i < array.Count; i++) Add(i, array[i], i.ToString());
            return map;
        }

        if (node is JsonObject obj)
        {
            foreach (var (key, value) in obj)
            {
                int raw = ParseKey(key, name, prefix);
                if (raw is < 0 or > 255)
                    throw new InvalidOperationException(
                        $"{prefix}: 协议 \"{name}\" 的 {where} 键 {key} 超出 0..255");
                Add(raw, value, key);
            }
            return map;
        }

        throw new InvalidOperationException(
            $"{prefix}: 协议 \"{name}\" 的 {where} 既不是数组也不是对象");
    }

    private static LinkState ParseLinkState(string text, string name, string prefix, string where)
        => text.Trim().ToLowerInvariant() switch
        {
            "up" => LinkState.Up,
            "down" => LinkState.Down,
            "unknown" => LinkState.Unknown,
            var other => throw new InvalidOperationException(
                $"{prefix}: 协议 \"{name}\" 的 {where} 值 \"{other}\" 非法（up / down / unknown）"),
        };

    private static int ParseLinkKey(string text, string name, string prefix, string where)
    {
        int key = ParseKey(text, name, prefix);
        if (key is < 0 or > 255)
            throw new InvalidOperationException(
                $"{prefix}: 协议 \"{name}\" 的 {where} 键 {text} 超出 0..255");
        return key;
    }

    private static ChargingState ParseChargeWhenMissing(string? text, string name, string prefix, string where)
        => (text ?? "unknown").Trim().ToLowerInvariant() switch
        {
            "unknown" => ChargingState.Unknown,
            "discharging" => ChargingState.Discharging,
            "charging" => ChargingState.Charging,
            "full" => ChargingState.Full,
            var other => throw new InvalidOperationException(
                $"{prefix}: 协议 \"{name}\" 的 {where} 值 \"{other}\" 非法" +
                "（unknown / discharging / charging / full）"),
        };

    private static FieldSpec? BuildFieldSpec(FieldDto? dto, string name, string prefix)
    {
        if (dto is null) return null;
        return new FieldSpec
        {
            Offset = dto.Offset,
            Type = ParseFieldType(dto.Type, name, prefix),
            ValueMap = dto.MapValue?.ToDictionary(
                kv => ParseKey(kv.Key, name, prefix),
                kv => kv.Value),
            Min = dto.Min,
            Max = dto.Max,
        };
    }

    private static ChargeSpec BuildCharge(FieldDto c, string name, string prefix, string where) => new()
    {
        Offset = c.Offset,
        Type = ParseFieldType(c.Type, name, prefix),
        Mask = BuildMask(c.Mask, name, prefix, $"{where}.charge"),
        NonZero = c.NonZero == true || string.Equals(c.On, "nonzero", StringComparison.OrdinalIgnoreCase),
        Zero = c.Zero == true || string.Equals(c.On, "zero", StringComparison.OrdinalIgnoreCase),
        Table = c.Map?.ToDictionary(
            kv => ParseKey(kv.Key, name, prefix),
            kv => kv.Value.Trim().ToLowerInvariant() switch
            {
                "charging" => ChargingState.Charging,
                "discharging" => ChargingState.Discharging,
                "full" => ChargingState.Full,
                "unknown" => ChargingState.Unknown,
                var other => throw new InvalidOperationException(
                    $"{prefix}: 协议 \"{name}\" 充电映射值 \"{other}\" 非法"),
            }),
        OnMiss = (c.OnMiss ?? "unknown").Trim().ToLowerInvariant() switch
        {
            "charging" => ChargingState.Charging,
            "discharging" => ChargingState.Discharging,
            "full" => ChargingState.Full,
            _ => ChargingState.Unknown,
        },
    };

    private static ActiveSpec BuildActive(ActiveDto dto, string name, string prefix)
    {
        if (dto.Query is not { } q)
            throw new InvalidOperationException($"{prefix}: 协议 \"{name}\" 的 active 缺少 query");
        if (dto.Response is null)
            throw new InvalidOperationException($"{prefix}: 协议 \"{name}\" 的 active 缺少 response");
        return new ActiveSpec
        {
            Query = BuildQuerySpec(q, name, prefix),
            WindowMs = dto.WindowMs ?? 1000,
            Attempts = dto.Attempts is > 0 ? dto.Attempts.Value : 1,
            Response = BuildFrame(dto.Response, name, prefix, "active.response"),
            RejectQueryEcho = dto.RejectQueryEcho,
        };
    }

    /// <summary>固定字节（旧写法）与动态模板（header + caps 派生 report ID / 长度）二选一。</summary>
    private static QuerySpec BuildQuerySpec(QueryDto q, string name, string prefix)
    {
        bool dynamicForm = q.Header is not null || q.ReportIdFromCaps || q.PadToInterfaceOutputLength
                           || q.FallbackLength is not null;
        bool fixedForm = q.Hex is not null || q.Length is not null || q.Pad is not null;
        if (dynamicForm && fixedForm)
            throw new InvalidOperationException(
                $"{prefix}: 协议 \"{name}\" 的 active.query 不能同时写固定写法与动态模板");

        if (dynamicForm)
        {
            if (string.IsNullOrWhiteSpace(q.Header))
                throw new InvalidOperationException(
                    $"{prefix}: 协议 \"{name}\" 的动态 query 缺少 header");
            if (!q.ReportIdFromCaps)
                throw new InvalidOperationException(
                    $"{prefix}: 协议 \"{name}\" 的动态 query 必须声明 reportIdFromCaps: true");
            if (!TryParseByteHex(q.Header, out var header))
                throw new InvalidOperationException(
                    $"{prefix}: 协议 \"{name}\" 的 query.header \"{q.Header}\" 不是 1 字节十六进制");
            int fallback = q.FallbackLength ?? 64;
            if (fallback < 1)
                throw new InvalidOperationException(
                    $"{prefix}: 协议 \"{name}\" 的 query.fallbackLength 必须 >= 1");
            return new QuerySpec
            {
                Header = header,
                ReportIdFromCaps = true,
                PadToInterfaceOutputLength = q.PadToInterfaceOutputLength,
                FallbackLength = fallback,
            };
        }

        if (q.Length is not { } length || length <= 0)
            throw new InvalidOperationException(
                $"{prefix}: 协议 \"{name}\" 的 active.query.length 必须 > 0");

        var frame = new byte[length];
        if (q.Pad is { } pad) Array.Fill(frame, (byte)pad);
        if (string.IsNullOrWhiteSpace(q.Hex))
            return new QuerySpec { Fixed = frame };

        var parts = q.Hex.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            if (i >= frame.Length)
                throw new InvalidOperationException($"{prefix}: 协议 \"{name}\" 的 query.hex 超出 length={length}");
            if (!byte.TryParse(parts[i], System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out var b))
                throw new InvalidOperationException($"{prefix}: 协议 \"{name}\" 的 query.hex 第 {i} 段不是十六进制");
            frame[i] = b;
        }
        return new QuerySpec { Fixed = frame };
    }

    private static bool TryParseByteHex(string text, out byte value)
    {
        value = 0;
        var s = text.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
        return byte.TryParse(s, System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture, out value);
    }

    /// <summary>位域掩码：缺省整字节；0 会把所有取值抹平，属配置错误，直接拒。</summary>
    private static int BuildMask(int? mask, string name, string prefix, string where)
    {
        if (mask is not { } value) return 0xFF;
        if (value is < 0x01 or > 0xFF)
            throw new InvalidOperationException(
                $"{prefix}: 协议 \"{name}\" 的 {where}.mask {value} 非法（取值 1..255）");
        return value;
    }

    private static FieldType ParseFieldType(string? text, string name, string prefix)
        => (text ?? "u8").Trim().ToLowerInvariant() switch
        {
            "u8" or "uint8" => FieldType.U8,
            "u16" or "uint16" => FieldType.U16,
            "u24" or "uint24" => FieldType.U24,
            "u32" or "uint32" => FieldType.U32,
            "bit4" => FieldType.Bit4,
            "bit" => FieldType.Bit,
            var other => throw new InvalidOperationException(
                $"{prefix}: 协议 \"{name}\" 的字段类型 \"{other}\" 不在闭类型集内"),
        };

    private static IntMatch? ToMatch(JsonNode? node, string name, string prefix, string where)
    {
        if (node is null) return null;
        if (node is JsonValue v && v.TryGetValue<int>(out var single)) return new IntMatch(single, null, null, null, null);
        if (node is JsonArray arr)
        {
            var values = arr.Select(x => x!.GetValue<int>()).ToArray();
            return new IntMatch(null, null, null, values, null);
        }
        if (node is JsonObject obj)
        {
            int? Get(string key) => obj[key] is { } n && n.GetValueKind() == JsonValueKind.Number ? n.GetValue<int>() : null;
            int[]? GetArray(string key) => obj[key] is JsonArray a ? a.Select(x => x!.GetValue<int>()).ToArray() : null;

            var match = new IntMatch(Get("eq"), Get("min"), Get("max"), null, GetArray("not"));
            if (match == new IntMatch(null, null, null, null, null))
                throw new InvalidOperationException($"{prefix}: 协议 \"{name}\" 的 {where} 是空对象");
            return match;
        }
        throw new InvalidOperationException($"{prefix}: 协议 \"{name}\" 的 {where} 既不是数字也不是数组/对象");
    }

    private static int ParseKey(string text, string name, string prefix)
    {
        if (int.TryParse(text, out var dec)) return dec;
        if (TryParseHex(text, out var hex)) return hex;
        throw new InvalidOperationException($"{prefix}: 协议 \"{name}\" 的映射表键 \"{text}\" 不是数字");
    }

    private static void ValidateOffsets(ProtocolSpec spec, string name, string prefix)
    {
        if (spec.Passive is { } passive)
            ValidateFrame(passive, name, prefix, "passive");
        if (spec.Active is not { } active) return;
        ValidateFrame(active.Response, name, prefix, "active.response");
        // 动态模板的长度运行时才知道，加载期只能校验固定写法。
        ValidateQuery(spec.Interface.OutputLength, active.Query.Fixed?.Length, name, prefix);
    }

    /// <summary>Any 非 null 即优先；空集合没有下界，不能写成 Length &gt; 0 再落到 Eq。</summary>
    internal static int? TryGetMinimumAcceptedValue(IntMatch match)
    {
        if (match.Any is { } any)
        {
            if (any.Length == 0) return null;
            int min = any[0];
            for (int i = 1; i < any.Length; i++)
                if (any[i] < min) min = any[i];
            return min;
        }

        if (match.Eq is { } eq) return eq;
        return match.Min;
    }

    /// <summary>负的主分支和字段 offset 一律拒绝；有 Length 下界才验宽度。见 docs/dev/protocol-json.md §4。</summary>
    private static void ValidateFrame(FrameSpec frame, string name, string prefix, string where)
    {
        int primary = frame.TryOffsets[0];
        if (primary < 0)
            throw new InvalidOperationException(
                $"{prefix}: 协议 \"{name}\" 的 {where} TryOffsets[0]={primary} 为负");

        void RejectNegative(int offset, string field)
        {
            if (offset < 0)
                throw new InvalidOperationException(
                    $"{prefix}: 协议 \"{name}\" 的 {where}.{field} 偏移 {offset} 为负");
        }

        if (frame.Percent is { } p) RejectNegative(p.Offset, "percent");
        if (frame.Charge is { } c) RejectNegative(c.Offset, "charge");
        if (frame.Link is { } l) RejectNegative(l.Offset, "link");
        if (frame.Mode is { } m) RejectNegative(m.Offset, "linkMode");
        if (frame.Pointer is { } pointer)
            foreach (var (field, spec) in PointerFields(pointer)) RejectNegative(spec.Offset, field);
        foreach (var (off, _) in frame.Prefix) RejectNegative(off, "prefix");

        if (frame.Length is not { } length) return;
        if (TryGetMinimumAcceptedValue(length) is not { } len) return;

        void CheckWidth(int offset, int width, string field)
        {
            // (long)offset + width：int 在 MaxValue 附近回绕成负数，越界比较会放行
            long end = ((long)offset + width) + primary;
            if (end > len)
                throw new InvalidOperationException(
                    $"{prefix}: 协议 \"{name}\" 的 {where}.{field} 偏移 {offset}+{width}（TryOffsets[0]={primary}）超出帧长 {len}");
        }

        if (frame.Percent is { } percent) CheckWidth(percent.Offset, Width(percent.Type), "percent");
        if (frame.Charge is { } charge) CheckWidth(charge.Offset, Width(charge.Type), "charge");
        if (frame.Link is { } link) CheckWidth(link.Offset, 1, "link");
        if (frame.Mode is { } mode) CheckWidth(mode.Offset, 1, "linkMode");
        if (frame.Pointer is { } wide)
            foreach (var (field, spec) in PointerFields(wide)) CheckWidth(spec.Offset, Width(spec.Type), field);
        foreach (var (off, _) in frame.Prefix) CheckWidth(off, 1, "prefix");

        static IEnumerable<(string Field, FieldSpec Spec)> PointerFields(PointerSpec pointer)
        {
            if (pointer.DpiX is { } dpiX) yield return ("dpiX", dpiX);
            if (pointer.DpiY is { } dpiY) yield return ("dpiY", dpiY);
            if (pointer.DpiLevel is { } level) yield return ("dpiLevel", level);
            if (pointer.DpiLevelCount is { } count) yield return ("dpiLevelCount", count);
            if (pointer.ReportRateSettingHz is { } rate) yield return ("rateHz", rate);
        }
    }

    /// <summary>OutputLength 只有 Eq 才是确切输出长度，Min 不能拿来卡查询帧。</summary>
    private static void ValidateQuery(IntMatch? outputLength, int? queryLength, string name, string prefix)
    {
        if (queryLength is not { } queryLengthValue) return;
        if (outputLength?.Eq is not { } exact) return;
        if ((long)queryLengthValue > exact)
            throw new InvalidOperationException(
                $"{prefix}: 协议 \"{name}\" 的 active.query 长度 {queryLengthValue} 超出 outputLength {exact}");
    }

    private static int Width(FieldType type) => type switch
    {
        FieldType.U16 => 2,
        FieldType.U24 => 3,
        FieldType.U32 => 4,
        _ => 1,
    };

    private static List<(DeviceEntry Entry, JsonObject? Override)> ReadDevices(JsonObject root, string prefix)
    {
        if (root["devices"] is not JsonArray list)
            throw new InvalidOperationException($"{prefix}: 缺少 devices 数组");
        var result = new List<(DeviceEntry, JsonObject?)>(list.Count);
        for (int i = 0; i < list.Count; i++)
        {
            var item = list[i];
            DeviceDto dto;
            try
            {
                dto = item?.Deserialize<DeviceDto>(JsonOptions)
                    ?? throw new InvalidOperationException(
                        $"{prefix}/devices.json: 第 {i + 1} 条设备为 null");
            }
            catch (JsonException ex)
            {
                var path = string.IsNullOrEmpty(ex.Path) ? "" : $"（JSON Path: {ex.Path}）";
                throw new InvalidOperationException(
                    $"{prefix}/devices.json: {DescribeDevice(item, i + 1)} JSON 不合法: {ex.Message}{path}", ex);
            }
            if (!TryParseHex(dto.Vid, out var vid) || !TryParseHex(dto.Pid, out var pid))
                throw new InvalidOperationException($"{prefix}/devices.json: {dto.Vid}:{dto.Pid} 不是合法 VID:PID");
            if (string.IsNullOrWhiteSpace(dto.Protocol))
                throw new InvalidOperationException($"{prefix}/devices.json: {dto.Vid}:{dto.Pid} 缺少 protocol");
            TryParseHex(dto.PairedPid, out var paired);
            if (dto.Override is { } patch) RejectCapabilitiesInOverride(patch, vid, pid, prefix);
            result.Add((new DeviceEntry
            {
                VendorId = vid,
                ProductId = pid,
                Model = dto.Model?.Trim() ?? "",
                Kind = ParseKind(dto.Kind, $"{dto.Vid}:{dto.Pid}", prefix),
                Protocol = dto.Protocol.Trim(),
                PairedPid = paired,
                Wired = dto.Wired,
                Wireless24GReceiver = dto.Wireless24GReceiver,
                Role = dto.Role?.Trim() ?? "",
                Group = dto.Group?.Trim() ?? "",
                Capabilities = ReadCapabilities(dto.Capabilities, vid, pid, prefix),
                ActiveOperations = ReadActiveOperations(dto.ActiveOperations, vid, pid, prefix),
            }, dto.Override));
        }
        return result;
    }

    /// <summary>反序列化失败时设备 DTO 还不存在，只能从原始节点取 VID:PID；序号从 1 开始。</summary>
    private static string DescribeDevice(JsonNode? item, int index)
    {
        var vid = item?["vid"] is { } v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;
        var pid = item?["pid"] is { } p && p.GetValueKind() == JsonValueKind.String ? p.GetValue<string>() : null;
        return TryParseHex(vid, out var vendorId) && TryParseHex(pid, out var productId)
            ? $"第 {index} 条设备 {vendorId:X4}:{productId:X4}"
            : $"第 {index} 条设备";
    }

    /// <summary>override 只覆盖协议字段：capabilities 写进来会在反序列化时被丢弃，必须在合并前拦下。</summary>
    private static void RejectCapabilitiesInOverride(JsonObject patch, ushort vid, ushort pid, string prefix)
    {
        if (FindCapabilitiesPath(patch, "override") is not { } path) return;
        throw new InvalidOperationException(
            $"{prefix}/devices.json: 设备 {vid:X4}:{pid:X4} 的 {path} 不能声明——override 只覆盖协议字段，" +
            "capabilities 必须声明在设备条目顶层的 capabilities 上（devices[].capabilities）");
    }

    /// <summary>递归找 capabilities 并返回字段路径（协议对象与设备 override 共用）；只跳过 map / mapValue 的值——它们的键是数据不是协议字段。</summary>
    private static string? FindCapabilitiesPath(JsonNode? node, string path)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, value) in obj)
                {
                    var childPath = path.Length == 0 ? key : $"{path}.{key}";
                    if (string.Equals(key, "capabilities", StringComparison.OrdinalIgnoreCase)) return childPath;
                    if (IsFieldMapKey(key)) continue;
                    if (FindCapabilitiesPath(value, childPath) is { } hit) return hit;
                }
                return null;
            case JsonArray list:
                for (int i = 0; i < list.Count; i++)
                    if (FindCapabilitiesPath(list[i], $"{path}[{i}]") is { } hit) return hit;
                return null;
            default:
                return null;
        }
    }

    /// <summary>map / mapValue 的键是数字取值表、不是 schema；往里递归会把业务数据当成字段名。</summary>
    private static bool IsFieldMapKey(string key)
        => string.Equals(key, "map", StringComparison.OrdinalIgnoreCase)
           || string.Equals(key, "mapValue", StringComparison.OrdinalIgnoreCase);

    /// <summary>能力名用 camelCase；未知名字一律报错——拼错静默成 Unverified 等于把已验能力悄悄丢掉。</summary>
    internal static readonly Dictionary<string, DeviceCapability> CapabilityNames = new(StringComparer.Ordinal)
    {
        ["batteryRead"] = DeviceCapability.BatteryRead,
        ["dpiRead"] = DeviceCapability.DpiRead,
        ["dpiLevelRead"] = DeviceCapability.DpiLevelRead,
        ["rateRead"] = DeviceCapability.RateRead,
        ["dpiWrite"] = DeviceCapability.DpiWrite,
        ["rateWrite"] = DeviceCapability.RateWrite,
        ["connectionRead"] = DeviceCapability.ConnectionRead,
        ["chargingRead"] = DeviceCapability.ChargingRead,
    };

    /// <summary>缺省或空对象都得到"全部 Unverified"；非法类型/名字/状态带 VID:PID 与字段名报错。</summary>
    private static CapabilitySet ReadCapabilities(JsonNode? node, ushort vid, ushort pid, string prefix)
    {
        if (node is null) return CapabilitySet.Empty;
        if (node is not JsonObject map)
            throw new InvalidOperationException(
                $"{prefix}/devices.json: 设备 {vid:X4}:{pid:X4} 的 capabilities 必须是对象");

        var declared = new List<KeyValuePair<DeviceCapability, CapabilityState>>(map.Count);
        foreach (var (name, value) in map)
        {
            if (!CapabilityNames.TryGetValue(name, out var capability))
                throw new InvalidOperationException(
                    $"{prefix}/devices.json: 设备 {vid:X4}:{pid:X4} 的 capabilities.{name} 不是已知能力" +
                    $"（可选：{string.Join(" / ", CapabilityNames.Keys)}）");
            declared.Add(new(capability, ParseCapabilityState(value, name, vid, pid, prefix)));
        }
        return CapabilitySet.Create(declared);
    }

    private static CapabilityState ParseCapabilityState(JsonNode? value, string field,
        ushort vid, ushort pid, string prefix)
    {
        if (value is not JsonValue v || !v.TryGetValue<string>(out var text))
            throw new InvalidOperationException(
                $"{prefix}/devices.json: 设备 {vid:X4}:{pid:X4} 的 capabilities.{field} 必须是字符串状态值");

        return text.Trim().ToLowerInvariant() switch
        {
            "supported" => CapabilityState.Supported,
            "unsupported" => CapabilityState.Unsupported,
            "unverified" => CapabilityState.Unverified,
            var other => throw new InvalidOperationException(
                $"{prefix}/devices.json: 设备 {vid:X4}:{pid:X4} 的 capabilities.{field} 状态 \"{other}\" 非法" +
                "（supported / unsupported / unverified）"),
        };
    }

    private static IReadOnlySet<ActiveOperation> ReadActiveOperations(
        JsonNode? node, ushort vid, ushort pid, string prefix)
    {
        if (node is null) return new HashSet<ActiveOperation>();
        if (node is not JsonArray list)
            throw new InvalidOperationException(
                $"{prefix}/devices.json: 设备 {vid:X4}:{pid:X4} 的 activeOperations 必须是数组");

        var result = new HashSet<ActiveOperation>();
        foreach (var item in list)
        {
            if (item is not JsonValue value || !value.TryGetValue<string>(out var text))
                throw new InvalidOperationException(
                    $"{prefix}/devices.json: 设备 {vid:X4}:{pid:X4} 的 activeOperations 只能包含字符串");

            if (!ActiveOperationNames.ByName.TryGetValue(text.Trim(), out var operation))
                throw new InvalidOperationException(
                    $"{prefix}/devices.json: 设备 {vid:X4}:{pid:X4} 的 activeOperations 含未知操作 \"{text}\"" +
                    $"（可选：{string.Join(" / ", ActiveOperationNames.ByName.Keys)}）");
            result.Add(operation);
        }
        return result;
    }

    private static JsonObject MergeObject(JsonObject target, JsonObject patch)
    {
        var result = (JsonObject)target.DeepClone();
        MergeInto(result, patch);
        return result;
    }

    private static void MergeInto(JsonObject target, JsonObject patch)
    {
        foreach (var (key, value) in patch)
        {
            if (key is "extends" or "override") continue;
            if (value is JsonObject patchChild && target[key] is JsonObject targetChild)
                MergeInto(targetChild, patchChild);
            else
                target[key] = value?.DeepClone();
        }
    }

    /// <summary>解析 <c>0x24AE</c> / <c>24AE</c> 两种写法。</summary>
    public static bool TryParseHex(string? text, out ushort value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
        return ushort.TryParse(s, System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture, out value);
    }

    private sealed class ProtocolDto
    {
        public string? Kind { get; set; }
        public bool Pollable { get; set; }
        public bool ChargeDebounce { get; set; }
        public string? Implementation { get; set; }
        public string? CodeFamily { get; set; }
        public InterfaceDto? Interface { get; set; }
        public FrameDto? Passive { get; set; }
        public ActiveDto? Active { get; set; }
        public int? ProbeWindowMs { get; set; }
    }

    private sealed class InterfaceDto
    {
        public JsonNode? UsagePage { get; set; }
        public JsonNode? Usage { get; set; }
        public JsonNode? InputLength { get; set; }
        public JsonNode? OutputLength { get; set; }
        public JsonNode? FeatureLength { get; set; }
        public JsonNode? ReportId { get; set; }
        public string? PathContains { get; set; }
        public List<InterfaceDto>? AnyOf { get; set; }
    }

    private sealed class FrameDto
    {
        public int[]? TryOffsets { get; set; }
        public int[]? ReportId { get; set; }
        public int? Xor { get; set; }
        public PrefixDto[]? Prefix { get; set; }
        public FieldsDto? Fields { get; set; }
        public RangeDto? ValidPercent { get; set; }
        public JsonNode? Length { get; set; }
        public bool RequirePercent { get; set; }
        public string? ChargeWhenMissing { get; set; }
        public int? FullAt { get; set; }
    }

    private sealed class PrefixDto
    {
        public int Offset { get; set; }
        public int Value { get; set; }
    }

    private sealed class FieldsDto
    {
        public PercentDto? Percent { get; set; }
        public FieldDto? Charge { get; set; }
        public FieldDto? Link { get; set; }
        public FieldDto? LinkMode { get; set; }
        public FieldDto? DpiX { get; set; }
        public FieldDto? DpiY { get; set; }
        public FieldDto? DpiLevel { get; set; }
        public FieldDto? DpiLevelCount { get; set; }
        public FieldDto? RateHz { get; set; }
    }

    private sealed class PercentDto
    {
        public int Offset { get; set; }
        public string? Type { get; set; }
        public int? Mask { get; set; }
        public JsonNode? Map { get; set; }
    }

    private sealed class FieldDto
    {
        public int Offset { get; set; }
        public string? Type { get; set; }
        public int? Bit { get; set; }
        public int? ConnectedWhen { get; set; }
        public string? OnlyWhenMode { get; set; }
        public int? Mask { get; set; }
        public Dictionary<string, string>? Map { get; set; }
        public Dictionary<string, string>? Table { get; set; }
        public Dictionary<string, int>? MapValue { get; set; }
        public int? Min { get; set; }
        public int? Max { get; set; }
        public string? On { get; set; }
        public bool? NonZero { get; set; }
        public bool? Zero { get; set; }
        public string? OnMiss { get; set; }
        public int? FullAt { get; set; }
    }

    private sealed class RangeDto
    {
        public int Min { get; set; } = 1;
        public int Max { get; set; } = 100;
    }

    private sealed class ActiveDto
    {
        public QueryDto? Query { get; set; }
        public int? WindowMs { get; set; }
        public int? Attempts { get; set; }
        public FrameDto? Response { get; set; }
        public bool RejectQueryEcho { get; set; }
    }

    private sealed class QueryDto
    {
        public int? Length { get; set; }
        public string? Hex { get; set; }
        public int? Pad { get; set; }
        public string? Header { get; set; }
        public bool ReportIdFromCaps { get; set; }
        public bool PadToInterfaceOutputLength { get; set; }
        public int? FallbackLength { get; set; }
    }

    private sealed class DeviceDto
    {
        public string? Vid { get; set; }
        public string? Pid { get; set; }
        public string? Model { get; set; }
        public string? Kind { get; set; }
        public string? Protocol { get; set; }
        public string? PairedPid { get; set; }
        public string? ProductContains { get; set; }
        public string? Status { get; set; }
        public bool Wired { get; set; }
        public bool Wireless24GReceiver { get; set; }
        public string? Role { get; set; }
        public string? Group { get; set; }

        /// <summary>用 JsonNode 收，好把"不是对象 / 值不是字符串"变成带 VID:PID 的加载期错误，而不是反序列化异常。</summary>
        public JsonNode? Capabilities { get; set; }

        public JsonNode? ActiveOperations { get; set; }

        public JsonObject? Override { get; set; }
    }
}

/// <summary>一套规格加载后的只读视图。</summary>
internal sealed class SpecBundle
{
    public SpecBundle(
        Dictionary<string, ProtocolSpec> protocols,
        Dictionary<(ushort, ushort), DeviceEntry> devices,
        Dictionary<(ushort, ushort), ProtocolSpec> deviceSpecs,
        HashSet<ushort> vendors,
        List<ProtocolSpec> ordered,
        string brand)
    {
        Protocols = protocols;
        Devices = devices;
        DeviceSpecs = deviceSpecs;
        Vendors = vendors;
        Ordered = ordered;
        Brand = brand;
    }

    public Dictionary<string, ProtocolSpec> Protocols { get; }
    public Dictionary<(ushort, ushort), DeviceEntry> Devices { get; }
    public Dictionary<(ushort, ushort), ProtocolSpec> DeviceSpecs { get; }
    public HashSet<ushort> Vendors { get; }

    /// <summary>按 JSON 书写顺序排列的协议，即未收录设备的探测优先级。</summary>
    public List<ProtocolSpec> Ordered { get; }

    /// <summary>显示名前缀。</summary>
    public string Brand { get; }
}
