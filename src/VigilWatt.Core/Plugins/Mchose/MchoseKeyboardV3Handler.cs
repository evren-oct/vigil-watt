using System.Buffers.Binary;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Mchose;

/// <summary>
/// 功 能： keyboard-v3 的 0x0900 查询与解析；只发身份/电量/充电/连接这一条只读命令。
/// 2026/12/13 12:00:00 20211
/// flags 未获真机确认前为 null，此时一帧都不发；帧细节见 specs/mchose.protocols.json 的 keyboardV3。
/// </summary>
internal sealed class MchoseKeyboardV3Handler
{
    private static readonly TimeSpan ReplyWindow = TimeSpan.FromSeconds(1.2);
    private int _sequence;

    public static MchoseKeyboardV3Spec Spec => MchoseKeyboardV3Spec.Instance;

    public bool CanQuery => Spec.Flags.HasValue;

    public MchoseKeyboardV3Reading? TryQuery(HidDeviceHandle handle, ActiveOperation operation)
    {
        if (Spec.Flags is not { } flags) return null;
        return TryQuery(handle, flags, operation);
    }

    public MchoseKeyboardV3Reading? TryQuery(
        HidDeviceHandle handle, byte flags, ActiveOperation operation)
        => TryQuery(handle, flags, operation, out _);

    internal MchoseKeyboardV3Reading? TryQuery(
        HidDeviceHandle handle, byte flags, ActiveOperation operation, out bool canTryNextCandidate)
    {
        canTryNextCandidate = false;
        if (handle.Info.OutputReportLength < Spec.FrameLength) return null;

        var query = Mchose0x4DFrame.Build(Spec.ReportId, Spec.Version, Spec.IdentityCommand, flags,
            NextSequence(), []);
        var write = handle.WriteOutputDetailed(
            query, TimeSpan.FromMilliseconds(500), operation, quiet: true);
        if (!write.Completed)
        {
            canTryNextCandidate = write.Outcome == HidWriteOutcome.FailedBeforeSend;
            return null;
        }
        canTryNextCandidate = true;

        var deadline = DateTime.UtcNow + ReplyWindow;
        while (DateTime.UtcNow < deadline)
        {
            var input = handle.ReadInput(TimeSpan.FromMilliseconds(250));
            if (input is null) continue;
            if (input.AsSpan().SequenceEqual(query)) continue;
            if (TryParse(input, out var reading))
                return handle.IsOperationAllowed(operation) ? reading : null;
        }
        return null;
    }

    public static bool TryParse(byte[] frame, out MchoseKeyboardV3Reading reading)
    {
        reading = default;
        var spec = Spec;
        if (!Mchose0x4DFrame.TryLocate(frame, spec.ReportId, spec.Version, spec.IdentityCommand,
                out int payload, out int length)) return false;
        if (length < spec.MinPayloadLength) return false;

        int end = payload + length;
        ushort vid = ReadU16(frame, payload + spec.Vid.Offset, end);
        ushort pid = ReadU16(frame, payload + spec.Pid.Offset, end);
        if (vid == 0 || pid == 0) return false;

        int percent = ReadU8(frame, payload + spec.Battery.Offset, end);
        if (percent < spec.MinPercent || percent > spec.MaxPercent) return false;

        byte connectCode = (byte)ReadU8(frame, payload + spec.ConnectStatus.Offset, end);
        byte chargeCode = (byte)ReadU8(frame, payload + spec.ChargeStatus.Offset, end);
        var connection = ResolveConnection(connectCode, spec);
        var charging = ResolveCharging(chargeCode, percent, spec);
        var resolved = MchoseSpecs.ResolveFull(percent, charging);
        percent = resolved.Percent ?? percent;
        charging = resolved.Charging;

        reading = new MchoseKeyboardV3Reading(percent, charging, connection, vid, pid);
        return true;
    }

    private byte NextSequence()
    {
        int value = _sequence;
        _sequence = (_sequence + 1) & 0xFF;
        return (byte)value;
    }

    private static int ReadU8(byte[] frame, int offset, int end)
        => offset >= 0 && offset < end ? frame[offset] : 0;

    private static ushort ReadU16(byte[] frame, int offset, int end)
        => offset >= 0 && offset + 2 <= end
            ? BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(offset, 2))
            : (ushort)0;

    private static ChargingState ResolveCharging(int code, int percent, MchoseKeyboardV3Spec spec)
        => spec.ChargeMap.TryGetValue(code, out var text)
            ? text switch
            {
                "charging" => ChargingState.Charging,
                "full" => ChargingState.Full,
                "discharging" => ChargingState.Discharging,
                _ => ChargingState.Unknown,
            }
            : ChargingState.Unknown;

    private static ConnectionKind ResolveConnection(int code, MchoseKeyboardV3Spec spec)
        => spec.ConnectMap.TryGetValue(code, out var text)
            ? text switch
            {
                "wired" => ConnectionKind.Wired,
                "wireless2g" => ConnectionKind.Wireless24G,
                _ => ConnectionKind.Unknown,
            }
            : ConnectionKind.Unknown;
}
