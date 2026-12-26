using System.Buffers.Binary;
using System.Text.Json;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Protocol;

namespace VigilWatt.Core.Plugins.Keychron;

/// <summary>
/// 功 能： 在单个 HID 会话内关联 M6 的身份报告和下一条状态报告。
/// 2026/12/27 05:00:00 Codex
/// </summary>
internal sealed class LauncherSession
{
    private static readonly JsonElement Layout = Load();
    private static readonly byte[] Version = Convert.FromHexString(Layout.GetProperty("versionPrefix").GetString()!);
    private static readonly byte[] Status = Convert.FromHexString(Layout.GetProperty("statusPrefix").GetString()!);
    private readonly HidDeviceInfo _info;
    private readonly FrameSpec _battery;
    private (long Tick, int? Flags)? _pending;

    internal LauncherSession(HidDeviceInfo info, ProtocolSpec spec)
    {
        _info = info;
        _battery = spec.Passive!;
    }

    internal bool IdentityChanged { get; private set; }
    internal PointerTelemetry InitialPointer { get; private set; }

    private static JsonElement Load()
    {
        using var stream = typeof(LauncherSession).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Keychron.keychron-catalog.json")!;
        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.GetProperty("launcher").Clone();
    }

    private static int Field(string name) => Layout.GetProperty(name).GetInt32();
    private static int Word(byte[] frame, string name) =>
        BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(Field(name)));

    internal FrameReading? Accept(byte[] frame, long tick, DateTimeOffset now, bool probing = false)
    {
        if (IdentityChanged) return null;
        if (frame.AsSpan().StartsWith(Version))
        {
            _pending = null;
            if (!Layout.GetProperty("versionSizes").EnumerateArray().Any(v => v.GetInt32() == frame.Length))
                return null;
            int version = Word(frame, "versionOffset");
            if (version != Field("legacyVersion") && version != Field("currentVersion")) return null;
            int vendor = Word(frame, "vidOffset");
            int product = Word(frame, "pidOffset");
            if (vendor is 0 or ushort.MaxValue || product is 0 or ushort.MaxValue) return null;
            if (vendor != _info.VendorId || product != _info.ProductId)
            {
                IdentityChanged = true;
                return null;
            }

            if ((frame[Field("modeOffset")] & Field("modeMask")) != Field("usbMode")) return null;
            if (version == Field("legacyVersion")) _pending = (tick, null);
            if (version == Field("currentVersion")) _pending = (tick, frame[Field("versionFlags")]);
            return null;
        }
        if (!frame.AsSpan().StartsWith(Status)) return null;
        var context = _pending;
        _pending = null;
        if (FrameReader.Read(_battery, frame) is not { Percent: not null } reading) return null;
        if (context is not { } pair || tick < pair.Tick || tick - pair.Tick > Field("pairWindowMs"))
            return reading;

        var pointer = DecodePointer(frame, pair.Flags ?? frame[Field("statusFlags")], now);
        if (probing) InitialPointer = pointer;
        return reading with { Pointer = pointer };
    }

    private static PointerTelemetry DecodePointer(byte[] frame, int flags, DateTimeOffset now)
    {
        var result = PointerTelemetry.Empty;
        int levels = frame[Field("usbLevels")];
        int slot = levels & Field("stageMask");
        int count = frame[Field("stageCount")];
        if ((flags & Field("separateDpi")) == 0 && slot < count && count <= Field("maxStages"))
        {
            int pos = Field("dpiStart") + slot * sizeof(ushort);
            int dpi = BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(pos));
            if (dpi >= Field("minDpi") && dpi <= Field("maxDpi") && dpi % Field("dpiStep") == 0)
                result = result with
                {
                    DpiX = TelemetryValue<int>.Reported(dpi, now),
                    DpiLevel = TelemetryValue<int>.Reported(slot + 1, now),
                    DpiLevelCount = TelemetryValue<int>.Reported(count, now),
                };
        }
        int gear = levels >> Field("gearShift");
        int gears = frame[Field("gearCount")];
        if ((flags & Field("separateRate")) == 0 && gear < gears && gears <= Field("maxGears"))
        {
            int code = frame[Field("ratesStart") + gear];
            var rates = Layout.GetProperty("rates");
            if (code < rates.GetArrayLength())
                result = result with { ReportRateSettingHz = TelemetryValue<int>.Reported(rates[code].GetInt32(), now) };
        }
        return result;
    }
}
