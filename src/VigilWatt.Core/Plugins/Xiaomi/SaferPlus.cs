namespace VigilWatt.Core.Plugins.Xiaomi;

/// <summary>
/// 功 能： 小米/Redmi 耳机认证用的 SAFER+（128 位密钥、8 轮），纯算法、零 I/O，便于单测。
/// 2026/12/08 18:26:41 home
/// 耳机认证前对一切请求静默，所以这个算法错一个字节 = 整台设备读不到电量；用真机挑战/应答样本回归。
/// </summary>
internal static class SaferPlus
{
    public const int BlockSize = 16;

    /// <summary>固定明文块：耳机只认这一块在**它自己的挑战**下加密后的结果，换块即失败。</summary>
    private static readonly byte[] Seq =
    {
        0x11, 0x22, 0x33, 0x33, 0x22, 0x11, 0x11, 0x22,
        0x33, 0x33, 0x22, 0x11, 0x11, 0x22, 0x33, 0x33,
    };

    /// <summary>字节 i 的位为 1 → 该位置走 XOR/exp，为 0 → 走加法/log。SAFER+ 的固定掩码，不能改。</summary>
    private const int Pattern = 0x9999;

    /// <summary>
    /// 线性层系数（16×16）。SAFER+ 规范用四层 PHT + Armenian shuffle 表达，
    /// 展开后就是这张乘法表——直接查表比复现变换链少踩坑。
    /// </summary>
    private static readonly byte[,] Coefficients =
    {
        { 2, 1, 1, 1, 4, 2, 1, 1, 2, 2, 4, 2, 4, 4, 16, 8 },
        { 2, 1, 1, 1, 4, 2, 1, 1, 1, 1, 2, 1, 2, 2, 8, 4 },
        { 1, 1, 4, 2, 2, 2, 4, 2, 16, 8, 4, 4, 2, 1, 1, 1 },
        { 1, 1, 4, 2, 1, 1, 2, 1, 8, 4, 2, 2, 2, 1, 1, 1 },
        { 16, 8, 2, 2, 4, 2, 4, 4, 1, 1, 4, 2, 1, 1, 2, 1 },
        { 8, 4, 1, 1, 2, 1, 2, 2, 1, 1, 4, 2, 1, 1, 2, 1 },
        { 2, 2, 4, 2, 4, 4, 16, 8, 2, 1, 1, 1, 4, 2, 1, 1 },
        { 1, 1, 2, 1, 2, 2, 8, 4, 2, 1, 1, 1, 4, 2, 1, 1 },
        { 4, 2, 4, 4, 16, 8, 2, 2, 1, 1, 2, 1, 1, 1, 4, 2 },
        { 2, 1, 2, 2, 8, 4, 1, 1, 1, 1, 2, 1, 1, 1, 4, 2 },
        { 4, 4, 16, 8, 1, 1, 2, 1, 4, 2, 1, 1, 4, 2, 2, 2 },
        { 2, 2, 8, 4, 1, 1, 2, 1, 4, 2, 1, 1, 2, 1, 1, 1 },
        { 1, 1, 2, 1, 1, 1, 4, 2, 4, 4, 16, 8, 2, 2, 4, 2 },
        { 1, 1, 2, 1, 1, 1, 4, 2, 2, 2, 8, 4, 1, 1, 2, 1 },
        { 4, 2, 1, 1, 2, 1, 1, 1, 4, 2, 2, 2, 16, 8, 4, 4 },
        { 4, 2, 1, 1, 2, 1, 1, 1, 2, 1, 1, 1, 8, 4, 2, 2 },
    };

    /// <summary>exp[i] = 45^i mod 257，再截成字节；45^128 mod 257 = 256 → 截出 0，正是规范要的特例。</summary>
    private static readonly byte[] Exp = BuildExp();

    /// <summary>log 是 exp 的逆：log(0)=128、log(1)=0。写错这两个值握手会**静默失败**（设备不报错，只是不理你）。</summary>
    private static readonly byte[] Log = BuildLog();

    private static readonly byte[,] Bias = BuildBias();

    private static byte[] BuildExp()
    {
        var table = new byte[256];
        int value = 1;
        for (int i = 0; i < 256; i++)
        {
            table[i] = (byte)(value & 0xFF);
            value = value * 45 % 257;
        }
        return table;
    }

