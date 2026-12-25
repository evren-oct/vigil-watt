using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;

namespace VigilWatt.Core.DeviceIcons;

public enum DeviceIconImageFormat
{
    Png,
    Ico,
}

public sealed record DeviceIconImageStructure(
    DeviceIconImageFormat Format,
    int Width,
    int Height,
    int FrameIndex,
    int FrameCount);

public sealed record StagedDeviceIcon(
    string AssetId,
    byte[] CanonicalPng,
    int SourceWidth,
    int SourceHeight);

/// <summary>源图上的正方形裁剪区域，坐标与边长均为源图像素。</summary>
public readonly record struct DeviceIconCrop(int X, int Y, int Size)
{
    public static DeviceIconCrop DefaultFor(int width, int height)
    {
        int size = Math.Min(width, height);
        return new DeviceIconCrop((width - size) / 2, (height - size) / 2, size);
    }
}

/// <summary>
/// 功 能： 校验 PNG/ICO 结构，生成 256 像素规范化 RGBA PNG 并执行严格 Alpha 着色。
/// 2026/12/19 18:40:00 20211
/// </summary>
public static class DeviceIconImageCodec
{
    public const int NormalizedSize = 256;
    public const int MaxInputBytes = 5 * 1024 * 1024;
    public const int MaxDimension = 4096;
    public const int MaxPixels = 4096 * 4096;
    /// <summary>解码后的工作图长边上限：源图再大也只保留这么多像素，内存有界且远大于 256 输出。</summary>
    public const int MaxWorkingDimension = 2048;
    public const int MaxIcoFrames = 32;
    public const int MaxPreviewDimension = 512;

    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];

    public static DeviceIconImageStructure Inspect(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0 || bytes.Length > MaxInputBytes)
            throw new InvalidDataException("图标文件为空或超过 5 MB。");
        if (bytes.StartsWith(PngSignature)) return InspectPng(bytes);
        if (bytes.Length >= 6 && bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 1 && bytes[3] == 0)
            return InspectIco(bytes);
        throw new InvalidDataException("只支持静态 PNG 或 ICO。");
    }

    /// <summary>整图等比缩放居中，非正方形留透明边（未裁剪时的旧行为）。</summary>
    public static byte[] NormalizeToRgba(byte[] bgra, int width, int height)
    {
        ValidatePixels(width, height);
        if (bgra.Length != width * height * 4)
            throw new InvalidDataException("解码后的像素长度与尺寸不一致。");

        double scale = Math.Min(
            (double)NormalizedSize / width,
            (double)NormalizedSize / height);
        int drawWidth = Math.Max(1, (int)Math.Round(width * scale));
        int drawHeight = Math.Max(1, (int)Math.Round(height * scale));
        int offsetX = (NormalizedSize - drawWidth) / 2;
        int offsetY = (NormalizedSize - drawHeight) / 2;
        var output = new byte[NormalizedSize * NormalizedSize * 4];

        for (int y = 0; y < drawHeight; y++)
        {
            double sourceY = (y + 0.5) * height / drawHeight - 0.5;
            for (int x = 0; x < drawWidth; x++)
            {
                double sourceX = (x + 0.5) * width / drawWidth - 0.5;
                var pixel = SamplePremultiplied(bgra, width, height, sourceX, sourceY,
                    0, 0, width - 1, height - 1);
                int target = ((offsetY + y) * NormalizedSize + offsetX + x) * 4;
                output[target] = pixel.R;
                output[target + 1] = pixel.G;
                output[target + 2] = pixel.B;
                output[target + 3] = pixel.A;
            }
        }
        return output;
    }

    /// <summary>把裁剪区域直接铺满 256×256，不再留透明边。</summary>
    public static byte[] NormalizeToRgba(byte[] bgra, int width, int height, DeviceIconCrop crop)
    {
        ValidatePixels(width, height);
        if (bgra.Length != width * height * 4)
            throw new InvalidDataException("解码后的像素长度与尺寸不一致。");
        if (crop.Size <= 0 || crop.X < 0 || crop.Y < 0 ||
            crop.X > width - crop.Size || crop.Y > height - crop.Size)
            throw new InvalidDataException("裁剪区域超出图片范围。");

        int maxX = crop.X + crop.Size - 1;
        int maxY = crop.Y + crop.Size - 1;
        var output = new byte[NormalizedSize * NormalizedSize * 4];
        for (int y = 0; y < NormalizedSize; y++)
        {
            double sourceY = crop.Y + (y + 0.5) * crop.Size / NormalizedSize - 0.5;
            for (int x = 0; x < NormalizedSize; x++)
            {
                double sourceX = crop.X + (x + 0.5) * crop.Size / NormalizedSize - 0.5;
                var pixel = SamplePremultiplied(bgra, width, height, sourceX, sourceY,
                    crop.X, crop.Y, maxX, maxY);
                int target = (y * NormalizedSize + x) * 4;
                output[target] = pixel.R;
                output[target + 1] = pixel.G;
                output[target + 2] = pixel.B;
                output[target + 3] = pixel.A;
            }
        }
        return output;
    }

    public static byte[] EncodePng(byte[] rgba)
    {
        int expected = NormalizedSize * NormalizedSize * 4;
        if (rgba.Length != expected)
            throw new ArgumentException("规范化 PNG 必须是 256×256 RGBA。", nameof(rgba));
        return EncodePngCore(rgba, NormalizedSize, NormalizedSize, CompressionLevel.SmallestSize);
    }

    /// <summary>任意合法尺寸的 RGBA PNG，用于裁剪编辑器的源图预览。</summary>
    public static byte[] EncodePng(byte[] rgba, int width, int height)
    {
        ValidatePixels(width, height);
        if (rgba.Length != width * height * 4)
            throw new ArgumentException("RGBA 长度与尺寸不一致。", nameof(rgba));
        return EncodePngCore(rgba, width, height, CompressionLevel.SmallestSize);
    }

    /// <summary>把解码后的 BGRA 源图缩到预览尺寸并编码为 PNG；只用于界面显示，不参与规范化。</summary>
    public static byte[] CreatePreviewPng(
        byte[] bgra, int width, int height, int maxDimension = MaxPreviewDimension)
    {
        ValidatePixels(width, height);
        if (bgra.Length != width * height * 4)
            throw new InvalidDataException("解码后的像素长度与尺寸不一致。");

        int limit = Math.Clamp(maxDimension, 1, MaxDimension);
        double scale = Math.Min(1d, (double)limit / Math.Max(width, height));
        int previewWidth = Math.Max(1, (int)Math.Round(width * scale));
        int previewHeight = Math.Max(1, (int)Math.Round(height * scale));
        var rgba = new byte[previewWidth * previewHeight * 4];
        for (int y = 0; y < previewHeight; y++)
        {
            double sourceY = (y + 0.5) * height / previewHeight - 0.5;
            for (int x = 0; x < previewWidth; x++)
            {
                double sourceX = (x + 0.5) * width / previewWidth - 0.5;
                var pixel = SamplePremultiplied(bgra, width, height, sourceX, sourceY,
                    0, 0, width - 1, height - 1);
                int target = (y * previewWidth + x) * 4;
                rgba[target] = pixel.R;
                rgba[target + 1] = pixel.G;
                rgba[target + 2] = pixel.B;
                rgba[target + 3] = pixel.A;
            }
        }
        return EncodePngCore(rgba, previewWidth, previewHeight, CompressionLevel.Fastest);
    }

    private static byte[] EncodePngCore(byte[] rgba, int width, int height, CompressionLevel level)
    {
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, level, leaveOpen: true))
        {
            for (int y = 0; y < height; y++)
            {
                zlib.WriteByte(0);
                zlib.Write(rgba, y * width * 4, width * 4);
            }
        }

        using var png = new MemoryStream();
        png.Write(PngSignature);
        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        header[8] = 8;
        header[9] = 6;
        WriteChunk(png, "IHDR", header);
        WriteChunk(png, "IDAT", compressed.GetBuffer().AsSpan(0, checked((int)compressed.Length)));
        WriteChunk(png, "IEND", []);
        return png.ToArray();
    }

    public static string Hash(ReadOnlySpan<byte> canonicalPng) =>
        Convert.ToHexString(SHA256.HashData(canonicalPng)).ToLowerInvariant();

    public static byte[] Tint(byte[] rgba, byte red, byte green, byte blue)
    {
        if (rgba.Length % 4 != 0)
            throw new ArgumentException("RGBA 长度必须是 4 的倍数。", nameof(rgba));
        var output = new byte[rgba.Length];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            byte alpha = rgba[i + 3];
            if (alpha == 0) continue;
            output[i] = red;
            output[i + 1] = green;
            output[i + 2] = blue;
            output[i + 3] = alpha;
        }
        return output;
    }

    private static DeviceIconImageStructure InspectPng(ReadOnlySpan<byte> bytes)
    {
        int offset = PngSignature.Length;
        bool sawHeader = false, sawData = false, sawEnd = false;
        int width = 0, height = 0;
        while (offset < bytes.Length)
        {
            if (bytes.Length - offset < 12)
                throw new InvalidDataException("PNG 块头不完整。");
            uint length = BinaryPrimitives.ReadUInt32BigEndian(bytes[offset..]);
            if (length > int.MaxValue || offset + 12L + length > bytes.Length)
                throw new InvalidDataException("PNG 块长度越界。");
            string type = System.Text.Encoding.ASCII.GetString(bytes.Slice(offset + 4, 4));
            var data = bytes.Slice(offset + 8, checked((int)length));
            uint expectedCrc = BinaryPrimitives.ReadUInt32BigEndian(
                bytes.Slice(offset + 8 + checked((int)length), 4));
            if (Crc32(bytes.Slice(offset + 4, 4 + checked((int)length))) != expectedCrc)
                throw new InvalidDataException($"PNG {type} 块 CRC 错误。");

            if (type is "acTL" or "fcTL" or "fdAT")
                throw new InvalidDataException("不支持动画 PNG。");
            if (!sawHeader)
            {
                if (type != "IHDR" || data.Length != 13)
                    throw new InvalidDataException("PNG 缺少合法 IHDR。");
                width = checked((int)BinaryPrimitives.ReadUInt32BigEndian(data));
                height = checked((int)BinaryPrimitives.ReadUInt32BigEndian(data[4..]));
                ValidatePixels(width, height);
                sawHeader = true;
            }
            else if (type == "IHDR")
            {
                throw new InvalidDataException("PNG 包含重复 IHDR。");
            }
            if (type == "IDAT") sawData = true;
            offset += 12 + checked((int)length);
            if (type == "IEND")
            {
                if (length != 0) throw new InvalidDataException("PNG IEND 长度错误。");
                sawEnd = true;
                break;
            }
        }
        if (!sawHeader || !sawData || !sawEnd || offset != bytes.Length)
            throw new InvalidDataException("PNG 块结构不完整或含尾随数据。");
        return new DeviceIconImageStructure(DeviceIconImageFormat.Png, width, height, 0, 1);
    }

    private static DeviceIconImageStructure InspectIco(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 22) throw new InvalidDataException("ICO 文件过短。");
        int count = BinaryPrimitives.ReadUInt16LittleEndian(bytes[4..]);
        if (count is < 1 or > MaxIcoFrames)
            throw new InvalidDataException("ICO 帧数不在 1~32 范围内。");
        int directoryEnd = 6 + count * 16;
        if (directoryEnd > bytes.Length) throw new InvalidDataException("ICO 目录越界。");

        int selected = -1, bestArea = -1, bestBits = -1, selectedW = 0, selectedH = 0;
        for (int index = 0; index < count; index++)
        {
            int at = 6 + index * 16;
            int width = bytes[at] == 0 ? 256 : bytes[at];
            int height = bytes[at + 1] == 0 ? 256 : bytes[at + 1];
            int bits = BinaryPrimitives.ReadUInt16LittleEndian(bytes[(at + 6)..]);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(at + 8)..]);
            uint offset = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(at + 12)..]);
            if (width > MaxDimension || height > MaxDimension || width * height > MaxPixels)
                throw new InvalidDataException("ICO 目录声明的尺寸超限。");
            if (size == 0 || offset < directoryEnd || (long)offset + size > bytes.Length)
                throw new InvalidDataException("ICO 图像偏移或长度越界。");
            int area = width * height;
            if (area > bestArea || area == bestArea && (bits > bestBits ||
                bits == bestBits && (selected < 0 || index < selected)))
            {
                selected = index;
                bestArea = area;
                bestBits = bits;
                selectedW = width;
                selectedH = height;
            }
        }
        return new DeviceIconImageStructure(
            DeviceIconImageFormat.Ico, selectedW, selectedH, selected, count);
    }

    private static (byte R, byte G, byte B, byte A) SamplePremultiplied(
        byte[] bgra, int width, int height, double x, double y,
        int minX, int minY, int maxX, int maxY)
    {
        // 插值邻域限制在调用方给的范围内：裁剪时不能把裁区外的透明像素混进来
        int x0 = Math.Clamp((int)Math.Floor(x), minX, maxX);
        int y0 = Math.Clamp((int)Math.Floor(y), minY, maxY);
        int x1 = Math.Min(maxX, x0 + 1);
        int y1 = Math.Min(maxY, y0 + 1);
        double fx = Math.Clamp(x - x0, 0, 1);
        double fy = Math.Clamp(y - y0, 0, 1);
        double[] result = new double[4];
        Accumulate(x0, y0, (1 - fx) * (1 - fy));
        Accumulate(x1, y0, fx * (1 - fy));
        Accumulate(x0, y1, (1 - fx) * fy);
        Accumulate(x1, y1, fx * fy);
        double alpha = result[3];
        if (alpha <= 0) return default;
        return (
            (byte)Math.Clamp(Math.Round(result[0] * 255 / alpha), 0, 255),
            (byte)Math.Clamp(Math.Round(result[1] * 255 / alpha), 0, 255),
            (byte)Math.Clamp(Math.Round(result[2] * 255 / alpha), 0, 255),
            (byte)Math.Clamp(Math.Round(alpha * 255), 0, 255));

        void Accumulate(int px, int py, double weight)
        {
            int i = (py * width + px) * 4;
            double alpha = bgra[i + 3] / 255d;
            result[0] += bgra[i + 2] / 255d * alpha * weight;
            result[1] += bgra[i + 1] / 255d * alpha * weight;
            result[2] += bgra[i] / 255d * alpha * weight;
            result[3] += alpha * weight;
        }
    }

    private static void ValidatePixels(int width, int height)
    {
        if (width <= 0 || height <= 0 || width > MaxDimension || height > MaxDimension ||
            (long)width * height > MaxPixels)
            throw new InvalidDataException(
                $"图片尺寸过大：单边不能超过 {MaxDimension} 像素，总像素不能超过 {MaxPixels}。");
    }

    private static void WriteChunk(Stream output, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        output.Write(length);
        Span<byte> typeBytes = stackalloc byte[4];
        System.Text.Encoding.ASCII.GetBytes(type, typeBytes);
        output.Write(typeBytes);
        output.Write(data);
        Span<byte> crc = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(typeBytes, data));
        output.Write(crc);
    }

    private static uint Crc32(ReadOnlySpan<byte> typeAndData)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte value in typeAndData) crc = CrcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
        return ~crc;
    }

    private static uint Crc32(ReadOnlySpan<byte> prefix, ReadOnlySpan<byte> suffix)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte value in prefix) crc = CrcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
        foreach (byte value in suffix) crc = CrcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
        return ~crc;
    }

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            uint value = i;
            for (int bit = 0; bit < 8; bit++)
                value = (value & 1) != 0 ? 0xEDB88320 ^ (value >> 1) : value >> 1;
            table[i] = value;
        }
        return table;
    }
}
