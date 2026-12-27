using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.GameSir;

/// <summary>
/// 功 能： 盖世小鸡 (GameSir) G7 Pro CE 2.4G 手柄插件：心跳开流 + 突发读电量。
/// 2026/10/19 21:45:00 zc165
/// 帧布局与"心跳维持状态流"的实测依据见 docs/hardware/brands/gamesir.md §1。
/// </summary>
public sealed class GameSirPlugin : BatteryPluginBase
{
    /// <summary>盖世小鸡 USB 厂商 ID。</summary>
    public const ushort GameSirVid = 0x3537;

    /// <summary>配置通道的 usage_page（官方设备表 UsagePage 65520 = 0xFFF0）。</summary>
    public const ushort ConfigUsagePage = 0xFFF0;

    public override string Name => "GameSir";
    public override string DisplayName => "盖世小鸡";
    public override string DisplayNameEn => "GAMESIR";
    public override DeviceKind Kind => DeviceKind.Gamepad;

    /// <summary>心跳要写帧，不参与 15 秒快速发现（走 <see cref="ProbeCooldown"/> 控制重试）。</summary>
    public override bool SupportsFastDiscovery => false;

    /// <summary>探测失败后 30 秒再试：手柄开机/唤醒后不必等满一轮。</summary>
    protected override TimeSpan ProbeCooldown => TimeSpan.FromSeconds(30);

    /// <summary>探测会发心跳帧，故声明写入（受插件开关 + 熔断闸门约束）。</summary>
    protected override bool ProbeWrites => true;

    /// <summary>
    /// 离线判定：读不到就是读不到——心跳发过但窗口内没有状态帧，按失败计数走熔断（3 次≈3 分钟）。
    /// <c>CountPollFailures = false</c>：只有已发且完整耗尽窗口才计一次。
    /// <c>Silence = 0</c>：没有常驻被动流，沉默不是判据。
    /// </summary>
    protected override OfflinePolicy Offline { get; } = new()
    {
        Silence = TimeSpan.Zero,
        CountPollFailures = false,
    };

    internal override bool AllowsRequest(HidDeviceInfo info, ActiveOperation operation, HidRequest r)
        => operation == ActiveOperation.BatteryRead && IsCandidate(info) &&
           r.IsOutput(IsNova(info) ? NovaRequest() : GameSirCodec.BuildHeartbeat(info.OutputReportLength));

    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => operation == ActiveOperation.BatteryRead && IsCandidate(info);

    private sealed record Catalog(string[] G7Pids, string Pid, string Collection, ushort Page,
        int Size, string Protocol, string Request, int Address, int AddressLength, int Percent, string Evidence);

    private static readonly Catalog Routes = LoadRoutes();

    private static Catalog LoadRoutes()
    {
        using var stream = typeof(GameSirPlugin).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.GameSir.gamesir-catalog.json") ?? throw new InvalidDataException("GameSir catalog");
        var data = System.Text.Json.JsonSerializer.Deserialize<Catalog>(stream,
            new System.Text.Json.JsonSerializerOptions
            {
                PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
                UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
            });
        if (data == null || data.Address < 1 || data.AddressLength < 1 ||
            data.Address + data.AddressLength > data.Percent || data.Percent >= data.Size ||
            Convert.FromHexString(data.Request).Length > data.Size || string.IsNullOrWhiteSpace(data.Evidence))
            throw new InvalidDataException("GameSir route");
        return data;
    }

    internal static bool IsNova(HidDeviceInfo info)
    {
        var path = info.DevicePath.Split('#');
        return info.VendorId == GameSirVid && info.ProductId == Convert.ToUInt16(Routes.Pid, 16)
            && path.Length >= 3 && path[0].Equals(@"\\?\hid", StringComparison.OrdinalIgnoreCase)
            && path[1].Equals($"vid_{GameSirVid:x4}&pid_{Routes.Pid}&{Routes.Collection}", StringComparison.OrdinalIgnoreCase)
            && info.UsagePage == Routes.Page && info.InputReportLength == Routes.Size
            && info.OutputReportLength == Routes.Size && info.OutputReportId is null or 0;
    }

