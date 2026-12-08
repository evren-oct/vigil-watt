using System.Collections.Concurrent;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Xiaomi;
using VigilWatt.Core.Utils;
using Windows.Devices.Bluetooth.Rfcomm;
using Windows.Devices.Enumeration;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;

namespace VigilWatt.Core.Ble;

/// <summary>
/// 功 能： 小米/Redmi 耳机数据源：RFCOMM 长连接 + SAFER+ 认证 + 推送接收 + 三路电量。
/// 2026/12/08 19:02:37 home
/// 无 HID 接口，套不进 BatteryPluginBase；协议见 docs/hardware/brands/xiaomi.md。
/// </summary>
public sealed class XiaomiBudsWatcher : IDisposable
{
    /// <summary>小米耳机控制服务（5 Pro 上服务名 xiaoai）。通道号按型号不同，必须让系统从 SDP 解析，不能写死。</summary>
    private static readonly Guid ControlServiceUuid = new("0000fd2d-0000-1000-8000-00805f9b34fb");

    /// <summary>兜底查询节拍：推送不是每次都来（入仓常先断连），5 秒一次只有几十字节。</summary>
    private static readonly TimeSpan IdleQueryInterval = TimeSpan.FromSeconds(5);

    /// <summary>断线重连间隔。</summary>
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(1);

    /// <summary>认证失败后的冷却。被官方 App 占用时每次都会失败，1 秒一撞只会互相抢会话。</summary>
    private static readonly TimeSpan AuthFailedDelay = TimeSpan.FromSeconds(5);

    /// <summary>系统里连服务都找不到（耳机彻底关机）。</summary>
    private static readonly TimeSpan NoServiceDelay = TimeSpan.FromSeconds(5);

    private const int OfflineAfterFailures = 3;

    private readonly ConcurrentDictionary<string, DeviceStatus> _devices = new();

    /// <summary>连续失败计数：仓内 RFCOMM 会周期性断开，单次失败就标离线会让托盘反复闪。</summary>
    private readonly ConcurrentDictionary<string, int> _failures = new();

    /// <summary>
    /// 当前活跃会话。降噪控制必须复用这条已认证的长连接——协议是会话排他的，
    /// 另开一条会被耳机当成第二个客户端，两条互相踢。
    /// </summary>
    private volatile BudsSession? _activeSession;

    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;
    private bool _started;
    private int _disposed;

    public event Action<DeviceStatus>? DeviceUpdated;

    /// <summary>当前降噪模式：0 关闭 / 1 降噪 / 2 通透；未读到为 null。只读解析，不提供切换。</summary>
    public byte? NoiseMode { get; private set; }

    public void Start()
    {
        if (_started) return;
        _started = true;
        _loop = Task.Run(() => LoopAsync(_cts.Token));
        Log.Info("小米耳机监控已启动（长连接 + 推送）");
    }

