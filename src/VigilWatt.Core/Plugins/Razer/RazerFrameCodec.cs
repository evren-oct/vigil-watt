using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Razer;

internal enum RazerTransportKind { Feature, Output, SessionOutput }
internal enum RazerAdvancedKind { None, Avnera, V3, RaceYs, RaceMac }
internal enum RazerSequenceKind { None, MediaTek, Feature07 }
internal enum RazerBatteryScale { Floor255, Round255, Direct }

internal sealed record RazerChecksum(int Offset, int Start, int EndExclusive);

internal sealed record RazerFrameLayout
{
    public required int Length { get; init; }
    public required int CommandOffset { get; init; }
    public required Dictionary<int, byte> FixedBytes { get; init; }
    public int ValueOffset { get; init; } = -1;
    public RazerChecksum? Checksum { get; init; }

    public void Validate(bool response)
    {
        bool InRange(int n) => n >= 0 && n < Length;
        if (Length <= 0 || Length > 2048 || !InRange(CommandOffset)
            || FixedBytes.Keys.Any(i => !InRange(i) || i == CommandOffset)
            || (response && (!InRange(ValueOffset) || ValueOffset == CommandOffset || FixedBytes.ContainsKey(ValueOffset))))
            throw new InvalidOperationException("Razer 帧布局非法");
        if (Checksum is { } c && (!InRange(c.Offset) || c.Start < 0 || c.Start >= c.EndExclusive
            || c.EndExclusive > Length || (c.Offset >= c.Start && c.Offset < c.EndExclusive)
            || c.Offset == CommandOffset || FixedBytes.ContainsKey(c.Offset) || c.Offset == ValueOffset))
            throw new InvalidOperationException("Razer 校验布局非法");
    }
}

internal sealed record RazerWireProfile
{
    public required RazerTransportKind Transport { get; init; }
    public bool FastDiscovery { get; init; }
    public RazerAdvancedKind Advanced { get; init; }
    public RazerSequenceKind Sequence { get; init; }
    public int MinPollIntervalMs { get; init; }
    public int BatteryPadding { get; init; }
    public bool AlternateChecksumWithReportId { get; init; }
    public byte? AlternateReplyDomain { get; init; }
    public int[] V3WakeCommands { get; init; } = [];
    public byte V3WakeDomain { get; init; }
    public string? RadioGroup { get; init; }
    public int CountOffset { get; init; } = -1;
    public int MaxCount { get; init; } = 48;
    public bool RequireMediaTekCount { get; init; }
    public int? CablePeerPid { get; init; }
    public bool FeatureOnly { get; init; }
    public bool PreferHidProduct { get; init; }
    public bool RequireUniqueCollection { get; init; }
    public int? RequestTransactionOffset { get; init; }
    public int? ResponseTransactionOffset { get; init; }
    public bool Alternate { get; init; }
    public bool RepeatBatteryAfterProbe { get; init; }
    public int MinPercent { get; init; }
    public bool RejectBelowMinimum { get; init; }
    public required RazerBatteryScale Scale { get; init; }
    public bool ChargeNonzero { get; init; }
    public bool FullOnlyWhenCharging { get; init; }
    public byte FeatureReportId { get; init; }
    public required byte BatteryCommand { get; init; }
    public required byte ChargingCommand { get; init; }
    public int InitialDelayMs { get; init; }
    public required int ResponseWindowMs { get; init; }
    public required int ReadSliceMs { get; init; }
    public required int MaxReads { get; init; }
    public required int WriteTimeoutMs { get; init; }
    public required RazerFrameLayout Request { get; init; }
    public required RazerFrameLayout Response { get; init; }
    public RazerFrameLayout? RemoteMode { get; init; }
    public int WakeCount { get; init; }
    public int WakeGapMs { get; init; }
    public int QueryDrainReads { get; init; }
    public int DrainReads { get; init; }
    public int DrainSliceMs { get; init; }