    internal static bool Matches(HidDeviceInfo info)
        => IsNova(info) || (info.VendorId == GameSirVid && Routes.G7Pids.Contains(info.ProductId.ToString("X4"))
            && info.UsagePage == ConfigUsagePage && info.Usage == 64
            && info.InputReportLength == 64 && info.OutputReportLength == 64
            && (info.OutputReportId == null || info.OutputReportId == GameSirCodec.ConfigReportId));

    protected override bool IsCandidate(HidDeviceInfo info) => Matches(info);

    protected override bool CanReuseRoute(HidDeviceInfo opened, HidDeviceInfo current)
        => Matches(current) && opened.ProductId == current.ProductId && opened.Product == current.Product
            && opened.SerialNumber == current.SerialNumber && opened.Version == current.Version
            && opened.Usage == current.Usage && opened.OutputReportId == current.OutputReportId;

    internal static byte[] NovaRequest()
    {
        var request = new byte[Routes.Size];
        Convert.FromHexString(Routes.Request).CopyTo(request, 0);
        return request;
    }

    internal static int? NovaLevel(byte[] input)
    {
        if (input.Length != Routes.Size || input[0] != 0 ||
            !input.AsSpan(Routes.Address, Routes.AddressLength).ContainsAnyExcept((byte)0) ||
            input.AsSpan().SequenceEqual(NovaRequest())) return null;
        int percent = input[Routes.Percent];
        return percent <= 100 ? percent : null;
    }

    internal static async Task<int?> ReadNovaAsync(HidDeviceHandle handle, Action? exhausted = null)
    {
        const ActiveOperation op = ActiveOperation.BatteryRead;
        if (!IsNova(handle.Info) || !handle.IsOperationAllowed(op) ||
            !handle.HasReport(NativeHid.HIDP_REPORT_TYPE.HidP_Input, 0, Routes.Size) ||
            !handle.HasReport(NativeHid.HIDP_REPORT_TYPE.HidP_Output, 0, Routes.Size) ||
            !handle.WriteOutput(NovaRequest(), TimeSpan.FromMilliseconds(500), op, quiet: true)) return null;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var (input, timeout) = await handle.ReadInputResultAsync(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
            if (!handle.IsOperationAllowed(op) || (input == null && !timeout)) return null;
            if (input != null && NovaLevel(input) is int percent)
            {
                // 应答含设备地址，只记录报告 ID 和电量原始字节。
                if (Log.IsEnabled(LogLevel.Debug))
                    Log.Debug($"启明星 2 电量={percent}% 报告={input[0]:X2} 原始电量={Log.Hex(input.AsSpan(Routes.Percent, 1))}");
                return percent;
            }
        }
        if (handle.IsOperationAllowed(op)) exhausted?.Invoke();
        return null;
    }

    /// <summary>
    /// 探测 = 发一帧心跳，窗口内等状态帧。
    ///
    /// **为什么能脱离官方软件**：真机实测心跳 `0F F2 00` 就是状态流的开关——
    /// 不发时 0x12 为 0 帧，发一帧立刻涌出约 250 帧/秒、并维持约 2 秒。
    /// 官方客户端每秒发心跳维持流，本插件只在轮询时突发发一帧，读取后让流自然停止。
    /// </summary>
    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
        => ProbeAsync(handle).GetAwaiter().GetResult();

