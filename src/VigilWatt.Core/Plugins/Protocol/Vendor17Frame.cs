namespace VigilWatt.Core.Plugins.Protocol;

/// <summary>
/// 功 能： 17 字节厂商查询帧的公共构帧与校验和；不共享各品牌响应解析。
/// 2026/12/21 21:45:00 20211
/// 仅收录逐字节验证等价的 Pulsar / VGN y2 / ATK 电量请求形态。
/// </summary>
internal static class Vendor17Frame
{
    public const byte DefaultReportId = 0x08;
    public const int Length = 17;
    public const byte ChecksumSeed = 0x55;

    public static byte[] Build(byte command, byte reportId = DefaultReportId)
    {
        var frame = new byte[Length];
        frame[0] = reportId;
        frame[1] = command;
        frame[^1] = Checksum(frame);
        return frame;
    }

    public static byte Checksum(ReadOnlySpan<byte> frame)
    {
        int sum = 0;
        for (int i = 0; i < frame.Length - 1; i++) sum += frame[i];
        return (byte)((ChecksumSeed - (sum & 0xFF)) & 0xFF);
    }

    public static byte ChecksumPayload(ReadOnlySpan<byte> payload, byte reportId = DefaultReportId)
    {
        int sum = 0;
        for (int i = 0; i < payload.Length - 1; i++) sum += payload[i];
        return (byte)((ChecksumSeed - reportId - (sum & 0xFF)) & 0xFF);
    }

    public static bool ChecksumPayloadValid(ReadOnlySpan<byte> payload, byte reportId = DefaultReportId)
        => payload.Length == Length - 1
           && payload[^1] == ChecksumPayload(payload, reportId);
}