    public RazerWireProfile WithFeatureTransaction(byte transaction, int waitMs)
    {
        if (Transport != RazerTransportKind.Feature || !RequestTransactionOffset.HasValue || !ResponseTransactionOffset.HasValue)
            throw new InvalidOperationException("Razer 协议族未声明事务号位置");
        var requestBytes = new Dictionary<int, byte>(Request.FixedBytes) { [RequestTransactionOffset.Value] = transaction };
        var responseBytes = new Dictionary<int, byte>(Response.FixedBytes) { [ResponseTransactionOffset.Value] = transaction };
        return this with
        {
            Request = Request with { FixedBytes = requestBytes },
            Response = Response with { FixedBytes = responseBytes },
            InitialDelayMs = waitMs,
        };
    }

    public void Validate()
    {
        Request.Validate(response: false);
        Response.Validate(response: true);
        if (RequestTransactionOffset.HasValue != ResponseTransactionOffset.HasValue
            || (RequestTransactionOffset is { } requestOffset
                && (Transport != RazerTransportKind.Feature
                    || !Request.FixedBytes.TryGetValue(requestOffset, out var requestTransaction)
                    || !Response.FixedBytes.TryGetValue(ResponseTransactionOffset!.Value, out var responseTransaction)
                    || requestTransaction != responseTransaction)))
            throw new InvalidOperationException("Razer 事务号布局非法");
        RemoteMode?.Validate(response: false);
        if ((BatteryCommand == ChargingCommand && Advanced != RazerAdvancedKind.Avnera) || MinPercent is < 0 or > 100
            || ResponseWindowMs is <= 0 or > 5000 || ReadSliceMs is <= 0 or > 1000
            || MaxReads is <= 0 or > 100 || WriteTimeoutMs is <= 0 or > 1000
            || MinPollIntervalMs is < 0 or > 1800000 || BatteryPadding is < 0 or > 1
            || (CountOffset != -1 && (CountOffset < 0 || CountOffset >= Response.Length || MaxCount is < 1 or > 52))
            || (Advanced != RazerAdvancedKind.None && (FastDiscovery || MinPollIntervalMs < 60000))
            || (Advanced == RazerAdvancedKind.V3 && (MinPollIntervalMs < 300000 || V3WakeCommands.Length != 2 || V3WakeCommands.Any(x => x is < 0 or > 255) || WakeGapMs <= 0))
            || (Advanced != RazerAdvancedKind.V3 && V3WakeCommands.Length != 0)
            || (Advanced == RazerAdvancedKind.Avnera && (Transport != RazerTransportKind.Feature || FeatureReportId != 255))
            || ((Advanced is RazerAdvancedKind.RaceYs or RazerAdvancedKind.RaceMac or RazerAdvancedKind.V3) && Transport != RazerTransportKind.Output)
            || (Sequence == RazerSequenceKind.MediaTek && Transport != RazerTransportKind.Output)
            || (Sequence == RazerSequenceKind.Feature07 && (Transport != RazerTransportKind.Feature || FeatureReportId != 7))
            || InitialDelayMs is < 0 or > 500 || WakeGapMs is < 0 or > 500
            || QueryDrainReads is < 0 or > 16 || DrainReads is < 0 or > 16 || DrainSliceMs is < 0 or > 50
            || (DrainReads > 0 && DrainSliceMs == 0)
            || (Transport == RazerTransportKind.SessionOutput
                ? RemoteMode is null || WakeCount is < 1 or > 2 || RemoteMode.Length != Request.Length
                : RemoteMode is not null || WakeCount != 0)
            || (Transport == RazerTransportKind.Feature
                ? Response.Length != Request.Length + 1
                : Response.Length != Request.Length || FeatureOnly))
            throw new InvalidOperationException("Razer 协议参数非法");
    }
}

/// <summary>
/// 功 能： 仅构造及解析雷蛇已登记电量/充电与 PA 查询会话帧。
/// 2026/12/23 15:31:38 agent
/// </summary>
internal static class RazerFrameCodec
{
    public static byte Command(RazerWireProfile profile, ActiveOperation operation) => operation switch
    {
        ActiveOperation.BatteryRead => profile.BatteryCommand,
        ActiveOperation.ChargingRead => profile.ChargingCommand,
        _ => throw new ArgumentOutOfRangeException(nameof(operation)),
    };