    protected override async Task<(string Protocol, int? Percent, ChargingState Charging)?> ProbeAsync(
        HidDeviceHandle handle)
    {
        if (IsNova(handle.Info))
        {
            var level = await ReadNovaAsync(handle).ConfigureAwait(false);
            return level is int percent ? (Routes.Protocol, percent, ChargingState.Unknown) : null;
        }
        var found = await HeartbeatAndReadAsync(handle, TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        if (found is not { } value) return null;

        return (ProtocolName, value.Percent, GameSirCodec.MapCharging(value.Percent, value.Charging));
    }

    /// <summary>轮询 = 发一帧心跳并读 2 秒。写入被开关/熔断挡住时不发帧、不记账。</summary>
    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
    {
        if (!CanWrite(dev)) return null;

        if (IsNova(dev.Handle.Info))
        {
            var level = ReadNovaAsync(dev.Handle, () => ReportQueryFailure(dev, requestOffline: false))
                .GetAwaiter().GetResult();
            if (level == null) return null;
            ReportPollAnswered(dev);
            return (level, ChargingState.Unknown);
        }
        var read = HeartbeatAndReadAsync(dev.Handle, TimeSpan.FromSeconds(2),
            () => ReportQueryFailure(dev, requestOffline: false)).GetAwaiter().GetResult();
        if (read == null) return null;

        ReportPollAnswered(dev);
        return (read.Value.Percent, GameSirCodec.MapCharging(read.Value.Percent, read.Value.Charging));
    }

    /// <summary>协议名（心跳开流 + 状态帧读数）。</summary>
    private const string ProtocolName = "gamesir-state12";

    /// <summary>
    /// 发一帧心跳，然后在窗口内读状态帧，取第一条有效读数。
    ///
    /// 状态流约 250 帧/秒，窗口只需几十毫秒就能拿到读数；这里给到 2 秒是为了容忍
    /// 手柄刚唤醒、或第一帧电量还是占位值的情况。
    /// </summary>
    private static async Task<(int Percent, bool Charging)?> HeartbeatAndReadAsync(
        HidDeviceHandle handle, TimeSpan window, Action? exhausted = null)
    {
        int length = handle.Info.OutputReportLength;
        var frame = GameSirCodec.BuildHeartbeat(length);

        if (!handle.WriteOutput(frame, TimeSpan.FromMilliseconds(500), ActiveOperation.BatteryRead))
        {
            Log.Info($"盖世小鸡 心跳写失败（len={length}）");
            return null;
        }

        var clock = System.Diagnostics.Stopwatch.StartNew();
        int frames = 0;
        var reportIds = new Dictionary<byte, int>();
        byte? firstId = null;
        while (clock.Elapsed < window)
        {
            var remaining = window - clock.Elapsed;
            var slice = remaining < TimeSpan.FromMilliseconds(200) ? remaining : TimeSpan.FromMilliseconds(200);
            if (slice <= TimeSpan.Zero) break;

            var (input, timeout) = await handle.ReadInputResultAsync(slice).ConfigureAwait(false);
            if (!handle.IsOperationAllowed(ActiveOperation.BatteryRead)) return null;
            if (timeout) continue;
            if (input == null) return null;
            frames++;

            byte id = input.Length > 0 ? input[0] : (byte)0;
            firstId ??= id;
            reportIds[id] = reportIds.TryGetValue(id, out var n) ? n + 1 : 1;

            if (input.Length != handle.Info.InputReportLength || !GameSirCodec.TryParseState(input, out var state)) continue;

            Log.Info($"盖世小鸡 状态帧: 电量={state.Percent}% 充电={state.Charging}");
            return (state.Percent, state.Charging);
        }

        // 记 report ID 分布：收到几千帧却解析不出时，才能立刻看出是"接到了别的集合"还是"布局变了"。
        if (handle.IsOperationAllowed(ActiveOperation.BatteryRead)) exhausted?.Invoke();
        var dist = string.Join(",", reportIds.OrderByDescending(kv => kv.Value).Take(4)
            .Select(kv => $"0x{kv.Key:X2}×{kv.Value}"));
        Log.Info($"盖世小鸡 心跳后无有效状态帧（收到 {frames} 帧，report={dist}，首帧 id=0x{(firstId ?? 0):X2}）");
        return null;
    }

    /// <summary>显示名：产品串优先（dongle 常报 "Xbox 360 Controller for Windows"，故不可用时退回型号）。</summary>
    protected override string BuildDisplayName(HidDeviceInfo info)
    {
        if (IsNova(info)) return "盖世小鸡 启明星 2";
        var model = GameSirCodec.CleanProductName(info.Product);
        if (string.IsNullOrEmpty(model) || model.Contains("Xbox 360", StringComparison.OrdinalIgnoreCase))
            model = "G7 Pro";
        return $"盖世小鸡 {model}";
    }
}
