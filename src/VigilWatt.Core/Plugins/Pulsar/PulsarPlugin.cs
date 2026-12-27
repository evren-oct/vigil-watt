using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Vgn;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Pulsar;

/// <summary>
/// 功 能： 派世 (Pulsar) X2 V2 无线鼠标（dongle 3554:F508）插件 —— STATUS 判在线、POWER 读电量与充电位。
/// 2026/10/18 17:24:10 sheng
/// 帧与字段见 <see cref="PulsarCodec"/>；本机实测 20% / 3570 mV，见 docs/hardware/brands/pulsar.md §1。
/// </summary>
public sealed class PulsarPlugin : BatteryPluginBase
{
    public const ushort PulsarVid = 0x3554;

    /// <summary>厂商集合的 usage page（本机 dongle 的 mi_01&amp;col05）。</summary>
    private const ushort VendorUsagePage = 0xFF02;

    private const int VendorReportLength = 17;

    public override string Name => "Pulsar";
    public override string DisplayName => "派世";
    public override string DisplayNameEn => "PULSAR";
    public override DeviceKind Kind => DeviceKind.Mouse;

    /// <summary>两帧查询即出读数，但毕竟是写帧，只能走 SupportsDiscoveryProbe 那条节拍。</summary>
    public override bool SupportsDiscoveryProbe => true;

    /// <summary>10 秒 &lt; 15 秒节拍，保证每一拍都能重探（探测最多 2 帧，代价可忽略）。</summary>
    protected override TimeSpan ProbeCooldown => TimeSpan.FromSeconds(10);

    /// <summary>鼠标休眠时接口静音是常态，不是离线；null 的三义只有插件分得清，故自己记账。</summary>
    protected override OfflinePolicy Offline { get; } = new()
    {
        Silence = TimeSpan.Zero,
        CountPollFailures = false,
    };

    internal override bool AllowsRequest(HidDeviceInfo info, ActiveOperation operation, HidRequest r)
        => r.IsOutput(PulsarCodec.BuildFrame(PulsarCodec.CmdStatus)) || r.IsOutput(PulsarCodec.BuildFrame(PulsarCodec.CmdPower));

    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => operation == ActiveOperation.BatteryRead && AllowsQuery(info);

    private static readonly string QueryIdentity = LoadIdentity();

    private static string LoadIdentity()
    {
        using var stream = typeof(PulsarPlugin).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Pulsar.pulsar-catalog.json") ?? throw new InvalidDataException();
        using var document = System.Text.Json.JsonDocument.Parse(stream);
        var root = document.RootElement;
        if (!root.EnumerateObject().Select(p => p.Name).Order().SequenceEqual(new[] { "evidence", "id", "model" })
            || string.IsNullOrWhiteSpace(root.GetProperty("evidence").GetString())
            || string.IsNullOrWhiteSpace(root.GetProperty("model").GetString()))
            throw new InvalidDataException();
        return root.GetProperty("id").GetString() ?? throw new InvalidDataException();
    }

    internal bool AllowsQuery(HidDeviceInfo info)
        => $"{info.VendorId:X4}:{info.ProductId:X4}" == QueryIdentity && IsCandidate(info);

    /// <summary>同品牌其它接口（键盘/consumer/system）是标准用途，只有 17 字节双向 vendor 通道说 Pulsar 协议。</summary>
    protected override bool IsCandidate(HidDeviceInfo info)
    {
        if (info.VendorId != PulsarVid) return false;
        if (VgnMouseCatalog.UsesSharedChannel(info) || Atk.AtkRoutes.Reserved(info))
            return false;
        if (info.UsagePage != VendorUsagePage && info.Usage != VendorUsagePage) return false;
        return info.InputReportLength == VendorReportLength && info.OutputReportLength == VendorReportLength;
    }

    internal override IReadOnlyList<DeviceOwnershipCandidate> CreateOwnershipCandidates(HidDeviceInfo info)
        => AllowsQuery(info) ? base.CreateOwnershipCandidates(info) : Array.Empty<DeviceOwnershipCandidate>();

    internal bool IsCandidateForTest(HidDeviceInfo info) => IsCandidate(info);

    /// <summary>先 STATUS 确认设备在线，再 POWER 取电量；设备没连上（dongle 在位）时不进设备列表。</summary>
    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
    {
        var status = Query(handle, PulsarCodec.CmdStatus);
        if (status == null)
        {
            Log.Once(LogLevel.Debug, $"{LogKey(handle)}|no-status", "派世 STATUS 无应答（鼠标可能休眠）");
            return null;
        }
        if (!PulsarCodec.TryParseOnline(status, out bool online) || !online) return null;

        var power = Query(handle, PulsarCodec.CmdPower);
        if (power == null || !PulsarCodec.TryParsePower(power, out int percent, out bool charging, out int mv))
        {
            Log.Once(LogLevel.Debug, $"{LogKey(handle)}|no-power", "派世 POWER 无有效读数");
            return null;
        }

        Log.ResetOnce($"{LogKey(handle)}|no-status");
        Log.ResetOnce($"{LogKey(handle)}|no-power");
        Log.Info($"派世 协议握手成功: 电量={percent}% 充电={charging} 电压={mv} mV 通道={handle.Info.DevicePath}");
        return ("pulsar-17b", percent, charging ? ChargingState.Charging : ChargingState.Discharging);
    }

    /// <summary>轮询只发 POWER；STATUS 只在探测时用来区分"设备没连上"和"协议不对"。</summary>
    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
    {
        if (!CanWrite(dev)) return null;

        (int? Percent, ChargingState Charging)? read = null;
        var power = Query(dev.Handle, PulsarCodec.CmdPower);
        if (power != null && PulsarCodec.TryParsePower(power, out int percent, out bool charging, out _))
            read = (percent, charging ? ChargingState.Charging : ChargingState.Discharging);

        if (read.HasValue) ReportPollAnswered(dev);
        else ReportPollFailure(dev);
        return read;
    }

    /// <summary>产品名就是型号（X2 V2），加中文品牌前缀即可。</summary>
    protected override string BuildDisplayName(HidDeviceInfo info)
        => string.IsNullOrEmpty(info.Product) ? $"派世 ({info.VidPid})" : $"派世 {info.Product}";

    /// <summary>发一条命令并等对应应答。先排空迟到的旧帧，避免拿上一条应答当本轮结果。</summary>
    private static byte[]? Query(HidDeviceHandle handle, byte command)
        => Pulsar17Query.Run(handle, command, "派世", ActiveOperation.BatteryRead);

    private static string LogKey(HidDeviceHandle handle) => handle.Info.DevicePath;
}
