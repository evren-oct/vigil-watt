using System.Buffers.Binary;
using System.Text.Json;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Protocol;

namespace VigilWatt.Core.Plugins.Ajazz;

/// <summary>
/// 功 能： 隔离黑爵键盘的电量查询与鼠标的被动监听。
/// 2026/10/18 14:45:00 KNA7022
/// 仅使用已核实的 F7 状态命令，不发送配置、配对或固件命令。
/// </summary>
public sealed class AjazzPlugin : BatteryPluginBase
{
    public override string Name => "Ajazz";
    public override string DisplayName => "黑爵";
    public override string DisplayNameEn => "AJAZZ";
    public override DeviceKind Kind => DeviceKind.Keyboard;

    protected override bool IsCandidate(HidDeviceInfo info) => MatchesMouse(info) || IsKeyboard(info);

    private static bool IsKeyboard(HidDeviceInfo info) =>
        info.VendorId == 0x3151 && info.ProductId == 0x4011
        && info.UsagePage == 0xFFFF && info.Usage == 2 && info.FeatureReportLength == 65;

    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
    {
        if (MatchesMouse(handle.Info)) return _mouse.ProbeAsync(handle, false).GetAwaiter().GetResult();
        var result = Query(handle);
        return result is { Online: true } value
            ? ("royuan-f7", value.Percent, ChargingState.Unknown) : null;
    }

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
    {
        if (MatchesMouse(dev.Info) || !CanWrite(dev)) return null;
        var result = Query(dev.Handle);
        if (result is not { } value)
        {
            ReportQueryFailure(dev, requestOffline: false);
            return null;
        }
        if (!value.Online)
        {
            RequestOffline(dev);
            return null;
        }
        return (value.Percent, ChargingState.Unknown);
    }

    private (int Percent, bool Online)? Query(HidDeviceHandle handle)
    {
        if (!IsKeyboard(handle.Info) || !WritesEnabled || !handle.SetFeature(0, AjazzCodec.CreateStatusQuery(),
                ActiveOperation.BatteryRead)) return null;
        Thread.Sleep(100);
        var report = handle.GetFeature(0, ActiveOperation.BatteryRead);
        return report != null && AjazzCodec.TryParse(report, out int percent, out bool online)
            ? (percent, online) : null;
    }

    protected override string BuildDisplayName(HidDeviceInfo info) => _mouse.DisplayNameOf(info) ?? "黑爵 AK870";

    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => CanQueryKeyboard(info, operation);

    internal static bool CanQueryKeyboard(HidDeviceInfo info, ActiveOperation operation)
        => IsKeyboard(info) && operation == ActiveOperation.BatteryRead;

    internal static ProtocolEngine CreateReader()
    {
        var engine = ProtocolEngine.Load(
            "VigilWatt.Core.Plugins.Ajazz.specs.ajazz.protocols.json",
            "VigilWatt.Core.Plugins.Ajazz.ajazz-catalog.json");
        engine.AllowShapeFallback = false;
        return engine;
    }

    private readonly ProtocolEngine _mouse = CreateReader();

    private static readonly JsonElement Table = LoadTable();

    private static JsonElement LoadTable()
    {
        using var stream = typeof(AjazzPlugin).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Ajazz.ajazz-catalog.json")!;
        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.GetProperty("pointerTable").Clone();
    }

    internal PointerTelemetry DecodeTable(byte[] input, DateTimeOffset observedAt)
    {
        var spec = _mouse.SpecOf(Table.GetProperty("spec").GetString()!);
        if (spec?.Passive is not { } frame || FrameReader.Read(frame, input) is not { } reading)
            return PointerTelemetry.Empty;
        var pointer = reading.Pointer;
        if (pointer.DpiLevel.Value is not int level || pointer.DpiLevelCount.Value is not int count
            || level > count || !pointer.ReportRateSettingHz.HasValue) return PointerTelemetry.Empty;

        // 未初始化的闪存不能用厂商界面的默认值代替实际读数。
        int Field(string key) => Table.GetProperty(key).GetInt32();
        var marker = input.AsSpan(Field("blankOffset"), Field("blankLength"));
        if (marker.IndexOfAnyExcept(byte.MinValue) < 0 || marker.IndexOfAnyExcept(byte.MaxValue) < 0)
            return PointerTelemetry.Empty;
        int offset = Field("firstDpi") + (level - 1) * sizeof(ushort);
        int dpi = BinaryPrimitives.ReadUInt16LittleEndian(input.AsSpan(offset));
        if (dpi < Field("minDpi") || dpi > Field("maxDpi") || dpi % Field("step") != 0)
            return PointerTelemetry.Empty;
        return pointer.WithObservedAt(observedAt) with { DpiX = TelemetryValue<int>.Reported(dpi, observedAt) };
    }

    internal bool MatchesMouse(HidDeviceInfo info) =>
        info.DevicePath.StartsWith(@"\\?\hid#vid_", StringComparison.OrdinalIgnoreCase)
        && _mouse.Matches(info);

    private (int? Percent, ChargingState Charging, bool Offline)? ReadMouse(TrackedDevice dev, byte[] input)
    {
        if (WritesRevoked || dev.NeedsReprobe || !IsCurrentStatus(dev.Status)) return null;
        var pointer = DecodeTable(input, DateTimeOffset.Now);
        if (pointer.HasAny)
        {
            if (SetPointerTelemetry(dev, pointer))
                VigilWatt.Core.Utils.Log.Info($"NJ07 MC 档位 {pointer.DpiLevel.Value} DPI {pointer.DpiX.Value} " +
                    $"回报率设置 {pointer.ReportRateSettingHz.Value} Hz 原始={VigilWatt.Core.Utils.Log.Hex(input)}");
            return null;
        }
        var id = new DeviceRef(dev.Status.Id, dev.Info.DevicePath, dev.Info.VendorId, dev.Info.ProductId);
        if (_mouse.Parse(id, dev.Protocol, input) is not { Percent: int level } value) return null;
        if (VigilWatt.Core.Utils.Log.IsEnabled(VigilWatt.Core.Utils.LogLevel.Debug))
            VigilWatt.Core.Utils.Log.Debug($"{Name} 电量 {level}% 原始={VigilWatt.Core.Utils.Log.Hex(input)}");
        return (level, value.Charging, false);
    }

    protected override DeviceKind ResolveKind(string protocol) =>
        _mouse.SpecOf(protocol) is null ? Kind : DeviceKind.Mouse;

    protected override Task<(string Protocol, int? Percent, ChargingState Charging)?> ProbeAsync(HidDeviceHandle handle)
        => MatchesMouse(handle.Info) ? _mouse.ProbeAsync(handle, false) : base.ProbeAsync(handle);
    protected override OfflinePolicy Offline { get; } = new() { CountPollFailures = false };
    protected override bool ShouldListen(TrackedDevice device) => MatchesMouse(device.Info);
    protected override (int? Percent, ChargingState Charging, bool Offline)? TryParsePassiveInput(
        TrackedDevice dev, byte[] input) => MatchesMouse(dev.Info) ? ReadMouse(dev, input) : null;

    public override Task<IReadOnlyList<DeviceStatus>> AttachAsync(
        IReadOnlyList<HidDeviceInfo> availableDevices, DeviceClaimRegistry claims, bool reconcile = true)
    {
        _mouse.Prune(availableDevices);
        return base.AttachAsync(availableDevices, claims, reconcile);
    }

    public override void Detach()
    {
        base.Detach();
        _mouse.Reset();
    }
}
