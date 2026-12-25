using System.Diagnostics;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Razer;

/// <summary>
/// 功 能： 雷蛇复合 Feature、低频音频及 Airoha 桥接事务。
/// 2026/12/23 16:06:00 agent
/// </summary>
internal sealed partial class RazerSession
{
    private const ActiveOperation Battery = ActiveOperation.BatteryRead;
    private const ActiveOperation Charge = ActiveOperation.ChargingRead;

    private RazerPollResult ReadAdvanced()
    {
        if (!Allowed(Battery)) return new(RazerAttempt.NotAttempted);
        return _profile.Advanced switch
        {
            RazerAdvancedKind.Avnera => ReadAvnera(),
            RazerAdvancedKind.V3 => ReadV3(),
            RazerAdvancedKind.RaceYs => ReadRace(false),
            RazerAdvancedKind.RaceMac => ReadRace(true),
            _ => new(RazerAttempt.NotAttempted),
        };
    }

    private RazerPollResult ReadAvnera()
    {
        var outcome = _port.Feature(_profile.FeatureReportId,
            RazerFrameCodec.BuildQuery(_profile, Battery), Battery);
        if (outcome != HidWriteOutcome.Completed) return FailedWrite(outcome);
        for (int i = 0; i < _profile.MaxReads && Allowed(Battery); i++)
        {
            _wait(TimeSpan.FromMilliseconds(_profile.InitialDelayMs));
            if (!Allowed(Battery)) return new(RazerAttempt.NotAttempted);
            var reply = _port.GetFeature(_profile.FeatureReportId, Battery);
            if (reply is null || reply.Length != _profile.Response.Length) continue;
            var layout = _profile.Response;
            if (reply[layout.CommandOffset] != _profile.BatteryCommand
                || layout.FixedBytes.Any(kv => reply[kv.Key] != kv.Value)) continue;
            if (reply[12] == 0 && reply[13] == 0) return new(RazerAttempt.NoResponse);
            var power = reply[11];
            int? percent = reply[layout.ValueOffset] <= 100 && power != 9 ? reply[layout.ValueOffset] : null;
            var charging = Allowed(Charge) ? power switch
            {
                1 or 2 or 3 => ChargingState.Discharging,
                9 => ChargingState.Charging,
                6 => ChargingState.Full,
                _ => ChargingState.Unknown,
            } : ChargingState.Unknown;
            return Allowed(Battery) ? new(RazerAttempt.Answered, percent, charging) : new(RazerAttempt.NotAttempted);
        }
        return new(Allowed(Battery) ? RazerAttempt.NoResponse : RazerAttempt.NotAttempted);
    }

    private RazerPollResult ReadV3()
    {
        // V3 收音链路对高频查询敏感；轮询门在插件层跨句柄生效。
        if (!_v3Woken)
        {
            for (int i = 0; i < _profile.V3WakeCommands.Length; i++)
            {
                var sent = SendOutput(RazerFrameCodec.BuildV3Wake(_profile, i), Battery);
                if (sent != HidWriteOutcome.Completed) return FailedWrite(sent);
                _wait(TimeSpan.FromMilliseconds(_profile.WakeGapMs));
            }
        }
        var charge = Allowed(Charge) ? Query(Charge) : new ExchangeResult(RazerAttempt.NotAttempted);
        if (_blocked) return new(RazerAttempt.TransportUnknown);
        var level = Query(Battery);
        if (level.Attempt != RazerAttempt.Answered)
        {
            _v3Woken = false;
            return new(level.Attempt);
        }
        _v3Woken = true;
        if (!Allowed(Battery)) return new(RazerAttempt.NotAttempted);
        return new(RazerAttempt.Answered, level.Value,
            charge.Attempt == RazerAttempt.Answered && charge.Value.HasValue && level.Value.HasValue
                ? ChargingStateMap.FromChargingFlag(charge.Value == 1, level.Value.Value) : ChargingState.Unknown);
    }

    private RazerPollResult FailedWrite(HidWriteOutcome outcome)
    {
        var attempt = FromWrite(outcome);
        if (attempt == RazerAttempt.TransportUnknown) _blocked = true;
        return new(attempt);
    }

