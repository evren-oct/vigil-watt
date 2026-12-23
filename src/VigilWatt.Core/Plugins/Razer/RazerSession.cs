using System.Diagnostics;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Razer;

internal enum RazerAttempt { NotAttempted, Answered, NoResponse, TransportUnknown }

internal readonly record struct RazerPollResult(RazerAttempt Attempt, int? Percent = null,
    ChargingState Charging = ChargingState.Unknown);

internal interface IRazerPort
{
    bool Allows(ActiveOperation operation);
    HidWriteOutcome Feature(byte reportId, byte[] payload, ActiveOperation operation);
    HidWriteOutcome Output(byte[] report, TimeSpan timeout, ActiveOperation operation);
    byte[]? GetFeature(byte reportId, ActiveOperation operation);
    byte[]? ReadInput(TimeSpan timeout);
    byte[]? GetInputReport(byte reportId, ActiveOperation operation) => null;
}

internal sealed class RazerHidPort(HidDeviceHandle handle) : IRazerPort
{
    public bool Allows(ActiveOperation operation) => handle.IsOperationAllowed(operation);
    public HidWriteOutcome Feature(byte reportId, byte[] payload, ActiveOperation operation)
        => handle.SetFeatureDetailed(reportId, payload, operation);
    public HidWriteOutcome Output(byte[] report, TimeSpan timeout, ActiveOperation operation)
        => handle.WriteOutputDetailed(report, timeout, operation).Outcome;
    public byte[]? GetFeature(byte reportId, ActiveOperation operation)
        => handle.GetFeature(reportId, operation);
    public byte[]? ReadInput(TimeSpan timeout) => handle.ReadInput(timeout);
    public byte[]? GetInputReport(byte reportId, ActiveOperation operation) => handle.GetInputReport(reportId, operation);
}

/// <summary>
/// 功 能： 每个 HID 句柄的雷蛇电量/充电事务、交替状态和失败边界。
/// 2026/12/23 15:31:38 agent
/// </summary>
internal sealed partial class RazerSession
{
    private readonly RazerBinding _binding;
    private readonly IRazerPort _port;
    private readonly Action<TimeSpan> _wait;
    private readonly RazerWireProfile _profile;
    private int? _percent;
    private bool? _charging;
    private bool _needsBattery = true;
    private bool _blocked;
    private byte _sequence = (byte)Random.Shared.Next(1, 128);
    public bool Blocked => _blocked;
    private bool _v3Woken;

    public RazerSession(RazerBinding binding, IRazerPort port, Action<TimeSpan>? wait = null)
    {
        _binding = binding;
        _profile = binding.Wire;
        _port = port;
        _wait = wait ?? (duration => Thread.Sleep(duration));
    }

    public RazerPollResult Read(bool probe = false)
    {
        if (_blocked) return new(RazerAttempt.NotAttempted);
        if (_profile.Advanced != RazerAdvancedKind.None)
            return ReadAdvanced();
        bool batteryFirst = probe || !_profile.Alternate || _needsBattery || !_percent.HasValue
            || !Allowed(ActiveOperation.ChargingRead);
        var op = batteryFirst ? ActiveOperation.BatteryRead : ActiveOperation.ChargingRead;
        var reading = Exchange(op);
        if (reading.Attempt != RazerAttempt.Answered)
        {
            if (!batteryFirst || reading.Attempt != RazerAttempt.NotAttempted)
            {
                _needsBattery = true;
                _charging = null;
            }
            return new(reading.Attempt);
        }

        if (batteryFirst)
        {
            _percent = reading.Value;
            _needsBattery = probe && _profile.RepeatBatteryAfterProbe;
            if (_profile.Alternate)
                return new(RazerAttempt.Answered, _percent, ChargingState.Unknown);

            // 可选充电失败不吞掉已经取得的电量。
            var charge = Exchange(ActiveOperation.ChargingRead);
            _charging = charge.Attempt == RazerAttempt.Answered ? charge.Value == 1 : null;
            if (!Allowed(op)) return new(RazerAttempt.NotAttempted);
            return new(RazerAttempt.Answered, _percent,
                charge.Attempt == RazerAttempt.Answered ? Charging() : ChargingState.Unknown);
        }

        if (!Allowed(op)) return new(RazerAttempt.NotAttempted);
        _charging = reading.Value == 1;
        _needsBattery = true;
        return new(RazerAttempt.Answered, null,
            _percent.HasValue ? Charging() : ChargingState.Unknown);
    }

    private ChargingState Charging()
    {
        if (!_percent.HasValue || !_charging.HasValue) return ChargingState.Unknown;
        if (_profile.FullOnlyWhenCharging)
            return _charging.Value
                ? _percent.Value >= 100 ? ChargingState.Full : ChargingState.Charging
                : ChargingState.Discharging;
        return ChargingStateMap.FromChargingFlag(_charging.Value, _percent.Value);
    }

    private bool Allowed(ActiveOperation op) => _binding.Allows(op) && _port.Allows(op);

    private readonly record struct ExchangeResult(RazerAttempt Attempt, int? Value = null);

