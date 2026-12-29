using System.Collections.Concurrent;
using System.Text;
using VigilWatt.Core.Devices;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Settings;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Logitech;

/// <summary>
/// 功 能： 罗技品牌插件：PRO X 2 使用基类 Centurion 流程；其它设备保留既有 HID++ 流程。
/// 2026/10/06 15:53:36 xliu
/// 2026/10/23 20:58:09 nyamu
/// 电量读取级联：Unified Battery 0x1004 → Battery Status 0x1000 → Battery Voltage 0x1001 → ADC Measurement 0x1F20 → HID++ 1.0 寄存器 0x07/0x0D（协议细节见 docs/hardware/brands/logitech.md）。
/// </summary>
public sealed class LogitechPlugin : BatteryPluginBase, IBatteryPlugin
{
    public const ushort LogitechVid = 0x046D;
    public const ushort HidppUsagePage = 0xFF43;

    /// <summary>HID 规范的厂商自定义页（罗技 HID++ 集合实际多用这个页）。</summary>
    public const ushort VendorUsagePage = 0xFF00;

    /// <summary>发现阶段 ping 超时。本机 Bolt 实测醒着约 1.0s 才回（400ms 会假阴性）；睡着时 7 槽 × 1.5s ≈ 10s（旧版短接口 3s×7 ≈ 21s），可接受。</summary>
    private static readonly TimeSpan DiscoverTimeout = TimeSpan.FromMilliseconds(1500);

    /// <summary>已发现至少一台后，空槽快速扫过的超时。</summary>
    private static readonly TimeSpan FastSlotTimeout = TimeSpan.FromMilliseconds(400);

    /// <summary>空槽 Ping 超时后的负缓存：冷却期内不再写、不等（CR-62）。</summary>
    private static readonly TimeSpan EmptySlotCooldown = TimeSpan.FromMinutes(5);

    /// <summary>DPI / 回报率刷新间隔：只有用户按 DPI 键才会变，没必要跟着电量节拍发请求。</summary>
    private static readonly TimeSpan PointerRefreshInterval = TimeSpan.FromMinutes(2);

    /// <summary>指针 feature 探测超时：不支持的 feature 要等满超时，压短以免拖慢整轮轮询（电量读仍是 3 秒）。</summary>
    private static readonly TimeSpan PointerProbeTimeout = TimeSpan.FromMilliseconds(600);

    /// <summary>指针 feature 的重试预算：休眠时首次探测会假阴性，探不到先重试，超预算才认定不支持。</summary>
    private const int PointerProbeAttempts = 5;

    /// <summary>插件开关的键，与 <c>AppSettings.PluginEnabled</c> 对应（插件开关即写入开关，见 <see cref="WritesEnabled"/>）。</summary>
    public const string SettingsKey = "Logitech";

    public override string Name => SettingsKey;
    public override string DisplayName => "罗技";
    public override string DisplayNameEn => "LOGITECH";

    /// <summary>罗技接收器同时管鼠标和键盘，按型号分不出来 → Unknown，UI 退回按名字猜。</summary>
    public override DeviceKind Kind => DeviceKind.Unknown;

    /// <summary>HID++ 探测要写帧（ping / GetFeature），不参与 15 秒快速发现节拍，避免写入频率上升。</summary>
    public override bool SupportsFastDiscovery => false;

    /// <summary>同理不参与：HID++ 的发现要 ping 7 个槽位（睡着时约 10 秒），每 15 秒跑一遍代价太高；
    /// 罗技靠自发的 HID++ 通知做实时更新，不需要加快发现节拍。</summary>
    public override bool SupportsDiscoveryProbe => false;

    /// <summary>写入许可 = **插件开关**（默认关）。罗技没有只读模式，"开着却关写入"只会让人以为坏了（CR-37）。
    /// 两个写点同一道闸门：HID++ 经 <c>HidppIO.WritesAllowed</c> 读它，Centurion 在 <c>WriteOutput</c> 前直接查它（CR-01）。</summary>
    protected override bool WritesEnabled => IsWritesEnabled(SettingsKey);

    protected override OfflinePolicy Offline { get; } = new() { CountPollFailures = false, MaxFailures = 4 };

    /// <summary>熔断阈值：连续这么多次查询无应答就停写。</summary>
    private const int MaxConsecutiveFailures = 3;

    /// <summary>
    /// 接口打开失败的退避期（固定值，与查询失败的递增退避无关）。接口**仍在位但打不开**
    /// （被别的会话占着 / 无权限）时，失败不能变成"永不重试"——那会让设备插着也永远读不到，
    /// 只有物理拔出重插才恢复（CR-17）。最坏每 10 分钟重试一次，代价可忽略。
    /// </summary>
    private static readonly TimeSpan OpenRetryBackoff = TimeSpan.FromMinutes(10);

    /// <summary>是否该再试一次打开：从没失败过，或退避期已过。</summary>
    private static bool CanRetryOpen(ReceiverSession session) =>
        !session.OpenFailed || DateTimeOffset.Now - session.OpenFailedAt >= OpenRetryBackoff;

    private static void MarkOpenFailed(ReceiverSession session)
    {
        if (session.UseAlternate)
        {
            // 长接口打开失败不应让正常的短接口跟着退避十分钟。
            session.UseAlternate = false;
            return;
        }
        session.OpenFailed = true;
        session.OpenFailedAt = DateTimeOffset.Now;
    }

    /// <summary>判断接口是否为 HID++ 兼容 vendor 通道。HIDP_CAPS 字段序早前写反过（已修），且各家把 vendor 页放在 usage_page 还是 usage 上不一，故对 0xFF00 / 0xFF43 两个候选值在**两个字段里都查**，避免因字段序差异漏掉设备。</summary>
    public static bool IsHidppInterface(HidDeviceInfo info) =>
        info.VendorId == LogitechVid &&
        (info.UsagePage == HidppUsagePage || info.Usage == HidppUsagePage ||
         info.UsagePage == VendorUsagePage || info.Usage == VendorUsagePage);

    private static bool IsCenturionCandidate(HidDeviceInfo info)
        => CenturionCodec.IsSupportedInterface(info.VendorId, info.ProductId, info.UsagePage, info.Usage,
            info.InputReportLength, info.OutputReportLength);

    private readonly ConcurrentDictionary<string, ReceiverSession> _sessions = new();

    /// <summary>认领表：Attach 时记下来，<see cref="ReconcileRemovals"/> 没有 claims 参数也要能释放。</summary>
    private DeviceClaimRegistry? _claims;

    private sealed class DevEntry
    {
        public required DeviceStatus Status;
        public byte ProtocolMajor = 2;
        public FeatureSlot UnifiedBattery = new();  // 0x1004
        public FeatureSlot BatteryStatus = new();   // 0x1000
        public FeatureSlot BatteryVoltage = new();  // 0x1001
        public FeatureSlot AdcMeasurement = new();  // 0x1F20
        public int? RegisterBattery;        // 1.0: 0x07 或 0x0D
        public ushort? WirelessPid;         // 配对寄存器 WPID，供电压曲线覆盖
        public byte? DpiIdx;                // 0x2201 / 0x2202 的 feature index；0 = 已确认不支持
        public bool DpiExtended;            // true = 走 0x2202（长报文）
        public byte? ReportRateIdx;         // 0x8060 / 0x8061 的 feature index；0 = 已确认不支持
        public bool ReportRateExtended;     // true = 走 0x8061（码表下标）
        public int DpiProbeMisses;          // DPI feature 探测失败次数（到预算才放弃）
        public int ReportRateProbeMisses;   // 回报率 feature 探测失败次数
        public DateTimeOffset NextPointerAt; // 下一次指针遥测刷新时刻（低频，独立于电量节拍）
        public int ConsecutiveFailures;
        public bool WritesDisabled;         // 熔断停写中
        public DateTimeOffset WritesDisabledAt;
        public int BreakerTrips;            // 熔断次数 = 递增退避档位
    }