    private RazerPollResult ReadRace(bool mac)
    {
        for (int i = 0; i < 8 && Allowed(Battery); i++)
            if (_port.ReadInput(TimeSpan.FromMilliseconds(1)) is null) break;
        if (mac)
        {
            byte[] appMode = new byte[64]; appMode[0] = 1; appMode[1] = 0x40; // protocol-data-exception: RACE 状态机/封装固定字段
            var sent = SendOutput(appMode, Battery);
            if (sent != HidWriteOutcome.Completed) return FailedWrite(sent);
            if (!AwaitAppMode())
            {
                // 写入已完成但模式确认丢失，不能假定仍在原模式或追加无来源恢复帧。
                _blocked = true;
                Log.Warn("雷蛇 RACE app mode 确认丢失，停止该路径主动查询");
                return new(RazerAttempt.TransportUnknown);
            }
        }

        var stream = new List<byte>();
        bool remotePossible = false;
        RazerPollResult result = new(RazerAttempt.NoResponse);
        try
        {
            result = Inside();
        }
        finally
        {
            // 已提交的进入会话必须释放；许可撤销或提交终态未知时绝不越过闸门。
            if (remotePossible && !TryRestore())
            {
                _blocked = true;
                Log.Warn("雷蛇 RACE 会话释放未确认，停止该路径主动查询");
            }
        }
        return _blocked ? new(RazerAttempt.TransportUnknown) : Allowed(Battery) ? result : new(RazerAttempt.NotAttempted);

        RazerPollResult Inside()
        {
            if (!Remote(true)) return new(Allowed(Battery) ? RazerAttempt.NoResponse : RazerAttempt.NotAttempted);
            if (mac)
            {
                var frame = ExchangeRace(6, [1, 0, _profile.BatteryCommand], Battery, (f, seq) =>
                    f.Length >= 15 && f[10] == 6 && f[11] == (0x80 | seq) && f[12] == 0); // protocol-data-exception: RACE 状态机/封装固定字段
                if (frame is null) return new(Allowed(Battery) ? RazerAttempt.NoResponse : RazerAttempt.NotAttempted);
                int millivolts = frame[13] | frame[14] << 8;
                return millivolts is >= 2500 and <= 4500
                    ? new(RazerAttempt.Answered, VoltagePercent(millivolts)) : new(RazerAttempt.NoResponse);
            }
            var reply = CustomerGet(_profile.BatteryCommand, Battery);
            if (reply is not { } level || level > 100)
                return new(Allowed(Battery) ? RazerAttempt.NoResponse : RazerAttempt.NotAttempted);
            // YS-Tech 的 2A 线缆状态曾在插线时仍报 0，先只开放电量。
            return new(RazerAttempt.Answered, level);
        }

        bool TryRestore()
        {
            if (_blocked) return false;
            try { return Remote(false); }
            catch { return false; }
        }

        bool Remote(bool enter)
        {
            var frame = ExchangeRace(0x0E, [2, 0xE1, enter ? (byte)1 : (byte)0], Battery, // protocol-data-exception: RACE 状态机/封装固定字段
                (f, seq) => f.Length >= 13 && f[10] == 0x0E && f[11] == (0x80 | seq) && f[12] == 0, enter); // protocol-data-exception: RACE 状态机/封装固定字段
            return frame is not null;
        }

        int? CustomerGet(byte command, ActiveOperation op)
        {
            var frame = ExchangeRace(8, [3, command, 0, 0], op,
                (f, _) => f.Length >= 14 && f[2] == 8 && f[10] == command && f[11] == 1 && f[12] >= 1
                    && f.Length >= 13 + f[12]);
            return frame?[13];
        }

        byte[]? ExchangeRace(byte group, byte[] body, ActiveOperation op,
            Func<byte[], byte, bool> matches, bool entering = false)
        {
            if (_blocked || !Allowed(op)) return null;
            byte seq = (byte)(_sequence % 127 + 1); _sequence = seq;
            var frame = BuildRaceFrame(mac, group, seq, body);
            var outcome = SendOutput(frame, op);
            if (outcome != HidWriteOutcome.Completed)
            {
                FailedWrite(outcome);
                return null;
            }
            if (entering) remotePossible = true;
            if (!mac)
            {
                if (!Allowed(op)) return null;
                var status = _port.GetInputReport(2, op);
                if (status is null || status.Length != 64 || status[0] != 2 || status[1] != (byte)'O')
                {
                    if (entering && status is { Length: 64 } && status[0] == 2 && status[1] == (byte)'F')
                        remotePossible = false;
                    return null;
                }
            }
            var timer = Stopwatch.StartNew();
            for (int i = 0; i < 16 && Allowed(op) && timer.ElapsedMilliseconds < 1000; i++)
            {
                var data = _port.ReadInput(TimeSpan.FromMilliseconds(Math.Clamp(1000 - timer.ElapsedMilliseconds, 1, 100)));
                if (data is null) continue;
                AppendRace(stream, data, mac);
                while (TakeRace(stream) is { } message)
                    if (matches(message, seq)) return Allowed(op) ? message : null;
            }
            return null;
        }
    }

