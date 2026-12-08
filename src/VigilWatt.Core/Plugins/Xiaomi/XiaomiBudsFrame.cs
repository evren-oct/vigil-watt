namespace VigilWatt.Core.Plugins.Xiaomi;

/// <summary>一帧解出来的内容。Payload 不含帧头/长度/序号/结尾。</summary>
internal readonly record struct BudsFrame(byte Type, byte Opcode, byte Seq, byte[] Payload)
{
    /// <summary>请求类（0x40 位）没有 00 填充；应答类有。</summary>
    public bool IsRequest => (Type & 0x40) != 0;

    public bool IsResponse => !IsRequest;
}

/// <summary>
/// 功 能： 小米/Redmi 耳机 RFCOMM 控制协议的**纯帧编解码**，不碰 socket、不写日志，便于单测。
/// 2026/12/08 18:29:05 home
/// 布局见 docs/hardware/xiaomi-buds.md：FE DC BA | type | opcode | len(2,BE) | [00] | seq | payload | EF。
/// </summary>
internal static class XiaomiBudsFrame
{
    public const byte TypePhoneRequest = 0xC4;
    public const byte TypeResponse = 0x04;
    public const byte TypeEarbudsRequest = 0xC0;
    public const byte TypeEarbudsNotify = 0xC7;

    public const byte OpGetDeviceInfo = 0x02;
    public const byte OpAnc = 0x08;
    public const byte OpGetDeviceRunInfo = 0x09;
    public const byte OpReportStatus = 0x0E;
    public const byte OpAuthChallenge = 0x50;
    public const byte OpAuthConfirm = 0x51;
    public const byte OpNotifyConfig = 0xF4;

    public const byte Trailer = 0xEF;
    public const int HeaderLength = 3;

    /// <summary>
    /// length 字段 = payload 长度 + 1（请求，仅序号）+ 1（应答，多一个 00 填充）。
    /// 这个 +1/+2 的差异是拆分多帧时最容易错的地方。
    /// </summary>
    public static byte[] Build(byte type, byte opcode, byte seq, ReadOnlySpan<byte> payload)
    {
        bool request = (type & 0x40) != 0;
        int length = payload.Length + (request ? 1 : 2);

        var frame = new byte[HeaderLength + 5 + (request ? 0 : 1) + payload.Length + 1];
        int p = 0;
        frame[p++] = 0xFE;
        frame[p++] = 0xDC;
        frame[p++] = 0xBA;
        frame[p++] = type;
        frame[p++] = opcode;
        frame[p++] = (byte)(length >> 8);
        frame[p++] = (byte)(length & 0xFF);
        if (!request) frame[p++] = 0x00;
        frame[p++] = seq;
        payload.CopyTo(frame.AsSpan(p));
        p += payload.Length;
        frame[p] = Trailer;
        return frame;
    }

    public static byte[] BuildPhoneRequest(byte opcode, byte seq, ReadOnlySpan<byte> payload)
        => Build(TypePhoneRequest, opcode, seq, payload);

    public static byte[] BuildResponse(byte opcode, byte seq, ReadOnlySpan<byte> payload)
        => Build(TypeResponse, opcode, seq, payload);

    /// <summary>
    /// 从一次读取到的字节里拆出所有完整帧；不完整的尾巴丢弃（下次读会补上）。
    /// 找不到合法帧时返回空表，调用方据此判定"还没认证"而不是"设备坏了"。
    /// </summary>
    public static List<BudsFrame> ParseStream(ReadOnlySpan<byte> data)
    {
        var frames = new List<BudsFrame>();
        int pos = IndexOfHeader(data, 0);

        while (pos >= 0 && pos + 7 <= data.Length)
        {
            byte type = data[pos + 3];
            byte opcode = data[pos + 4];
            int length = (data[pos + 5] << 8) | data[pos + 6];
            int pad = (type & 0x40) != 0 ? 0 : 1;

            int seqAt = pos + 7 + pad;
            int end = pos + 7 + length;

            // 长度必须自洽、尾巴必须是 EF，否则当垃圾跳过（协议允许一帧里塞多条）。
            if (length < 1 + pad || end >= data.Length || data[end] != Trailer)
            {
                pos = IndexOfHeader(data, pos + 1);
                continue;
            }

            frames.Add(new BudsFrame(type, opcode, data[seqAt], data.Slice(seqAt + 1, end - seqAt - 1).ToArray()));
            pos = IndexOfHeader(data, end + 1);
        }

        return frames;
    }

    private static int IndexOfHeader(ReadOnlySpan<byte> data, int start)
    {
        for (int i = start; i + HeaderLength <= data.Length; i++)
            if (data[i] == 0xFE && data[i + 1] == 0xDC && data[i + 2] == 0xBA)
                return i;
        return -1;
    }
}