    public static byte[] BuildQuery(RazerWireProfile profile, ActiveOperation operation, byte? sequence = null)
    {
        if (profile.Sequence != RazerSequenceKind.None && !sequence.HasValue) throw new ArgumentException("Razer 事务序号必需", nameof(sequence));
        var bytes = Build(profile.Request, Command(profile, operation));
        if (sequence.HasValue)
        {
            int offset = profile.Sequence == RazerSequenceKind.Feature07 ? 1 : 2;
            bytes[offset] = sequence.Value;
        }
        if (profile.BatteryPadding != 0 && operation == ActiveOperation.BatteryRead)
            bytes[6] += (byte)profile.BatteryPadding;
        if (profile.Request.Checksum is { } checksum) bytes[checksum.Offset] = Xor(bytes, checksum);
        return bytes;
    }

    public static byte[] BuildV3Wake(RazerWireProfile profile, int index)
    {
        if (profile.Advanced != RazerAdvancedKind.V3) throw new InvalidOperationException("非 V3 查询");
        var frame = Build(profile.Request, (byte)profile.V3WakeCommands[index]);
        frame[9] = profile.V3WakeDomain;
        if (profile.Request.Checksum is { } checksum) frame[checksum.Offset] = Xor(frame, checksum);
        return frame;
    }

    public static byte[] BuildRemoteMode(RazerWireProfile profile, bool enter)
        => Build(profile.RemoteMode ?? throw new InvalidOperationException("非 PA 会话"), enter ? (byte)1 : (byte)0);

    private static byte[] Build(RazerFrameLayout layout, byte command)
    {
        var bytes = new byte[layout.Length];
        foreach (var (offset, value) in layout.FixedBytes)
            bytes[offset] = value;
        bytes[layout.CommandOffset] = command;
        if (layout.Checksum is { } c) bytes[c.Offset] = Xor(bytes, c);
        return bytes;
    }

    public static int? Read(RazerWireProfile profile, ActiveOperation operation, ReadOnlySpan<byte> frame, byte? sequence = null)
    {
        var layout = profile.Response;
        if (profile.Sequence != RazerSequenceKind.None && !sequence.HasValue) return null;
        if (frame.Length != layout.Length || frame[layout.CommandOffset] != Command(profile, operation))
            return null;
        foreach (var (offset, expected) in layout.FixedBytes)
            if (frame[offset] != expected
                && !(offset == 9 && profile.AlternateReplyDomain == frame[offset])) return null;
        if (sequence.HasValue && frame[2] != sequence.Value) return null;
        if (layout.Checksum is { } c)
        {
            byte checksum = Xor(frame, c);
            if (frame[c.Offset] != checksum
                && !(profile.AlternateChecksumWithReportId && frame[c.Offset] == (checksum ^ frame[0]))) return null;
        }
        if (profile.CountOffset >= 0)
        {
            int min = profile.Sequence == RazerSequenceKind.Feature07 && operation == ActiveOperation.BatteryRead ? 2 : 1;
            int count = frame[profile.CountOffset];
            if (count < min || count > profile.MaxCount) return null;
            if (profile.RequireMediaTekCount && frame[6] != count + 4) return null;
        }

        int raw = frame[layout.ValueOffset];
        if (operation == ActiveOperation.ChargingRead)
            return profile.ChargeNonzero ? (raw == 0 ? 0 : 1) : raw <= 1 ? raw : null;
        int? percent = profile.Scale switch
        {
            RazerBatteryScale.Floor255 => raw * 100 / 255,
            RazerBatteryScale.Round255 => (raw * 100 + 127) / 255,
            RazerBatteryScale.Direct => raw <= 100 ? raw : null,
            _ => null,
        };
        return profile.RejectBelowMinimum && percent < profile.MinPercent ? null : percent;
    }

    private static byte Xor(ReadOnlySpan<byte> bytes, RazerChecksum checksum)
    {
        byte value = 0;
        for (int i = checksum.Start; i < checksum.EndExclusive; i++) value ^= bytes[i];
        return value;
    }
}