    /// <summary>电量 feature 下标缓存：&gt;0 下标、0 确认不支持、null 还没确认。返回 0 = 本轮用不了。</summary>
    internal sealed class FeatureSlot
    {
        public byte? Index;
        private int _misses;

        public byte Resolve(HidppIO io, byte devIdx, ushort featureId)
        {
            if (Index is byte cached) return cached;
            Span<byte> args = stackalloc byte[2] { (byte)(featureId >> 8), (byte)featureId };
            var reply = io.Request(devIdx, 0, args, ActiveOperation.BatteryRead, out bool completed);
            if (!completed) return 0;
            var index = reply == null ? (byte)0 : HidppCodec.ParseFeatureIndex(reply);
            Index = HidppFeatureProbe.Next(Index, index, ref _misses);
            return Index ?? 0;
        }
    }

    private sealed class ReceiverSession
    {
        public required HidDeviceInfo Info;
        public required ClaimOwner Claim;
        public required string DeviceKey;
        public HidDeviceInfo? Alternate;
        public bool UseAlternate;
        public bool TriedAlternate;
        public HidDeviceInfo Channel => UseAlternate ? Alternate! : Info;
        public HidppIO? Io;
        public bool OpenFailed;
        public DateTimeOffset OpenFailedAt;             // 上次打开失败的时刻，供退避重试（CR-17）
        public bool DirectDevice;                       // true = 设备本体直连，false = 接收器
        public bool InitialScanDone;                    // 首次全槽扫描已完成
        public int NotReadyScans;                       // 连续"整轮一个都没应答"的次数（接收器刚插上时会这样）
        public int? ReportedSlotCount;                  // 接收器自报的配对槽位容量（0xB5/0x03）；null = 没读到
        public bool SlotCountProbed;                    // 每开一次句柄只探一次，避免每轮都白等超时
        public bool ReceiverInfoUnavailable;            // 0xB5 超时过一次：本会话不再试它的其他子寄存器
        public readonly ConcurrentDictionary<byte, DevEntry> Devices = new();
        public readonly ConcurrentDictionary<byte, DateTimeOffset> EmptySlotUntil = new();

        /// <summary>槽位扫描与链路推断共用的容量：自报值优先，读不到退回目录常量（CR-156）。</summary>
        public int SlotCapacity => ReportedSlotCount ?? HidppCatalog.MaxSlots(Info.ProductId);

        /// <summary>通知里出现但还没认过的槽位。**只能登记、不能就地发现**——发现要发请求，
        /// 而通知回调就在等包循环里，就地发会把调用栈递归打穿（issue #55）。由监听线程下一拍处理。</summary>
        public readonly ConcurrentDictionary<byte, byte> PendingDiscover = new();

        public Action<byte, byte[]>? NotifyHandler;
        public CancellationTokenSource? ListenCts;
        public Task? ListenTask;
    }

    public new async Task<IReadOnlyList<DeviceStatus>> AttachAsync(
        IReadOnlyList<HidDeviceInfo> availableDevices, DeviceClaimRegistry claims, bool reconcile = true)
    {
        var centurion = await base.AttachAsync(availableDevices, claims, reconcile).ConfigureAwait(false);
        var legacy = await Task.Run(() => AttachCore(availableDevices, claims)).ConfigureAwait(false);
        return centurion.Concat(legacy).ToArray();
    }