    /// <summary>外层只负责"维持一条会话"：断了就重连，一直重连到进程退出。</summary>
    private async Task LoopAsync(CancellationToken token)
    {
        // 连续失败就退避：耳机在仓里时根本连不上，1 秒一次只会把日志刷满。
        // 判断"这次算不算成功"看会话撑了多久——能撑过 5 秒说明认证是通的，只是之后断了。
        int backoffSeconds = 1;

        while (!token.IsCancellationRequested)
        {
            DeviceInformation? info = null;
            try
            {
                info = await FindServiceAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Log.Warn($"小米耳机枚举服务失败: {ex.GetType().Name}: {ex.Message}");
            }

            if (info is null)
            {
                MarkAllOfflineIfNeeded();
                await SafeDelayAsync(NoServiceDelay, token).ConfigureAwait(false);
                continue;
            }

            var started = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                await HoldSessionAsync(info, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                // HResult 要带上：WinRT 的 COMException 经常 Message 为空，只有错误码能定位。
                Log.Warn($"小米耳机会话中断: {info.Name} {ex.GetType().Name} 0x{ex.HResult:X8}");
                BumpFailure(IdFor(info), info.Name);
            }

            backoffSeconds = started.Elapsed > TimeSpan.FromSeconds(5)
                ? 1                                    // 之前是通的，立刻重连
                : Math.Min(backoffSeconds * 2, 15);    // 一直连不上，退到 15 秒

            await SafeDelayAsync(TimeSpan.FromSeconds(backoffSeconds), token).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 保持一条已认证会话直到断开。主循环**纯阻塞**等推送、不设读取超时：WinRT 的 LoadAsync
    /// 一旦被 WhenAny 抛弃就成了孤儿操作，下次调用抛「操作标识符不正确」，会话每 20 秒假死（实测）。
    /// </summary>
    private async Task HoldSessionAsync(DeviceInformation info, CancellationToken token)
    {
        var service = await RfcommDeviceService.FromIdAsync(info.Id).AsTask(token).ConfigureAwait(false);
        if (service is null)
        {
            Log.Warn($"小米耳机服务对象为空: {info.Name}");
            return;
        }

        using var socket = new StreamSocket();
        await socket.ConnectAsync(service.ConnectionHostName, service.ConnectionServiceName)
            .AsTask(token).ConfigureAwait(false);

        using var reader = new DataReader(socket.InputStream) { InputStreamOptions = InputStreamOptions.Partial };
        using var writer = new DataWriter(socket.OutputStream);
        var session = new BudsSession(reader, writer);

        if (!await session.AuthenticateAsync(token).ConfigureAwait(false))
        {
            Log.Info($"小米耳机认证未通过: {info.Name}（会话可能被官方 App 或 MiBudsClient 占用）");
            await SafeDelayAsync(AuthFailedDelay, token).ConfigureAwait(false);
            return;
        }

        string id = IdFor(info);
        _failures.TryRemove(id, out _);
        _activeSession = session;
        Log.Info($"小米耳机长连接已建立: {info.Name}");

        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        var keepAlive = Task.Run(() => KeepAliveAsync(session, sessionCts.Token), sessionCts.Token);

        try
        {
            // 认证后立刻要一次当前状态，别等第一个 5 秒。
            await session.SendAsync(XiaomiBudsFrame.TypePhoneRequest, XiaomiBudsFrame.OpGetDeviceInfo,
                new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }, sessionCts.Token).ConfigureAwait(false);
            // 顺便拿一次当前降噪模式：切模式前界面要能显示"现在处于哪一档"。
            await session.SendAsync(XiaomiBudsFrame.TypePhoneRequest, XiaomiBudsFrame.OpGetDeviceRunInfo,
                new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }, sessionCts.Token).ConfigureAwait(false);

            string? reportedName = null;
            while (!sessionCts.IsCancellationRequested)
            {
                var frames = await session.ReadFramesAsync(sessionCts.Token).ConfigureAwait(false);
                if (frames is null)
                {
                    Log.Info($"小米耳机连接被对端关闭: {info.Name}");
                    return;     // 交给外层重连
                }

                foreach (var frame in frames)
                {
                    if (XiaomiBudsCodec.TryReadBattery(frame, out var battery))
                    {
                        reportedName = ReadName(frame) ?? reportedName;
                        Report(info, battery, reportedName ?? info.Name);
                    }

                    byte mode;
                    if (XiaomiBudsCodec.TryReadNoiseMode(frame, out mode) ||
                        XiaomiBudsCodec.TryReadNoiseNotify(frame, out mode))
                        ApplyNoiseMode(mode);

                    await session.AcknowledgeAsync(frame, sessionCts.Token).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _activeSession = null;
            sessionCts.Cancel();
            try { await keepAlive.ConfigureAwait(false); }
            catch (OperationCanceledException) { /* 会话结束即预期 */ }
        }
    }

    /// <summary>记录降噪模式；变化时记一条，便于对着日志确认"点下去到底生效没有"。</summary>
    private void ApplyNoiseMode(byte mode)
    {
        if (NoiseMode == mode) return;
        NoiseMode = mode;
        Log.Info($"小米耳机降噪模式: {DescribeNoise(mode)}");
    }

    /// <summary>模式值 → 人话。未知值原样带出来，别猜成某一档。</summary>
    public static string DescribeNoise(byte mode) => mode switch
    {
        0x00 => "关闭",
        0x01 => "降噪",
        0x02 => "通透",
        _ => $"未知({mode})",
    };

    /// <summary>静默兜底：定期主动问一次。响应由主循环读到，自己不用等。</summary>
    private static async Task KeepAliveAsync(BudsSession session, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(IdleQueryInterval, token).ConfigureAwait(false);
                await session.SendAsync(XiaomiBudsFrame.TypePhoneRequest, XiaomiBudsFrame.OpGetDeviceInfo,
                    new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // 正常收尾
        }
        catch (Exception ex)
        {
            Log.Warn($"小米耳机兜底查询中止: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static string? ReadName(BudsFrame frame)
    {
        if (frame.Opcode != XiaomiBudsFrame.OpGetDeviceInfo) return null;
        foreach (var (tlvId, value) in XiaomiBudsCodec.ParseTlv(frame.Payload))
            if (tlvId == 0x00) return System.Text.Encoding.ASCII.GetString(value).Trim('\0');
        return null;
    }

    private void Report(DeviceInformation info, BudsBattery battery, string? name)
    {
        string id = IdFor(info);
        _failures.TryRemove(id, out _);

        var status = new DeviceStatus
        {
            Id = id,
            Name = string.IsNullOrWhiteSpace(name) ? info.Name : name,
            Source = DeviceSource.BluetoothClassic,
            Kind = DeviceKind.Headset,
            Protocol = "小米 RFCOMM",
            BatteryPercent = battery.Percent,
            Charging = battery.Charging,
            PartLeftPercent = battery.Left,
            PartRightPercent = battery.Right,
            PartCasePercent = battery.Case,
            IsOnline = true,
            // 两项都有真机读数佐证：电量来自 TLV id=0x07，充电位是 bit7（入仓时 0x50 → 0xD0 实测翻转）。
            // 其余能力（DPI / 回报率之类）耳机没有，保持未声明 = Unverified。
            Capabilities = CapabilitySet.Create(new[]
            {
                new KeyValuePair<DeviceCapability, CapabilityState>(
                    DeviceCapability.BatteryRead, CapabilityState.Supported),
                new KeyValuePair<DeviceCapability, CapabilityState>(
                    DeviceCapability.ChargingRead, CapabilityState.Supported),
            }),
        };

        bool wasOffline = _devices.TryGetValue(id, out var previous) && !previous.IsOnline;
        _devices[id] = status;
        if (wasOffline) Log.Info($"小米耳机重新上线: {status.DisplayName}");

        // 三路读数只在变化时记一条：整体百分比在两只耳机之间跳时，光看 80%/90% 分不清是三路里哪个在动。
        Log.InfoOnChange($"xiaomi-parts:{id}",
            $"{battery.Left}|{battery.Right}|{battery.Case}|{battery.Charging}",
            $"小米耳机读数: 左={Text(battery.Left)} 右={Text(battery.Right)} 仓={Text(battery.Case)} → 显示 {battery.Percent}% {battery.Charging}");

        // 每次都推：变化判定在 DeviceManager 里做，这里漏推才会让界面卡住。
        DeviceUpdated?.Invoke(status);
    }

    private static string Text(int? value) => value?.ToString() ?? "未知";

    /// <summary>服务列表里一台都没有 = 耳机彻底关机或取消配对。这是确定性信号，不需要失败计数兜着。</summary>
    private void MarkAllOfflineIfNeeded()
    {
        foreach (var (id, status) in _devices.ToArray())
        {
            if (!status.IsOnline) continue;
            status.IsOnline = false;
            status.LastUpdated = DateTimeOffset.Now;
            _failures.TryRemove(id, out _);
            Log.Info($"小米耳机离开系统: {status.DisplayName}");
            DeviceUpdated?.Invoke(status);
        }
    }

    /// <summary>记一次失败；够 <see cref="OfflineAfterFailures"/> 次才标离线，避免仓内断连造成的闪烁。</summary>
    private void BumpFailure(string id, string name)
    {
        int count = _failures.AddOrUpdate(id, 1, (_, old) => old + 1);
        if (count < OfflineAfterFailures)
        {
            Log.Info($"小米耳机本轮未读到（第 {count} 次）: {name}");
            return;
        }

        if (_devices.TryGetValue(id, out var status) && status.IsOnline)
        {
            status.IsOnline = false;
            status.LastUpdated = DateTimeOffset.Now;
            Log.Info($"小米耳机离线: {status.DisplayName}");
            DeviceUpdated?.Invoke(status);
        }
    }

    private static async Task<DeviceInformation?> FindServiceAsync(CancellationToken token)
    {
        var selector = RfcommDeviceService.GetDeviceSelector(RfcommServiceId.FromUuid(ControlServiceUuid));
        var found = await DeviceInformation.FindAllAsync(selector, null, DeviceInformationKind.AssociationEndpoint)
            .AsTask(token).ConfigureAwait(false);

        // 只维护一台：同时挂两副小米耳机的场景几乎不存在，为每台各起一条会话会让重连管理翻倍。
        return found.FirstOrDefault();
    }

    /// <summary>
    /// 设备 ID 与 <see cref="BluetoothClassicWatcher"/> 对齐：两边都报 <c>btc:{AEP 设备 ID}</c>，
    /// Upsert 才会把「经典蓝牙那一行（无电量）」与「这里这一行（有电量）」合并成一条。
    /// </summary>
    private static string IdFor(DeviceInformation info)
    {
        string aepId = info.Id;
        int firstHash = aepId.IndexOf('#');
        if (firstHash >= 0)
        {
            int secondHash = aepId.IndexOf('#', firstHash + 1);
            if (secondHash > 0) aepId = aepId[..secondHash];
        }
        return $"btc:{aepId}";
    }

    private static async Task SafeDelayAsync(TimeSpan delay, CancellationToken token)
    {
        try { await Task.Delay(delay, token).ConfigureAwait(false); }
        catch (OperationCanceledException) { /* 退出流程 */ }
    }

    public IReadOnlyList<DeviceStatus> Snapshot() => _devices.Values.ToList();

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try { _cts.Cancel(); } catch (ObjectDisposedException) { /* 已在释放 */ }
        try { _loop?.Wait(TimeSpan.FromSeconds(2)); }
        catch (AggregateException) { /* 退出时不等待收尾 */ }
        _cts.Dispose();
    }

    /// <summary>
    /// 一次 RFCOMM 会话：认证 + 收发。握手八步见 docs/hardware/xiaomi-buds.md §4。
    /// **seq 由发送方自己维护**，应答必须复述对方请求的 seq，抄错会被耳机当成新会话。
    /// </summary>
    private sealed class BudsSession
    {
        private readonly DataReader _reader;
        private readonly DataWriter _writer;
        private readonly SemaphoreSlim _writeLock = new(1, 1);

        /// <summary>跨次读取保留的残帧：一次 LoadAsync 可能只拿到半帧。</summary>
        private readonly List<byte> _buffer = new();

        private byte _seq;

        public BudsSession(DataReader reader, DataWriter writer)
        {
            _reader = reader;
            _writer = writer;
        }

        public async Task SendAsync(byte type, byte opcode, byte[] payload, CancellationToken token)
            => await SendWithSeqAsync(type, opcode, _seq++, payload, token).ConfigureAwait(false);

        public async Task SendWithSeqAsync(byte type, byte opcode, byte seq, byte[] payload, CancellationToken token)
        {
            var frame = XiaomiBudsFrame.Build(type, opcode, seq, payload);

            // 兜底查询来自并行任务，应答来自主循环，两个线程都会写同一个 DataWriter。
            await _writeLock.WaitAsync(token).ConfigureAwait(false);
            try
            {
                _writer.WriteBytes(frame);
                await _writer.StoreAsync().AsTask(token).ConfigureAwait(false);
            }
            finally
            {
                _writeLock.Release();
            }
        }

        /// <summary>阻塞等下一批帧，null = 对端关闭（必须重连）。**不设超时**：LoadAsync 被抛弃会产生孤儿操作。</summary>
        public async Task<List<BudsFrame>?> ReadFramesAsync(CancellationToken token)
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();

                uint count = await _reader.LoadAsync(1024).AsTask(token).ConfigureAwait(false);
                if (count == 0) return null;     // 对端关闭

                var chunk = new byte[count];
                _reader.ReadBytes(chunk);
                _buffer.AddRange(chunk);

                var frames = XiaomiBudsFrame.ParseStream(_buffer.ToArray());
                if (frames.Count > 0)
                {
                    // 一次读到的通常是完整的推送帧（几十字节），整段消费即可；
                    // 真出现"完整帧 + 半截帧"时，半截那部分会在下一次读重新到达。
                    _buffer.Clear();
                    return frames;
                }
            }
        }

        /// <summary>带超时的读取，**仅用于认证阶段**：超时即放弃这条会话（外层重连会换新 reader）。</summary>
        private async Task<List<BudsFrame>?> ReadWithTimeoutAsync(int timeoutMs, CancellationToken token)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
            cts.CancelAfter(timeoutMs);
            try
            {
                return await ReadFramesAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                return null;    // 认证超时
            }
        }

        /// <summary>REPORT_STATUS / NOTIFY_CONFIG 必须应答，否则耳机会一直重发（实测会连发好几遍）。</summary>
        public async Task AcknowledgeAsync(BudsFrame frame, CancellationToken token)
        {
            if ((frame.Type & 0x40) != 0) return;
            if (frame.Opcode != XiaomiBudsFrame.OpReportStatus &&
                frame.Opcode != XiaomiBudsFrame.OpNotifyConfig) return;
            await SendWithSeqAsync(XiaomiBudsFrame.TypeResponse, frame.Opcode, frame.Seq,
                Array.Empty<byte>(), token).ConfigureAwait(false);
        }

        public async Task<bool> AuthenticateAsync(CancellationToken token)
        {
            var challenge = new byte[16];
            Random.Shared.NextBytes(challenge);

            await SendAsync(XiaomiBudsFrame.TypePhoneRequest, XiaomiBudsFrame.OpAuthChallenge,
                new byte[] { 0x01 }.Concat(challenge).ToArray(), token).ConfigureAwait(false);

            bool confirmSent = false;
            for (int round = 0; round < 6; round++)
            {
                var frames = await ReadWithTimeoutAsync(2000, token).ConfigureAwait(false);
                if (frames is null || frames.Count == 0) return false;

                foreach (var frame in frames)
                {
                    bool fromEarbuds = (frame.Type & 0x40) != 0;

                    if (!fromEarbuds && frame.Opcode == XiaomiBudsFrame.OpAuthChallenge && !confirmSent)
                    {
                        await SendAsync(XiaomiBudsFrame.TypePhoneRequest, XiaomiBudsFrame.OpAuthConfirm,
                            new byte[] { 0x01, 0x00 }, token).ConfigureAwait(false);
                        confirmSent = true;
                    }
                    else if (fromEarbuds && frame.Opcode == XiaomiBudsFrame.OpAuthChallenge && frame.Payload.Length >= 17)
                    {
                        var their = frame.Payload.Skip(1).Take(16).ToArray();
                        var answer = SaferPlus.ChallengeResponse(their);
                        await SendWithSeqAsync(XiaomiBudsFrame.TypeResponse, XiaomiBudsFrame.OpAuthChallenge,
                            frame.Seq, new byte[] { 0x01 }.Concat(answer).ToArray(), token).ConfigureAwait(false);
                    }
                    else if (fromEarbuds && frame.Opcode == XiaomiBudsFrame.OpAuthConfirm)
                    {
                        await SendWithSeqAsync(XiaomiBudsFrame.TypeResponse, XiaomiBudsFrame.OpAuthConfirm,
                            frame.Seq, new byte[] { 0x01 }, token).ConfigureAwait(false);
                        // 01 00 = 通过，01 01 = 拒绝。
                        if (frame.Payload.Length >= 2 && frame.Payload[0] == 0x01)
                            return frame.Payload[1] == 0x00;
                        return false;
                    }
                    else
                    {
                        await AcknowledgeAsync(frame, token).ConfigureAwait(false);
                    }
                }
            }

            return false;
        }
    }
}