    private ExchangeResult Exchange(ActiveOperation op)
    {
        if (_blocked || !Allowed(op)) return new(RazerAttempt.NotAttempted);
        return _profile.Transport == RazerTransportKind.SessionOutput
            ? RemoteExchange(op)
            : Query(op);
    }

    private ExchangeResult Query(ActiveOperation op)
    {
        if (!Allowed(op)) return new(RazerAttempt.NotAttempted);
        for (int i = 0; i < _profile.QueryDrainReads && Allowed(op); i++)
            if (_port.ReadInput(TimeSpan.FromMilliseconds(1)) is null) break;
        if (!Allowed(op)) return new(RazerAttempt.NotAttempted);
        byte? sequence = _profile.Sequence switch
        {
            RazerSequenceKind.MediaTek => (byte)(_profile.Request.FixedBytes[2] | (++_sequence & 31)),
            RazerSequenceKind.Feature07 => ++_sequence,
            _ => null,
        };
        var bytes = RazerFrameCodec.BuildQuery(_profile, op, sequence);
        var outcome = _profile.Transport == RazerTransportKind.Feature
            ? _port.Feature(_profile.FeatureReportId, bytes, op)
            : SendOutput(bytes, op);
        if (outcome != HidWriteOutcome.Completed)
        {
            if (FromWrite(outcome) == RazerAttempt.TransportUnknown) _blocked = true;
            return new(FromWrite(outcome));
        }

        if (_profile.InitialDelayMs > 0) _wait(TimeSpan.FromMilliseconds(_profile.InitialDelayMs));
        var timer = Stopwatch.StartNew();
        var window = TimeSpan.FromMilliseconds(_profile.ResponseWindowMs);
        for (int read = 0; read < _profile.MaxReads && timer.Elapsed < window; read++)
        {
            if (!Allowed(op)) return new(RazerAttempt.NotAttempted);
            var remaining = window - timer.Elapsed;
            if (remaining <= TimeSpan.Zero) break;
            var slice = remaining < TimeSpan.FromMilliseconds(_profile.ReadSliceMs)
                ? remaining : TimeSpan.FromMilliseconds(_profile.ReadSliceMs);
            var reply = _profile.Transport == RazerTransportKind.Feature
                ? _port.GetFeature(_profile.FeatureReportId, op)
                : _port.ReadInput(slice);
            if (reply is not null && RazerFrameCodec.Read(_profile, op, reply, sequence) is { } value)
                return Allowed(op) ? new(RazerAttempt.Answered, value) : new(RazerAttempt.NotAttempted);

            // 等待当前事务应答，而非用其它事务号或重复提交。
            if (_profile.Transport == RazerTransportKind.Feature && read + 1 < _profile.MaxReads)
                _wait(slice);
        }
        return new(RazerAttempt.NoResponse);
    }

    private ExchangeResult RemoteExchange(ActiveOperation op)
    {
        bool entered = false;
        bool cleanupFailed = false;
        ExchangeResult result;
        try
        {
            result = Inside();
        }
        finally
        {
            // 解除会话同样不能越过撤销/隔离；失败后不在本句柄继续发帧。
            if (entered && !TryLeaveRemote(op))
            {
                cleanupFailed = true;
                _blocked = true;
                Log.Warn("雷蛇 PA 会话释放未确认，本句柄停止主动查询");
            }
        }
        return cleanupFailed ? new(RazerAttempt.TransportUnknown) : result;

        ExchangeResult Inside()
        {
            for (int i = 0; i < _profile.DrainReads && Allowed(op); i++)
                if (_port.ReadInput(TimeSpan.FromMilliseconds(_profile.DrainSliceMs)) is null) break;
            for (int i = 0; i < _profile.WakeCount; i++)
            {
                var outcome = SendOutput(RazerFrameCodec.BuildRemoteMode(_profile, true), op);
                if (outcome != HidWriteOutcome.Completed)
                {
                    if (FromWrite(outcome) == RazerAttempt.TransportUnknown) _blocked = true;
                    return new(FromWrite(outcome));
                }
                entered = true;
                _wait(TimeSpan.FromMilliseconds(_profile.WakeGapMs));
            }
            return Query(op);
        }
    }

    private bool TryLeaveRemote(ActiveOperation op)
    {
        if (_blocked) return false;
        try { return SendOutput(RazerFrameCodec.BuildRemoteMode(_profile, false), op) == HidWriteOutcome.Completed; }
        catch { return false; }
    }

    private HidWriteOutcome SendOutput(byte[] bytes, ActiveOperation op)
        => Allowed(op) ? _port.Output(bytes, TimeSpan.FromMilliseconds(_profile.WriteTimeoutMs), op)
            : HidWriteOutcome.NotAttempted;

    private static RazerAttempt FromWrite(HidWriteOutcome outcome)
        => outcome is HidWriteOutcome.InFlightUnknown or HidWriteOutcome.Quarantined
            ? RazerAttempt.TransportUnknown : RazerAttempt.NotAttempted;
}
