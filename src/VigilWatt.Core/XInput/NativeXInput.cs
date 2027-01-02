using System.Runtime.InteropServices;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.XInput;

/// <summary>XInput 电池类型（<c>XINPUT_BATTERY_INFORMATION.BatteryType</c>）。无线手柄报 ALKALINE / NIMH / UNKNOWN 并带档位；插线时恒报 WIRED / FULL。</summary>
internal enum XInputBatteryType : byte
{
    Disconnected = 0,
    Wired = 1,
    Alkaline = 2,
    Nimh = 3,
    Unknown = 0xFF,
}

/// <summary>XInput 电量档位：只有四档，不是百分比（满 / 中 / 低 / 空）。</summary>
internal enum XInputBatteryLevel : byte
{
    Empty = 0,
    Low = 1,
    Medium = 2,
    Full = 3,
    Unknown = 0xFF,
}

[StructLayout(LayoutKind.Sequential)]
internal struct XInputBatteryInformation
{
    public XInputBatteryType BatteryType;
    public XInputBatteryLevel BatteryLevel;
}

/// <summary>
/// <c>XINPUT_CAPS</c>：Type / SubType / Flags，其后是 XINPUT_GAMEPAD（12 字节，能力值）与 XINPUT_VIBRATION（4 字节），共 20 字节。
/// 后 16 字节不用但必须占位：<c>XInputGetCapabilities</c> 会把整个结构写进 out 缓冲区，少声明就是栈写穿
/// （12-31 真机：4 字节版把旁边的电池档位覆盖成 0，满电显示成 10%）。Flags 位义见 <see cref="XInputCapsFlags"/>。
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct XInputCaps
{
    public byte Type;
    public byte SubType;
    public ushort Flags;
    public XInputState.XInputGamepad Gamepad;
    public uint Vibration;

    public bool Wireless => (Flags & XInputCapsFlags.Wireless) != 0;
}

internal static class XInputCapsFlags
{
    /// <summary>XINPUT_CAPS_WIRELESS：设备以无线方式连接（2.4G 接收器或蓝牙）。</summary>
    public const ushort Wireless = 0x0002;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XInputState
{
    public uint PacketNumber;
    public XInputGamepad Gamepad;

    [StructLayout(LayoutKind.Sequential)]
    public struct XInputGamepad
    {
        public ushort Buttons;
        public byte LeftTrigger;
        public byte RightTrigger;
        public short ThumbLX;
        public short ThumbLY;
        public short ThumbRX;
        public short ThumbRY;
    }
}

/// <summary>一个 XInput 槽位当下的读数（已连接）。</summary>
internal readonly record struct XInputReading(uint Slot, XInputCaps Caps, XInputBatteryInformation Battery);

/// <summary>XInput 后端，便于单测注入假实现。</summary>
internal interface IXInputBackend
{
    /// <summary>库不存在（老系统）时为 false。</summary>
    bool IsAvailable { get; }

    /// <summary>读一个槽位；未连接返回 false。</summary>
    bool TryGetGamepad(uint slot, out XInputReading reading);
}

internal sealed class NativeXInputBackend : IXInputBackend
{
    private const byte BatteryDeviceTypeGamepad = 0x00;
    private const uint XInputFlagAny = 0x0000;
    private const uint ErrorSuccess = 0;

    private static readonly bool Use14 = Probe("xinput1_4.dll");
    private static readonly bool Use13 = !Use14 && Probe("xinput1_3.dll");

    public bool IsAvailable => Use14 || Use13;

    private static bool Probe(string library)
    {
        try { return NativeLibrary.TryLoad(library, out _); }
        catch { return false; }
    }

    public bool TryGetGamepad(uint slot, out XInputReading reading)
    {
        reading = default;
        if (!IsAvailable) return false;
        try
        {
            // XInputGetState 顺便读一次：部分无线驱动在没人读状态前不把槽位报成"已连接"（探针真机行为）。
            uint state = Use14 ? XInputGetState14(slot, out _) : XInputGetState13(slot, out _);
            if (state != ErrorSuccess) return false;
            uint battery = Use14 ? XInputGetBattery14(slot, out var info) : XInputGetBattery13(slot, out info);
            if (battery != ErrorSuccess) return false;
            uint caps = Use14 ? XInputGetCaps14(slot, out var cap) : XInputGetCaps13(slot, out cap);
            if (caps != ErrorSuccess) return false;
            reading = new XInputReading(slot, cap, info);
            return IsPresent(in info);
        }
        catch (Exception ex)
        {
            Log.Debug($"XInput 读取槽位 {slot} 异常: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 槽位"连着"不等于手柄在线：G7 Pro 的 XGIP 接收器在手柄休眠后仍占着槽位，<c>XInputGetState</c> 照样成功，
    /// 但电池信息变成 DISCONNECTED(0) / 类型 192、档位 UNKNOWN 这类占位值（12-31 真机实测）。
    /// 只有电池信息有效（类型在枚举内；非插线时档位也要有效）才算手柄真的在线。
    /// </summary>
    internal static bool IsPresent(in XInputBatteryInformation battery)
    {
        if (battery.BatteryType is not (XInputBatteryType.Wired or XInputBatteryType.Alkaline
            or XInputBatteryType.Nimh or XInputBatteryType.Unknown)) return false;
        return battery.BatteryType == XInputBatteryType.Wired || battery.BatteryLevel is >= XInputBatteryLevel.Empty and <= XInputBatteryLevel.Full;
    }

    private static uint XInputGetState14(uint slot, out XInputState state) => XInput14.XInputGetState(slot, out state);
    private static uint XInputGetState13(uint slot, out XInputState state) => XInput13.XInputGetState(slot, out state);
    private static uint XInputGetBattery14(uint slot, out XInputBatteryInformation info) => XInput14.XInputGetBatteryInformation(slot, BatteryDeviceTypeGamepad, out info);
    private static uint XInputGetBattery13(uint slot, out XInputBatteryInformation info) => XInput13.XInputGetBatteryInformation(slot, BatteryDeviceTypeGamepad, out info);
    private static uint XInputGetCaps14(uint slot, out XInputCaps caps) => XInput14.XInputGetCapabilities(slot, XInputFlagAny, out caps);
    private static uint XInputGetCaps13(uint slot, out XInputCaps caps) => XInput13.XInputGetCapabilities(slot, XInputFlagAny, out caps);

    private static class XInput14
    {
        [DllImport("xinput1_4.dll", ExactSpelling = true)]
        public static extern uint XInputGetState(uint dwUserIndex, out XInputState pState);

        [DllImport("xinput1_4.dll", ExactSpelling = true)]
        public static extern uint XInputGetBatteryInformation(uint dwUserIndex, byte devType, out XInputBatteryInformation pBatteryInformation);

        [DllImport("xinput1_4.dll", ExactSpelling = true)]
        public static extern uint XInputGetCapabilities(uint dwUserIndex, uint dwFlags, out XInputCaps pCapabilities);
    }

    private static class XInput13
    {
        [DllImport("xinput1_3.dll", ExactSpelling = true)]
        public static extern uint XInputGetState(uint dwUserIndex, out XInputState pState);

        [DllImport("xinput1_3.dll", ExactSpelling = true)]
        public static extern uint XInputGetBatteryInformation(uint dwUserIndex, byte devType, out XInputBatteryInformation pBatteryInformation);

        [DllImport("xinput1_3.dll", ExactSpelling = true)]
        public static extern uint XInputGetCapabilities(uint dwUserIndex, uint dwFlags, out XInputCaps pCapabilities);
    }
}