    private bool AwaitAppMode()
    {
        var timer = Stopwatch.StartNew();
        for (int i = 0; i < 8 && Allowed(Battery) && timer.ElapsedMilliseconds < 800; i++)
        {
            var data = _port.ReadInput(TimeSpan.FromMilliseconds(100));
            if (data is { Length: 64 } && data[0] == 1 && data[1] == 0x40) // protocol-data-exception: RACE 状态机/封装固定字段
                return data[2] == 1 && data[3] == 1;
        }
        return false;
    }

    internal static byte[] BuildRaceFrame(bool mac, byte group, byte sequence, byte[] body)
    {
        int offset = mac ? 3 : 5;
        if (body.Length > 64 - offset - 4) throw new ArgumentOutOfRangeException(nameof(body));
        byte[] packet = new byte[64];
        packet[0] = mac ? (byte)1 : (byte)2;
        packet[1] = 0x80; packet[2] = (byte)(4 + body.Length); // protocol-data-exception: RACE 状态机/封装固定字段
        packet[offset] = 0x50; packet[offset + 1] = 0x41; // protocol-data-exception: RACE 状态机/封装固定字段
        packet[offset + 2] = group; packet[offset + 3] = sequence;
        body.CopyTo(packet, offset + 4);
        if (!mac)
        {
            ushort remainder = 0;
            foreach (byte value in packet)
            {
                remainder ^= (ushort)(value << 8);
                for (int bit = 0; bit < 8; bit++)
                    remainder = (ushort)((remainder << 1) ^ ((remainder & 0x8000) != 0 ? 0x1021 : 0)); // protocol-data-exception: RACE 状态机/封装固定字段
            }
            packet[3] = (byte)remainder; packet[4] = (byte)(remainder >> 8);
        }
        return packet;
    }

    internal static void AppendRace(List<byte> stream, byte[] data, bool mac)
    {
        int offset = mac ? 3 : 2;
        if (data.Length != 64 || data[0] != (mac ? 1 : 2) || (mac && data[1] != 0x80)) return; // protocol-data-exception: RACE 状态机/封装固定字段
        int count = data[offset - 1];
        if (count > data.Length - offset) return;
        if (stream.Count + count > 512) stream.Clear();
        stream.AddRange(data.AsSpan(offset, count).ToArray());
    }

    internal static byte[]? TakeRace(List<byte> stream)
    {
        while (stream.Count >= 2)
        {
            if (stream[0] != 0x50 || stream[1] != 0x49) { stream.RemoveAt(0); continue; } // protocol-data-exception: RACE 状态机/封装固定字段
            if (stream.Count < 10) return null;
            int length = stream[8] | stream[9] << 8;
            if (length > 128) { stream.RemoveAt(0); continue; }
            if (stream.Count < length + 10) return null;
            var result = stream.GetRange(0, length + 10).ToArray();
            stream.RemoveRange(0, length + 10);
            return result;
        }
        return null;
    }

    internal static int VoltagePercent(int millivolts)
    {
        int[] curve = [3300, 3680, 3750, 3790, 3830, 3870, 3910, 3960, 4020, 4080, 4150];
        if (millivolts <= curve[0]) return 0;
        for (int i = 1; i < curve.Length; i++)
            if (millivolts < curve[i])
                return (i - 1) * 10 + (millivolts - curve[i - 1]) * 10 / (curve[i] - curve[i - 1]);
        return 100;
    }
}