    private static byte[] BuildLog()
    {
        var table = new byte[256];
        table[0] = 128;
        for (int i = 1; i < 256; i++)
        {
            int value = Pow45(i);
            if (value != 256) table[value] = (byte)(i & 0xFF);
        }
        return table;
    }

    private static byte[,] BuildBias()
    {
        var table = new byte[BlockSize, BlockSize];
        for (int i = 0; i < BlockSize; i++)
            for (int j = 0; j < BlockSize; j++)
                table[i, j] = (byte)(Pow45(Pow45(17 * (i + 2) + (j + 1)) % 256) & 0xFF);
        return table;
    }

    /// <summary>45^exponent mod 257。指数最大约 305，循环累乘足够快，且只在静态初始化时跑。</summary>
    private static int Pow45(int exponent)
    {
        int result = 1;
        for (int k = 0; k < exponent; k++) result = result * 45 % 257;
        return result;
    }

    private static bool UsesXor(int index) => (Pattern & (1 << index)) != 0;

    /// <summary>密钥寄存器左旋 **3** 位。写成 5 位是公开实现里最常见的错——握手会失败且没有任何报错。</summary>
    private static byte RotateLeft3(byte value) => (byte)(((value << 3) | (value >> 5)) & 0xFF);

    private static byte[][] KeySchedule(byte[] key)
    {
        var first = (byte[])key.Clone();
        first[15] ^= 6;

        var register = new byte[17];
        Array.Copy(first, register, BlockSize);
        foreach (var b in first) register[16] ^= b;

        var keys = new byte[17][];
        keys[0] = first;
        for (int keyIndex = 1; keyIndex < 17; keyIndex++)
        {
            for (int i = 0; i < register.Length; i++) register[i] = RotateLeft3(register[i]);
            var subkey = new byte[BlockSize];
            for (int i = 0; i < BlockSize; i++)
                subkey[i] = (byte)((register[(keyIndex + i) % 17] + Bias[keyIndex - 1, i]) & 0xFF);
            keys[keyIndex] = subkey;
        }
        return keys;
    }

    /// <summary>正向混合：位为 1 走 XOR，为 0 走模 256 加法。</summary>
    private static byte[] CombineForward(byte[] block, byte[] other)
    {
        var result = new byte[BlockSize];
        for (int i = 0; i < BlockSize; i++)
            result[i] = UsesXor(i) ? (byte)(block[i] ^ other[i]) : (byte)((block[i] + other[i]) & 0xFF);
        return result;
    }

    /// <summary>
    /// 反向混合：位为 1 走加法、为 0 走 XOR。
    /// **方向与 <see cref="CombineForward"/> 相反是规范要求**，不是笔误——这里抄错同样只表现为静默失败。
    /// </summary>
    private static byte[] CombineReverse(byte[] block, byte[] other)
    {
        var result = new byte[BlockSize];
        for (int i = 0; i < BlockSize; i++)
            result[i] = UsesXor(i) ? (byte)((block[i] + other[i]) & 0xFF) : (byte)(block[i] ^ other[i]);
        return result;
    }

    /// <summary>加密一个 16 字节块。</summary>
    public static byte[] Encrypt(byte[] plaintext, byte[] key)
    {
        if (plaintext.Length != BlockSize || key.Length != BlockSize)
            throw new ArgumentException("SAFER+ 只处理 16 字节块与 16 字节密钥");

        var keys = KeySchedule(key);
        var block = (byte[])plaintext.Clone();

        for (int round = 0; round < 8; round++)
        {
            // 第 3 轮（下标 2）前把明文再混进来一次，规范如此。
            if (round == 2) block = CombineForward(block, plaintext);

            block = CombineForward(block, keys[2 * round]);

            for (int i = 0; i < BlockSize; i++)
                block[i] = UsesXor(i) ? Exp[block[i]] : Log[block[i]];

            block = CombineReverse(block, keys[2 * round + 1]);

            var next = new byte[BlockSize];
            for (int i = 0; i < BlockSize; i++)
            {
                int sum = 0;
                for (int j = 0; j < BlockSize; j++) sum += Coefficients[i, j] * block[j];
                next[i] = (byte)(sum & 0xFF);
            }
            block = next;
        }

        return CombineForward(block, keys[16]);
    }

    /// <summary>对耳机发来的 16 字节挑战给出应答：固定明文用自己的挑战当密钥加密。</summary>
    public static byte[] ChallengeResponse(ReadOnlySpan<byte> challenge)
        => Encrypt(Seq, challenge.ToArray());
}