    private IReadOnlyList<DeviceStatus> AttachCore(
        IReadOnlyList<HidDeviceInfo> availableDevices, DeviceClaimRegistry claims)
    {
        _claims = claims;
        var claimed = new List<DeviceStatus>();

        var routes = HidppDiscovery.Plan(availableDevices
            .Where(d => IsHidppInterface(d) && !IsCenturionCandidate(d)).ToArray()).ToArray();
        var blocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, existing) in _sessions)
        {
            var route = routes.FirstOrDefault(r => r.Primary.DevicePath == path);
            if (route.Primary == null && !availableDevices.Any(d => d.DevicePath == path)) continue;
            bool quarantined = existing.Io?.Handle.IsQuarantined == true;
            if (!quarantined && SameChannel(existing.Info, route.Primary)
                && SameChannel(existing.Alternate, route.Alternate)) continue;
            if (!_sessions.TryRemove(path, out var stale)) continue;
            ReleaseSession(stale, claims, claimed);
            if (quarantined)
            {
                blocked.Add(path);
                if (stale.Alternate != null) blocked.Add(stale.Alternate.DevicePath);
            }
        }

        foreach (var (info, alternate) in routes)
        {
            if (!WritesEnabled || WritesRevoked) break;
            if (blocked.Contains(info.DevicePath) || HidDeviceHandle.IsWritePending(info.DevicePath)
                || (alternate != null && (blocked.Contains(alternate.DevicePath)
                    || HidDeviceHandle.IsWritePending(alternate.DevicePath)))) continue;
            if (!_sessions.TryGetValue(info.DevicePath, out var session))
            {
                var lease = new ClaimOwner(Name, Name, Guid.NewGuid().ToString("N"));
                if (!claims.TryClaim(info.DevicePath, lease)) continue;
                if (alternate != null && !claims.TryClaim(alternate.DevicePath, lease))
                {
                    claims.Release(info.DevicePath, lease);
                    continue;
                }
                string key = PluginUtils.StableDeviceHash(info.DevicePath);
                if ((alternate != null || HidppCatalog.ReadsUnitId(info.ProductId))
                    && _sessions.Values.Any(other => other.DeviceKey == key))
                    key = PluginUtils.StableHash(info.DevicePath);
                session = new ReceiverSession
                {
                    Info = info, Alternate = alternate, Claim = lease, DeviceKey = key,
                    DirectDevice = HidppCatalog.FindDirect(info.ProductId) != null
                };
                _sessions[info.DevicePath] = session;
            }

            session.Info = info;
            session.Alternate = alternate;

            if (session.Io == null && CanRetryOpen(session))
            {
                try
                {
                    session.Io = new HidppIO(session.Channel.Open());
                    session.OpenFailed = false;
                    var currentIo = session.Io;
                    session.Io.WritesAllowed = () => !WritesRevoked && WritesEnabled &&
                        ReferenceEquals(session.Io, currentIo) &&
                        claims.IsClaimedBy(currentIo.Handle.Info.DevicePath, session.Claim);
                    // 新句柄 = 新会话：自报槽位可能来自另一个固件/接口，重新探一次
                    session.SlotCountProbed = false;
                    session.ReportedSlotCount = null;
                    session.ReceiverInfoUnavailable = false;
                    Log.Info($"罗技 HID++ 接口打开: {session.Channel} report=0x{session.Io.ReportId:X2}");
                }
                catch (UnauthorizedAccessException ex)
                {
                    MarkOpenFailed(session);
                    Log.Warn($"罗技接口受保护无法访问: {session.Channel.DevicePath} ({ex.Message})");
                }
                catch (Exception ex)
                {
                    MarkOpenFailed(session);
                    Log.Error("罗技接口打开失败", ex);
                }
            }

            if (session.Io != null)
            {
                // 空接收器也要听通知，否则只能靠每分钟空槽超时发现设备。
                DiscoverDevices(session);
                EnsureListening(session);
                if (!session.Devices.IsEmpty)
                    claimed.AddRange(session.Devices.Values.Select(d => d.Status));
            }
        }

        // 已拔出的接收器（与 ReconcileRemovals 同一套动作，别再各写一遍）
        claimed.AddRange(ReconcileLegacyRemovals(availableDevices));
        return claimed;
    }

    internal override bool AllowsRequest(HidDeviceInfo info, ActiveOperation operation, HidRequest r)
        => r.IsOutput(CenturionCodec.BuildBatteryRequest());

    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => operation == ActiveOperation.BatteryRead && IsCandidate(info);

    protected override bool IsCandidate(HidDeviceInfo info) => IsCenturionCandidate(info);

    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
    {
        if (!TryReadCenturionBattery(handle, "probe", out var percent, out var charging)) return null;
        return ("Logitech Centurion", percent, charging);
    }

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
    {
        if (!CanWrite(dev)) return null;
        if (!TryReadCenturionBattery(dev.Handle, "poll", out var percent, out var charging))
        {
            ReportPollFailure(dev);
            return null;
        }
        ReportPollAnswered(dev);
        return (percent, charging);
    }

    protected override DeviceKind ResolveKind(string protocol)
        => protocol == "Logitech Centurion" ? DeviceKind.Headset : base.ResolveKind(protocol);

    protected override string BuildDisplayName(HidDeviceInfo info)
        => string.IsNullOrWhiteSpace(info.Product) ? "Logitech PRO X 2 LIGHTSPEED" : info.Product;

    private bool TryReadCenturionBattery(HidDeviceHandle handle, string purpose, out int percent, out ChargingState charging)
    {
        percent = 0;
        charging = ChargingState.Unknown;
        if (!WritesEnabled) return false;

        var started = System.Diagnostics.Stopwatch.StartNew();
        var request = CenturionCodec.BuildBatteryRequest();
        if (!handle.WriteOutput(request, TimeSpan.FromMilliseconds(500), ActiveOperation.BatteryRead))
        {
            Log.Warn($"Logitech Centurion 电量查询无响应 purpose={purpose} stage=write elapsedMs={started.ElapsedMilliseconds}");
            return false;
        }
        for (int i = 0; i < 4; i++)
        {
            var remaining = TimeSpan.FromMilliseconds(6500) - started.Elapsed;
            if (remaining <= TimeSpan.Zero || !handle.IsOperationAllowed(ActiveOperation.BatteryRead)) break;
            var slice = TimeSpan.FromMilliseconds(1500);
            var response = handle.ReadInput(remaining < slice ? remaining : slice);
            if (CenturionCodec.TryParseBatteryResponse(response, out percent, out charging))
            {
                Log.Info($"Logitech Centurion 电量查询 purpose={purpose} percent={percent} charging={charging} elapsedMs={started.ElapsedMilliseconds}");
                return true;
            }
        }
        Log.Warn($"Logitech Centurion 电量查询无响应 purpose={purpose} stage=read-timeout elapsedMs={started.ElapsedMilliseconds}");
        return false;
    }

    private static bool SameChannel(HidDeviceInfo? previous, HidDeviceInfo? current)
        => previous == null || current == null ? previous == current
            : previous.DevicePath == current.DevicePath && previous.OutputReportId == current.OutputReportId
              && previous.SerialNumber == current.SerialNumber && SameEnumerationIdentity(previous, current);

    private void ReleaseSession(ReceiverSession session, DeviceClaimRegistry? claims, List<DeviceStatus>? gone)
    {
        session.Io?.Handle.RevokeAuthorization();
        StopListening(session);
        session.Io?.Dispose();
        claims?.Release(session.Info.DevicePath, session.Claim);
        if (session.Alternate != null) claims?.Release(session.Alternate.DevicePath, session.Claim);
        if (gone == null) return;
        foreach (var dev in session.Devices.Values)
        {
            dev.Status.IsOnline = false;
            gone.Add(dev.Status);
        }
    }

    public new IReadOnlyList<DeviceStatus> ReconcileRemovals(IReadOnlyList<HidDeviceInfo> availableDevices)
        => base.ReconcileRemovals(availableDevices).Concat(ReconcileLegacyRemovals(availableDevices)).ToArray();

    private IReadOnlyList<DeviceStatus> ReconcileLegacyRemovals(IReadOnlyList<HidDeviceInfo> availableDevices)
    {
        if (availableDevices.Count == 0) return Array.Empty<DeviceStatus>();
        var gone = new List<DeviceStatus>();
        foreach (var path in _sessions.Keys)
        {
            if (!_sessions.TryGetValue(path, out var current)) continue;
            if (availableDevices.Any(d => d.DevicePath == path)
                && (current.Alternate == null || availableDevices.Any(d => d.DevicePath == current.Alternate.DevicePath)))
                continue;
            if (!_sessions.TryRemove(path, out var session)) continue;
            ReleaseSession(session, _claims, gone);
            Log.Info($"罗技接口已移除: {path}");
        }
        return gone;
    }

    /// <summary>
    /// 读接收器自报的配对槽位容量（HID++ 1.0 长寄存器 0xB5 子寄存器 0x03，参数区 [6]）。
    /// 目录 `maxSlots` 是静态表、可能过时；自报值是这颗固件的事实，所以优先采用（Solaar / OpenLogi 同判据）。
    /// 读不到就留 null，由目录兜底——不能因为读失败就少扫槽位。
    /// 只对**目录登记过的接收器 PID** 探：设备本体 PID 不在接收器表里，对 0xFF 读 0xB5 只会白等一个超时。
    /// 局限：短报文句柄（`PreferShort` 的 Unifying / Nano，`_longMessage == false`）凑不出 9 字节响应，
    /// 这两族实际仍以目录值为准；要改得换到长同伴接口上发，代价大于收益（目录对这两族的登记本来就是对的）。
    /// </summary>
    private static void ProbeSlotCount(ReceiverSession session)
    {
        if (session.SlotCountProbed) return;
        session.SlotCountProbed = true;

        if (session.DirectDevice || session.Io is not { } io) return;
        if (HidppCatalog.FindReceiver(session.Info.ProductId) == null) return;
        // 本会话已确认这颗接收器不实现 0xB5（下面超时那次记的），别再为另一个子寄存器白等 800ms
        if (session.ReceiverInfoUnavailable) return;

        Span<byte> args = stackalloc byte[1] { HidppCodec.ReceiverInfoSubRegister };
        var resp = io.Request(0xFF, 0x83B5, args, ActiveOperation.IdentityQuery, patchSw: false, // protocol-data-exception: HID++ receiver register flow
            timeout: TimeSpan.FromMilliseconds(800));

        if (resp != null && HidppCodec.TryParseReceiverSlotCount(resp, out var slots))
        {
            session.ReportedSlotCount = slots;
            Log.Info($"罗技接收器自报配对槽位={slots}（目录={HidppCatalog.MaxSlots(session.Info.ProductId)}）" +
                     $" pid=0x{session.Info.ProductId:X4}");
            return;
        }

        // 失败是正常分支（部分接收器不实现 0xB5/0x03，Solaar 也把 C534 单列）：只留 Debug，别刷 Info。
        // 没回包才记"不支持"：回包但解析不出说明这颗接收器答了，只是布局不同，不能连累别的子寄存器。
        if (resp == null) session.ReceiverInfoUnavailable = true;
        Log.Debug($"罗技接收器配对槽位读取失败，退回目录值 pid=0x{session.Info.ProductId:X4} " +
                  $"resp={(resp == null ? "null" : Convert.ToHexString(resp))}");
    }

    private void DiscoverDevices(ReceiverSession session)
    {
        var io = session.Io!;
        bool initial = !session.InitialScanDone;
        int probesThisPass = 0;

        // 永久移除的设备：不再 ping 它的槽位，已跟踪的也一并丢掉
        foreach (var idx in session.Devices.Keys.Where(k => IsSlotBlocked(session, k)).ToList())
        {
            session.Devices.TryRemove(idx, out _);
            Log.Info($"罗技设备已永久移除，停止轮询 devIdx={idx}");
        }

        if (!session.DirectDevice)
        {
            // 先问容量再扫槽：目录把某些族登记成 1~2 槽，若真实接收器有更多槽位，靠目录就永远扫不到
            ProbeSlotCount(session);
            int maxSlots = session.SlotCapacity;
            for (byte idx = 1; idx <= maxSlots; idx++)
            {
                if (session.Devices.ContainsKey(idx)) continue;
                if (IsSlotBlocked(session, idx)) continue;

                if (!initial)
                {
                    if (session.EmptySlotUntil.TryGetValue(idx, out var until) &&
                        DateTimeOffset.Now < until)
                        continue;
                    // 冷却期满后每轮最多补探 1 个，单轮闸门占用封顶为一次超时。
                    if (probesThisPass >= 1) continue;
                }

                var t = !session.Devices.IsEmpty ? FastSlotTimeout : DiscoverTimeout;
                if (Ping(io, idx, out var major, t))
                {
                    session.EmptySlotUntil.TryRemove(idx, out _);
                    AddDevice(session, idx, major);
                }
                else
                {
                    session.EmptySlotUntil[idx] = DateTimeOffset.Now + EmptySlotCooldown;
                    if (!initial) probesThisPass++;
                }
            }
        }

        if (session.Devices.IsEmpty && HidppCatalog.FindReceiver(session.Info.ProductId) == null)
        {
            bool allowDirect = initial
                || !session.EmptySlotUntil.TryGetValue(0xFF, out var until)
                || DateTimeOffset.Now >= until;
            if (allowDirect && (initial || probesThisPass < 1) && !IsSlotBlocked(session, 0xFF))
            {
                if (Ping(io, 0xFF, out var major, DiscoverTimeout))
                {
                    session.EmptySlotUntil.TryRemove(0xFF, out _);
                    session.DirectDevice = true;
                    AddDevice(session, 0xFF, major);
                }
                else
                {
                    session.EmptySlotUntil[0xFF] = DateTimeOffset.Now + EmptySlotCooldown;
                }
            }
        }

        // 刚插上的接收器可能整轮都不应答（实测 2026-10-21：接口打开后 12 秒内 7 次 ping 全超时）。
        // 这时不能按"空槽 5 分钟"缓存——那会让设备 5 分钟内不再被探；也不能复用这个句柄，
        // 早开出来的句柄可能根本不通。丢掉句柄、清掉冷却，下一轮重开重扫。
        // 连续 5 次都不应答才认命（可能是真的空接收器），避免无限重开。
        if (initial && session.Devices.IsEmpty && session.NotReadyScans < 5)
        {
            session.NotReadyScans++;
            session.UseAlternate = HidppDiscovery.NextUsesLong(session.Alternate != null,
                session.UseAlternate, session.TriedAlternate, session.SlotCapacity, io.SilentProbes,
                !WritesRevoked && WritesEnabled && !io.Handle.IsQuarantined && !io.Handle.HasInflightWrite);
            session.TriedAlternate |= session.UseAlternate;
            if (session.UseAlternate)
                Log.Info("罗技短接口所有槽位均超时，下轮仅尝试同一接收器的长接口");
            // 必须先停监听再关句柄：否则 ListenTask 在已 Dispose 的句柄上空转（CR-75 同款），
            // 而且 ListenTask 非 null 会让 EnsureListening 之后永远不再启动——新句柄再也没有被动通知。
            StopListening(session);
            session.Io?.Dispose();
            session.Io = null;
            session.PendingDiscover.Clear();
            session.EmptySlotUntil.Clear();
            Log.Info($"罗技接收器整轮无应答（第 {session.NotReadyScans} 次），丢弃句柄稍后重开");
            return;   // InitialScanDone 保持 false，下一轮仍做全扫
        }

        session.InitialScanDone = true;
    }

    /// <summary>通知里出现未知槽位时补发现（不受空槽负缓存限制）。</summary>
    private void TryDiscoverSlot(ReceiverSession session, byte idx)
    {
        if (session.Io == null || session.DirectDevice) return;
        if (idx is 0 or 0xFF) return;
        if (session.Devices.ContainsKey(idx)) return;
        // 通知路径可能早于首轮扫描：容量还没探过就在这里补一次，否则 AddDevice 会拿不到自报值
        ProbeSlotCount(session);
        int maxSlots = session.SlotCapacity;
        if (idx > maxSlots) return;
        if (IsSlotBlocked(session, idx)) return;
        // 空槽冷却对**所有**调用方都生效：曾经在这里先 Remove 再 Ping，等于通知路径完全绕过冷却，
        // 每来一条通知就重探一次（issue #55 的放大器之一）。
        if (session.EmptySlotUntil.TryGetValue(idx, out var until) && DateTimeOffset.Now < until) return;

        if (Ping(session.Io, idx, out var major, FastSlotTimeout))
        {
            session.EmptySlotUntil.TryRemove(idx, out _);
            AddDevice(session, idx, major);
        }
        else
        {
            session.EmptySlotUntil[idx] = DateTimeOffset.Now + EmptySlotCooldown;
        }
    }

    /// <summary>处理通知登记下来的待发现槽位：一拍只探一个，避免把监听线程长时间占住。</summary>
    private void DrainPendingDiscover(ReceiverSession session)
    {
        if (session.PendingDiscover.IsEmpty) return;
        foreach (var idx in session.PendingDiscover.Keys)
        {
            if (!session.PendingDiscover.TryRemove(idx, out _)) continue;
            try
            {
                TryDiscoverSlot(session, idx);
            }
            catch (Exception ex)
            {
                Log.Warn($"罗技补发现槽位异常 devIdx={idx}: {ex.Message}");
            }
            return;
        }
    }

    /// <summary>切换报文通道不换槽位 ID，避免绕过黑名单或分裂历史。</summary>
    private static string SlotId(ReceiverSession session, byte idx)
        => $"logitech:{session.DeviceKey}:{idx}";

    private static bool IsSlotBlocked(ReceiverSession session, byte idx)
    {
        if (DeviceBlocklist.IsBlocked(SlotId(session, idx))) return true;
        // 同型号多接收器分配了独立键，原路径及备用集合上的屏蔽仍需有效。
        string primary = PluginUtils.StableDeviceHash(session.Info.DevicePath);
        if (primary != session.DeviceKey && DeviceBlocklist.IsBlocked($"logitech:{primary}:{idx}")) return true;
        return session.Alternate is { } alternate &&
            DeviceBlocklist.IsBlocked($"logitech:{PluginUtils.StableDeviceHash(alternate.DevicePath)}:{idx}");
    }

    private void AddDevice(ReceiverSession session, byte idx, byte protocolMajor)
    {
        if (IsSlotBlocked(session, idx)) return;

        var io = session.Io!;
        // 0x0005 的下标因固件而异，两个调用（名字 / 类型）共用一次 GetFeature
        byte nameIdx = ResolveFeature(io, idx, 0x0005, ActiveOperation.IdentityQuery); // protocol-data-exception: HID++ device identity flow
        string name = ReadDeviceName(io, idx, nameIdx) ?? $"罗技设备 {idx}";
        ushort? wpid = null;
        DeviceKind pairedKind = DeviceKind.Unknown;
        if (!session.DirectDevice)
            TryReadPairingInfo(session, io, idx, out wpid, out pairedKind);

        // 类型优先级：0x0005 营销类型（权威）> 配对寄存器 > 按名字猜
        var kind = ReadDeviceKind(io, idx, nameIdx);
        if (kind == DeviceKind.Unknown) kind = pairedKind;
        if (kind == DeviceKind.Unknown) kind = DeviceKindGuesser.Guess(name);

        // 身份与连接共用同一份目录记录：两次查同一 PID 没有意义，也可能在目录重载时出现两套证据
        var receiver = HidppCatalog.FindReceiver(session.Info.ProductId);
        var status = new DeviceStatus
        {
            Id = SlotId(session, idx),
            Link = protocolMajor >= 2 ? ReadDisplayLink(io, idx, session.Info.ProductId) : null,
            SessionId = io.Handle.SessionId,
            Name = name,
            Source = DeviceSource.Hid24G,
            Kind = kind,
            Protocol = protocolMajor >= 2 ? "Logitech HID++ 2.0" : "Logitech HID++ 1.0",
            // 认领到的是接收器接口（直连时才是本体）；两种都只表达"被认领接口"的身份
            Usb = new UsbIdentity(session.Info.VendorId, session.Info.ProductId,
                string.IsNullOrEmpty(session.Info.SerialNumber) ? null : session.Info.SerialNumber),
            Receiver = LogitechReceiverIdentityPolicy.For(session.DirectDevice, receiver),
            Connection = LogitechConnectionPolicy.For(
                session.DirectDevice, receiver, idx, DateTimeOffset.Now, session.ReportedSlotCount),
        };
        var entry = new DevEntry
        {
            Status = status,
            ProtocolMajor = protocolMajor,
            WirelessPid = wpid,
        };
        // 预解析电量 feature，后台通知才能按 feature 匹配（不必等下一轮 Poll）；解析不出来的留 null，
        // 轮询会再试、连续 3 次才认定不支持（CR-165）。仍按级联只探到第一个可用特征，省掉必然无用的 GetFeature。
        if (protocolMajor >= 2)
        {
            if (entry.UnifiedBattery.Resolve(io, idx, 0x1004) == 0 &&
                entry.BatteryStatus.Resolve(io, idx, 0x1000) == 0 &&
                entry.BatteryVoltage.Resolve(io, idx, HidppCodec.FeatureBatteryVoltage) == 0)
                entry.AdcMeasurement.Resolve(io, idx, HidppCodec.FeatureAdcMeasurement);
        }
        session.Devices[idx] = entry;
        Log.Info($"发现罗技设备 devIdx={idx} proto={protocolMajor} kind={kind} wpid={(wpid is { } w ? w.ToString("X4") : "-")} name={name} conn={status.Connection.Value?.ToString() ?? "Unknown"}/{status.Connection.Source}");
    }

    private static DisplayLink? ReadDisplayLink(HidppIO io, byte idx, ushort pid)
    {
        if (!io.IsLongMessage || !HidppCatalog.ReadsUnitId(pid)) return null;
        byte feature = ResolveFeature(io, idx, HidppCodec.DeviceInformation, ActiveOperation.IdentityQuery, DiscoverTimeout);
        if (feature == 0) return null;
        var reply = io.Request(idx, HidppCodec.FeatureFunc(feature, 0), ReadOnlySpan<byte>.Empty,
            ActiveOperation.IdentityQuery, timeout: DiscoverTimeout);
        return HidppCodec.ParseDisplayLink(pid, reply);
    }

    /// <summary>后台只读泵：零写入，收 Unified Battery 插拔电自发通知（与 Logi Battery Dashboard 同源）。</summary>
    private void EnsureListening(ReceiverSession session)
    {
        if (session.Io == null || session.ListenTask != null) return;

        var io = session.Io;
        session.NotifyHandler = (devIdx, data) =>
        {
            if (ReferenceEquals(session.Io, io) && !io.Handle.IsDisposed)
                OnHidppNotification(session, devIdx, data);
        };
        io.NotificationReceived += session.NotifyHandler;
        session.ListenCts = new CancellationTokenSource();
        var cts = session.ListenCts;
        session.ListenTask = Task.Run(() =>
        {
            Log.Info("罗技 HID++ 通知监听已启动（被动，零写入）");
            int fastNull = 0;
            while (!cts.IsCancellationRequested)
            {
                var started = Environment.TickCount64;
                try
                {
                    io.PumpNotifications(TimeSpan.FromMilliseconds(500));
                    // 通知回调只登记待发现槽位，真正的补发现在这里做（此时不在任何等包循环里）。
                    if (!cts.IsCancellationRequested && ReferenceEquals(session.Io, io))
                        DrainPendingDiscover(session);
                }
                catch (Exception ex)
                {
                    if (!cts.IsCancellationRequested)
                        Log.Warn($"罗技通知监听异常: {ex.Message}");
                }

                // 正常静音会等满 500ms；连续几次几十毫秒返回说明句柄已失效（ReadInput 立即 null），
                // 不退避的话这个 while 会变成每秒几万次空转、烧满一个核（CR-75/76）。
                fastNull = Environment.TickCount64 - started < 100 ? fastNull + 1 : 0;
                if (fastNull >= 3) Thread.Sleep(200);
            }
        }, cts.Token);
    }

    private void StopListening(ReceiverSession session)
    {
        try { session.ListenCts?.Cancel(); } catch { /* ignore */ }
        if (session.Io != null && session.NotifyHandler != null)
            session.Io.NotificationReceived -= session.NotifyHandler;
        session.NotifyHandler = null;
        try { session.ListenTask?.Wait(TimeSpan.FromSeconds(1)); } catch { /* ignore */ }
        session.ListenCts?.Dispose();
        session.ListenCts = null;
        session.ListenTask = null;
    }

    private void OnHidppNotification(ReceiverSession session, byte devIdx, byte[] data)
    {
        if (data.Length < 5 || (session.DirectDevice && devIdx != 0xFF)) return;

        if (!session.Devices.TryGetValue(devIdx, out var dev))
        {
            // 未认过的槽位：只登记，绝不在这里发请求（见 ReceiverSession.PendingDiscover）。
            session.PendingDiscover.TryAdd(devIdx, 0);
            return;
        }

        byte feature = data[0];
        bool batteryFeature =
            (dev.UnifiedBattery.Index is { } u && feature == u) ||
            (dev.BatteryStatus.Index is { } b && feature == b) ||
            (dev.BatteryVoltage.Index is { } v && feature == v) ||
            (dev.AdcMeasurement.Index is { } a && feature == a);
        if (!batteryFeature) return;

        if (dev.BatteryVoltage.Index is { } voltIdx && feature == voltIdx)
        {
            var curve = HidppCatalog.CurveFor(dev.WirelessPid, adcFeature: false);
            if (!HidppCodec.TryParseBatteryVoltage(data, curve, out var pctV, out var chgV, out _))
                return;
            PushIfChanged(dev, pctV, chgV);
            return;
        }

        if (dev.AdcMeasurement.Index is { } adcIdx && feature == adcIdx)
        {
            var curve = HidppCatalog.CurveFor(dev.WirelessPid, adcFeature: true);
            if (!HidppCodec.TryParseAdcMeasurement(data, curve, out var pctA, out var chgA, out _))
                return;
            PushIfChanged(dev, pctA, chgA);
            return;
        }

        // 0x1004 与 0x1000 的充电状态码是两套枚举，按命中的 feature 选解码器
        bool unified = dev.UnifiedBattery.Index is { } unifiedIdx && feature == unifiedIdx;
        bool parsed = unified
            ? HidppCodec.TryParseUnifiedBattery(data, out var pct, out var chg)
            : HidppCodec.TryParseBatteryStatus(data, out pct, out chg);
        if (!parsed) return;
        PushIfChanged(dev, pct, chg);
    }

    private void PushIfChanged(DevEntry dev, int pct, ChargingState chg)
    {
        bool changed = dev.Status.BatteryPercent != pct
                    || dev.Status.Charging != chg
                    || !dev.Status.IsOnline;
        ApplyBattery(dev.Status, pct, chg);
        if (changed)
            RaiseStatusPushed(dev.Status);
    }

    public new IReadOnlyList<DeviceStatus> Poll()
    {
        var updated = base.Poll().ToList();
        if (!WritesEnabled) return updated;

        foreach (var session in _sessions.Values)
        {
            if (session.Io == null) continue;

            // 发现只在 Attach 与监听线程的补发现里做；此处再扫会把空接收器的超时翻倍
            foreach (var (idx, dev) in session.Devices)
            {
                try
                {
                    // 熔断停写：退避期满前不再查询，期满放行一轮（递增退避口径见 Plugins/WriteBackoff.cs）
                    if (dev.WritesDisabled)
                    {
                        if (!WriteBackoff.IsExpired(dev.BreakerTrips, dev.WritesDisabledAt, DateTimeOffset.Now)) continue;
                        dev.WritesDisabled = false;
                        Log.Info($"罗技 {dev.Status.DisplayName} 停写退避期满（{WriteBackoff.For(dev.BreakerTrips).TotalSeconds:0} 秒），恢复查询");
                    }

                    if (RefreshBattery(session, idx, dev))
                    {
                        updated.Add(dev.Status);
                        dev.ConsecutiveFailures = 0;
                        dev.BreakerTrips = 0;
                        RefreshPointer(session, idx, dev);
                    }
                    else
                    {
                        dev.ConsecutiveFailures++;
                        if (dev.ConsecutiveFailures >= MaxConsecutiveFailures)
                        {
                            dev.WritesDisabled = true;
                            dev.WritesDisabledAt = DateTimeOffset.Now;
                            dev.BreakerTrips++;
                            Log.Warn($"罗技 {dev.Status.DisplayName} 连续 {MaxConsecutiveFailures} 次查询失败，熔断停写（第 {dev.BreakerTrips} 次，退避 {WriteBackoff.For(dev.BreakerTrips).TotalSeconds:0} 秒）");
                            if (dev.Status.IsOnline)
                            {
                                dev.Status.IsOnline = false;
                                updated.Add(dev.Status);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.Error($"罗技电量轮询异常 devIdx={idx}", ex);
                }
            }
        }
        return updated;
    }

    private bool RefreshBattery(ReceiverSession session, byte idx, DevEntry dev)
    {
        var io = session.Io!;
        var status = dev.Status;

        if (dev.ProtocolMajor >= 2)
        {
            // 1) Unified Battery 0x1004：只有 func 1 = GetStatus 是电量；
            //    func 0 是 GetCapabilities，当电量读会把档位数报成百分比（真机 15% 事故）
            var unifiedIdx = dev.UnifiedBattery.Resolve(io, idx, 0x1004);
            if (unifiedIdx != 0)
            {
                var resp = io.Request(idx, HidppCodec.FeatureFunc(unifiedIdx, 1),
                    ReadOnlySpan<byte>.Empty, ActiveOperation.BatteryRead);
                if (resp != null && HidppCodec.TryParseUnifiedBattery(resp, out var pct, out var chg))
                {
                    ApplyBattery(status, pct, chg);
                    return true;
                }
            }

            // 2) Battery Status 0x1000（状态码枚举与 0x1004 不同）
            var statusIdx = dev.BatteryStatus.Resolve(io, idx, 0x1000);
            if (statusIdx != 0)
            {
                var resp = io.Request(idx, HidppCodec.FeatureFunc(statusIdx, 0),
                    ReadOnlySpan<byte>.Empty, ActiveOperation.BatteryRead);
                if (resp != null && HidppCodec.TryParseBatteryStatus(resp, out var pct, out var chg))
                {
                    ApplyBattery(status, pct, chg);
                    return true;
                }
            }

            // 3) Battery Voltage 0x1001（G 系等只有毫伏、没有百分比特征）
            var voltIdx = dev.BatteryVoltage.Resolve(io, idx, HidppCodec.FeatureBatteryVoltage);
            if (voltIdx != 0)
            {
                var resp = io.Request(idx, HidppCodec.FeatureFunc(voltIdx, 0),
                    ReadOnlySpan<byte>.Empty, ActiveOperation.BatteryRead);
                var curve = HidppCatalog.CurveFor(dev.WirelessPid, adcFeature: false);
                if (resp != null &&
                    HidppCodec.TryParseBatteryVoltage(resp, curve, out var pct, out var chg, out _))
                {
                    ApplyBattery(status, pct, chg);
                    return true;
                }
            }

            // 4) ADC Measurement 0x1F20
            var adcIdx = dev.AdcMeasurement.Resolve(io, idx, HidppCodec.FeatureAdcMeasurement);
            if (adcIdx != 0)
            {
                var resp = io.Request(idx, HidppCodec.FeatureFunc(adcIdx, 0),
                    ReadOnlySpan<byte>.Empty, ActiveOperation.BatteryRead);
                var curve = HidppCatalog.CurveFor(dev.WirelessPid, adcFeature: true);
                if (resp != null &&
                    HidppCodec.TryParseAdcMeasurement(resp, curve, out var pct, out var chg, out _))
                {
                    ApplyBattery(status, pct, chg);
                    return true;
                }
            }
        }

        // 5) HID++ 1.0 寄存器（偏移已按参数区 resp[2..] 对齐，保持不动）
        int? register = dev.RegisterBattery;
        foreach (int reg in new[] { 0x07, 0x0D })
        {
            if (register.HasValue && register.Value != reg) continue;
            var resp = io.Request(idx, (ushort)(0x8100 | reg), ReadOnlySpan<byte>.Empty,
                ActiveOperation.BatteryRead,
                patchSw: false);
            if (resp != null && resp.Length >= 3)
            {
                dev.RegisterBattery = reg;
                if (reg == 0x07)
                {
                    int percent = resp[2];
                    if (percent is > 0 and <= 100)
                    {
                        var state = (resp.Length >= 5 ? resp[4] : (byte)0) switch
                        {
                            0x30 => ChargingState.Discharging,
                            0x50 => ChargingState.Charging,
                            0x90 => ChargingState.Full,
                            _ => ChargingState.Unknown,
                        };
                        ApplyBattery(status, percent, state);
                        return true;
                    }
                }
                else // 0x0D：只有档位
                {
                    var (percent, state) = MapTierBattery(resp[2], resp.Length >= 4 ? resp[3] : (byte)0);
                    ApplyBattery(status, percent, state);
                    return true;
                }
            }
            if (!register.HasValue) break; // 第一次只试 0x07
        }

        return false;
    }

    /// <summary>低频读 DPI / 回报率。只读、失败不影响在线判定；不支持的 feature 记 0 后不再重探。</summary>
    private void RefreshPointer(ReceiverSession session, byte idx, DevEntry dev)
    {
        if (dev.ProtocolMajor < 2) return;
        var now = DateTimeOffset.Now;
        if (now < dev.NextPointerAt) return;
        dev.NextPointerAt = now + PointerRefreshInterval;

        var io = session.Io!;
        var patch = new PointerTelemetry();

        if (TryReadDpi(io, idx, dev, out int dpi))
            patch = patch with { DpiX = TelemetryValue<int>.Reported(dpi, now) };

        if (TryReadReportRate(io, idx, dev, out int hertz))
            patch = patch with { ReportRateSettingHz = TelemetryValue<int>.Reported(hertz, now) };

        if (!patch.HasAny) return;

        bool changed = PointerTelemetry.ValueDiffers(dev.Status.Pointer, patch);
        dev.Status.Pointer = PointerTelemetry.Merge(dev.Status.Pointer, patch);
        if (changed)
        {
            Log.Info($"罗技指针遥测更新: {dev.Status.DisplayName} dpi={dev.Status.Pointer.DpiX.Value?.ToString() ?? "-"} rate={dev.Status.Pointer.ReportRateSettingHz.Value?.ToString() ?? "-"}Hz");
            RaiseStatusPushed(dev.Status);
        }
    }

    /// <summary>0x2201 优先（短响应），不支持且接口是长报文时退回 0x2202（func 5，长响应）。</summary>
    private static bool TryReadDpi(HidppIO io, byte idx, DevEntry dev, out int dpi)
    {
        dpi = 0;
        if (!EnsureDpiFeature(io, idx, dev)) return false;

        byte func = dev.DpiExtended ? HidppPointerCodec.FuncGetDpiParameters : HidppPointerCodec.FuncGetSensorDpi;
        var resp = io.Request(idx, HidppCodec.FeatureFunc(dev.DpiIdx.GetValueOrDefault(), func), new byte[] { 0, 0, 0 },
            ActiveOperation.DpiRead, timeout: PointerProbeTimeout);
        if (resp == null) return false;
        return dev.DpiExtended
            ? HidppPointerCodec.TryParseExtendedDpi(resp, out dpi)
            : HidppPointerCodec.TryParseDpi(resp, out dpi);
    }

    /// <summary>0x8060 优先（毫秒），不支持时退回 0x8061（码表下标）。</summary>
    private static bool TryReadReportRate(HidppIO io, byte idx, DevEntry dev, out int hertz)
    {
        hertz = 0;
        if (!EnsureReportRateFeature(io, idx, dev)) return false;

        byte func = dev.ReportRateExtended
            ? HidppPointerCodec.FuncGetExtendedReportRate
            : HidppPointerCodec.FuncGetReportRate;
        var resp = io.Request(idx, HidppCodec.FeatureFunc(dev.ReportRateIdx.GetValueOrDefault(), func), new byte[] { 0, 0, 0 },
            ActiveOperation.RateRead, timeout: PointerProbeTimeout);
        if (resp == null) return false;

        if (dev.ReportRateExtended)
            return HidppPointerCodec.TryParseExtendedReportRateHz(resp, out hertz);

        if (!HidppPointerCodec.TryParseReportRateMs(resp, out int ms)) return false;
        hertz = HidppPointerCodec.HertzFromMilliseconds(ms);
        return hertz > 0;
    }

    /// <summary>解析 DPI feature 下标。查不到不永久拉黑：前几次给重试，过了预算才认定不支持（休眠时首次探测会假阴性）。</summary>
    private static bool EnsureDpiFeature(HidppIO io, byte idx, DevEntry dev)
    {
        if (dev.DpiIdx is { } cached && (cached != 0 || dev.DpiProbeMisses >= PointerProbeAttempts))
            return cached != 0;

        byte index = ResolveFeature(
            io, idx, HidppPointerCodec.FeatureAdjustableDpi, ActiveOperation.DpiRead, PointerProbeTimeout);
        bool extended = false;
        if (index == 0 && io.IsLongMessage)
        {
            index = ResolveFeature(
                io, idx, HidppPointerCodec.FeatureExtendedAdjustableDpi, ActiveOperation.DpiRead,
                PointerProbeTimeout);
            extended = index != 0;
        }

        dev.DpiIdx = index;
        dev.DpiExtended = extended;
        dev.DpiProbeMisses = index != 0 ? 0 : dev.DpiProbeMisses + 1;
        return index != 0;
    }

    /// <summary>解析回报率 feature 下标；重试预算与 DPI 相同。</summary>
    private static bool EnsureReportRateFeature(HidppIO io, byte idx, DevEntry dev)
    {
        if (dev.ReportRateIdx is { } cached && (cached != 0 || dev.ReportRateProbeMisses >= PointerProbeAttempts))
            return cached != 0;

        byte index = ResolveFeature(
            io, idx, HidppPointerCodec.FeatureReportRate, ActiveOperation.RateRead, PointerProbeTimeout);
        bool extended = false;
        if (index == 0)
        {
            index = ResolveFeature(
                io, idx, HidppPointerCodec.FeatureExtendedReportRate, ActiveOperation.RateRead,
                PointerProbeTimeout);
            extended = index != 0;
        }

        dev.ReportRateIdx = index;
        dev.ReportRateExtended = extended;
        dev.ReportRateProbeMisses = index != 0 ? 0 : dev.ReportRateProbeMisses + 1;
        return index != 0;
    }

    private static void ApplyBattery(DeviceStatus status, int percent, ChargingState charging)
    {
        bool pctChanged = status.BatteryPercent != percent;
        bool chgChanged = status.Charging != charging;
        status.BatteryPercent = percent;
        status.Charging = charging;
        status.RecordBatterySample();
        if (!status.IsOnline)
        {
            status.IsOnline = true;
            Log.Info($"罗技设备重新上线: {status.DisplayName} {percent}% {charging}");
        }
        else if (pctChanged || chgChanged)
        {
            Log.Info($"罗技电量更新: {status.DisplayName} {percent}% {charging}");
        }
    }

    /// <summary>读接收器配对信息（HID++ 1.0 长寄存器 0xB5）：设备类型 + wireless PID。Unifying 子寄存器 0x20+(n-1)；Bolt 子寄存器 0x50+n。</summary>
    private static bool TryReadPairingInfo(
        ReceiverSession session, HidppIO io, byte deviceIndex,
        out ushort? wirelessPid, out DeviceKind kind)
    {
        wirelessPid = null;
        kind = DeviceKind.Unknown;
        // 0xB5 已确认不通（本会话超时过一次）：配对信息本来也读不到，跳过这次 800ms 空等
        if (session.ReceiverInfoUnavailable) return false;

        var receiverPid = session.Info.ProductId;
        var family = HidppCatalog.Family(receiverPid);
        byte subReg = family == ReceiverFamily.Bolt
            ? (byte)(0x50 + deviceIndex)
            : (byte)(0x20 + deviceIndex - 1);

        Span<byte> args = stackalloc byte[1] { subReg };
        // 0x83B5 = 长寄存器读 RECEIVER_INFO（0x2B5）
        var resp = io.Request(0xFF, 0x83B5, args, ActiveOperation.IdentityQuery, patchSw: false, // protocol-data-exception: HID++ receiver register flow
            timeout: TimeSpan.FromMilliseconds(800));
        if (resp == null)
        {
            session.ReceiverInfoUnavailable = true;
            return false;
        }

        if (family == ReceiverFamily.Bolt)
        {
            if (!HidppCodec.TryParseBoltPairing(resp, out var wpid, out kind))
                return false;
            wirelessPid = wpid == 0 ? null : wpid;
            return true;
        }

        if (HidppCodec.TryParseUnifyingPairing(resp, out var uWpid, out kind))
        {
            wirelessPid = uWpid == 0 ? null : uWpid;
            return true;
        }

        // 未知族：先试 Unifying 布局，再试 Bolt
        if (HidppCodec.TryParseBoltPairing(resp, out var bWpid, out kind))
        {
            wirelessPid = bWpid == 0 ? null : bWpid;
            return true;
        }
        return false;
    }

    /// <summary>Root.GetFeature：查询特性 ID 对应的 feature index，0 = 不支持。</summary>
    private static byte ResolveFeature(
        HidppIO io, byte devIdx, ushort featureId, ActiveOperation operation, TimeSpan? timeout = null)
    {
        Span<byte> args = stackalloc byte[2] { (byte)(featureId >> 8), (byte)featureId };
        var resp = io.Request(devIdx, 0x0000, args, operation, timeout: timeout); // protocol-data-exception: HID++ Root.GetFeature
        return resp != null ? HidppCodec.ParseFeatureIndex(resp) : (byte)0;
    }

    /// <summary>Root.Ping（func 1，带随机标记）。major 取响应 data[2]。</summary>
    private static bool Ping(HidppIO io, byte devIdx, out byte protocolMajor, TimeSpan? timeout = null)
    {
        protocolMajor = 0;
        byte mark = (byte)(Random.Shared.Next(1, 255));
        Span<byte> args = stackalloc byte[3] { 0, 0, mark };
        var resp = io.Request(
            devIdx, 0x0010, args, ActiveOperation.DiscoveryProbe, timeout: timeout); // protocol-data-exception: HID++ Root.Ping
        if (resp != null && resp.Length >= 5 && resp[4] == mark)
        {
            protocolMajor = resp[2];
            return true;
        }
        return false;
    }

    /// <summary>Feature ID 0x0005 = DEVICE NAME/TYPE；<paramref name="nameIdx"/> 由调用方 ResolveFeature 得到（不要写死 0x05）。
    /// func 1 回的是**一块**正文（长报文 16 字符），必须按块拼、别按字符拼（logitech.md §1.2）。</summary>
    private static string? ReadDeviceName(HidppIO io, byte devIdx, byte nameIdx)
    {
        if (nameIdx == 0) return null;

        var header = io.Request(devIdx, HidppCodec.FeatureFunc(nameIdx, 0),
            ReadOnlySpan<byte>.Empty, ActiveOperation.IdentityQuery); // GetCount
        if (!HidppCodec.TryParseDeviceNameLength(header, out int length))
        {
            // 两种失败都只表现为 name=null，留原始回包才能区分 0x8F 错误帧与字符数越界
            Log.Info($"罗技设备名 GetCount 无效 devIdx={devIdx} nameIdx={nameIdx} " +
                     $"resp={(header == null ? "null" : Convert.ToHexString(header))}");
            return null;
        }

        int chunkSize = io.IsLongMessage ? 16 : 3;
        var sb = new StringBuilder(length);
        for (int offset = 0; offset < length; offset += chunkSize)
        {
            int take = Math.Min(chunkSize, length - offset);
            var resp = io.Request(devIdx, HidppCodec.FeatureFunc(nameIdx, 1), new[] { (byte)offset },
                ActiveOperation.IdentityQuery); // GetDeviceName
            if (!HidppCodec.TryParseDeviceNameChunk(resp, take, out var chunk)) return null;
            sb.Append(chunk);
        }

        var name = sb.ToString().Trim();
        // 坏字节（GetCount 回了垃圾值）拼出来的不可见串宁可不要，交给下一级兜底猜类型
        if (name.Length == 0) return null;
        foreach (var ch in name)
            if (ch < ' ' || ch == (char)0x7F) return null;
        return name;
    }

    /// <summary>0x0005 func 2 = getDeviceType，营销类型比配对寄存器准；读不到返回 Unknown 交给下一级兜底。</summary>
    private static DeviceKind ReadDeviceKind(HidppIO io, byte devIdx, byte nameIdx)
    {
        if (nameIdx == 0) return DeviceKind.Unknown;
        var resp = io.Request(devIdx, HidppCodec.FeatureFunc(nameIdx, 2),
            ReadOnlySpan<byte>.Empty, ActiveOperation.IdentityQuery);
        return resp == null || resp.Length < 3 ? DeviceKind.Unknown : HidppCodec.MapDeviceTypeKind(resp[2]);
    }

    private static (int Percent, ChargingState State) MapTierBattery(byte tier, byte chargeStatus)
    {
        var state = (chargeStatus & 0x21) == 0x21 ? ChargingState.Charging
            : (chargeStatus & 0x22) == 0x22 ? ChargingState.Full
            : ChargingState.Discharging;
        return tier switch
        {
            7 => (100, state),
            5 => (60, state),
            3 => (20, state),
            1 => (10, state),
            _ => (0, state),
        };
    }

    protected override bool IsCurrentStatus(DeviceStatus status)
        => base.IsCurrentStatus(status) || _sessions.Values.Any(session =>
            session.Io?.Handle is { IsDisposed: false } handle && handle.SessionId == status.SessionId);

    public override void RevokeWrites()
    {
        base.RevokeWrites();
        foreach (var session in _sessions.Values)
            session.Io?.Handle.RevokeAuthorization();
    }

    public override void Detach()
    {
        int released = _sessions.Count;
        foreach (var session in _sessions.Values)
        {
            ReleaseSession(session, _claims, null);
        }
        _sessions.Clear();
        base.Detach();
        if (released > 0) Log.Info($"罗技 HID++ 插件已卸载，释放 {released} 个接收器会话");
    }
}
