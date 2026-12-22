using VigilWatt.Core.DeviceIcons;
using VigilWatt.Core.Settings;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 覆盖设备图标图片结构、规范化与裁剪、严格 Alpha 着色和资源清理。
/// 2026/12/19 18:45:00 20211
/// </summary>
public sealed class DeviceIconImageCodecTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "VigilWatt.IconTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void TintPreservesAlphaAndDiscardsOriginalRgb()
    {
        var source = new byte[]
        {
            10, 20, 30, 0,
            40, 50, 60, 1,
            70, 80, 90, 127,
            100, 110, 120, 255,
        };

        var output = DeviceIconImageCodec.Tint(source, 200, 150, 100);

        Assert.Equal(new byte[] { 0, 0, 0, 0 }, output[..4]);
        Assert.Equal(new byte[] { 200, 150, 100, 1 }, output[4..8]);
        Assert.Equal(new byte[] { 200, 150, 100, 127 }, output[8..12]);
        Assert.Equal(new byte[] { 200, 150, 100, 255 }, output[12..16]);
    }

    [Fact]
    public void NormalizeResamplesInPremultipliedSpaceWithoutTransparentColorBleed()
    {
        var bgra = new byte[]
        {
            0, 0, 255, 0,
            255, 0, 0, 255,
        };

        var rgba = DeviceIconImageCodec.NormalizeToRgba(bgra, 2, 1);

        for (int i = 0; i < rgba.Length; i += 4)
        {
            if (rgba[i + 3] == 0) continue;
            Assert.Equal(0, rgba[i]);
            Assert.Equal(255, rgba[i + 2]);
        }
    }

    [Fact]
    public void CanonicalPngRoundTripsThroughStructureCheck()
    {
        var rgba = new byte[DeviceIconImageCodec.NormalizedSize *
                            DeviceIconImageCodec.NormalizedSize * 4];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = 10;
            rgba[i + 1] = 20;
            rgba[i + 2] = 30;
            rgba[i + 3] = 255;
        }

        var png = DeviceIconImageCodec.EncodePng(rgba);
        var structure = DeviceIconImageCodec.Inspect(png);

        Assert.Equal(DeviceIconImageFormat.Png, structure.Format);
        Assert.Equal(256, structure.Width);
        Assert.Equal(256, structure.Height);
        Assert.Equal(1, structure.FrameCount);
        Assert.Equal(png, DeviceIconImageCodec.EncodePng(rgba));
    }

    [Fact]
    public void PngCrcDamageIsRejected()
    {
        var rgba = new byte[DeviceIconImageCodec.NormalizedSize *
                            DeviceIconImageCodec.NormalizedSize * 4];
        var png = DeviceIconImageCodec.EncodePng(rgba);
        png[30] ^= 0xFF;

        Assert.Throws<InvalidDataException>(() => DeviceIconImageCodec.Inspect(png));
    }

    [Fact]
    public void IcoSelectionUsesAreaThenBitsThenIndex()
    {
        const int count = 3;
        var bytes = new byte[6 + count * 16 + 3];
        bytes[2] = 1;
        bytes[4] = count;
        WriteEntry(bytes, 0, 16, 16, 32, 1, 6 + count * 16);
        WriteEntry(bytes, 1, 32, 32, 8, 1, 7 + count * 16);
        WriteEntry(bytes, 2, 32, 32, 32, 1, 8 + count * 16);

        var structure = DeviceIconImageCodec.Inspect(bytes);

        Assert.Equal(DeviceIconImageFormat.Ico, structure.Format);
        Assert.Equal(2, structure.FrameIndex);
        Assert.Equal(3, structure.FrameCount);
        Assert.Equal(32, structure.Width);
        Assert.Equal(32, structure.Height);
    }

    [Fact]
    public void ResourceStoreDeduplicatesAndSweepsOnlyUnreferencedFiles()
    {
        Directory.CreateDirectory(_root);
        var rgba = new byte[DeviceIconImageCodec.NormalizedSize *
                            DeviceIconImageCodec.NormalizedSize * 4];
        rgba[3] = 255;
        var png = DeviceIconImageCodec.EncodePng(rgba);
        var id = DeviceIconImageCodec.Hash(png);
        var staged = new StagedDeviceIcon(id, png, 256, 256);
        var store = new DeviceIconResourceStore(_root);

        Assert.True(store.TryPublish(staged, out _));
        Assert.True(store.TryPublish(staged, out _));
        Assert.True(store.TryRead(id, out var read));
        Assert.Equal(png, read);
        Assert.Equal(0, store.SweepUnreferenced(new HashSet<string> { id }));
        Assert.Equal(1, store.SweepUnreferenced(new HashSet<string>()));
        Assert.False(store.TryRead(id, out _));
    }

    [Fact]
    public void CropNormalizeFillsWholeCanvasFromSelectedRegion()
    {
        // 4×2：左半红、右半蓝，裁剪任一 2×2 方块后 256 画布应全部来自该方块且无透明边
        var bgra = new byte[4 * 2 * 4];
        for (int i = 0; i < bgra.Length; i += 4)
        {
            bool left = (i / 4) % 4 < 2;
            bgra[i] = left ? (byte)0 : (byte)255;
            bgra[i + 2] = left ? (byte)255 : (byte)0;
            bgra[i + 3] = 255;
        }

        var leftCrop = DeviceIconImageCodec.NormalizeToRgba(bgra, 4, 2, new DeviceIconCrop(0, 0, 2));
        var rightCrop = DeviceIconImageCodec.NormalizeToRgba(bgra, 4, 2, new DeviceIconCrop(2, 0, 2));

        for (int i = 0; i < leftCrop.Length; i += 4)
        {
            Assert.Equal(255, leftCrop[i]);
            Assert.Equal(0, leftCrop[i + 2]);
            Assert.Equal(255, leftCrop[i + 3]);
            Assert.Equal(0, rightCrop[i]);
            Assert.Equal(255, rightCrop[i + 2]);
            Assert.Equal(255, rightCrop[i + 3]);
        }
        Assert.NotEqual(
            DeviceIconImageCodec.Hash(DeviceIconImageCodec.EncodePng(leftCrop)),
            DeviceIconImageCodec.Hash(DeviceIconImageCodec.EncodePng(rightCrop)));
    }

    [Fact]
    public void CropSamplingDoesNotBleedPixelsOutsideRegion()
    {
        // 左边透明红、右边不透明绿；只裁右边时不能把左边的红/透明混进来
        var bgra = new byte[]
        {
            0, 0, 255, 0,
            0, 255, 0, 255,
        };

        var rgba = DeviceIconImageCodec.NormalizeToRgba(bgra, 2, 1, new DeviceIconCrop(1, 0, 1));

        for (int i = 0; i < rgba.Length; i += 4)
        {
            Assert.Equal(0, rgba[i]);
            Assert.Equal(255, rgba[i + 1]);
            Assert.Equal(0, rgba[i + 2]);
            Assert.Equal(255, rgba[i + 3]);
        }
    }

    [Theory]
    [InlineData(-1, 0, 2)]
    [InlineData(3, 0, 2)]
    [InlineData(0, 1, 2)]
    [InlineData(0, 0, 0)]
    [InlineData(0, 0, 5)]
    public void CropOutOfBoundsIsRejected(int x, int y, int size)
    {
        var bgra = new byte[4 * 2 * 4];

        Assert.Throws<InvalidDataException>(() =>
            DeviceIconImageCodec.NormalizeToRgba(bgra, 4, 2, new DeviceIconCrop(x, y, size)));
    }

    [Fact]
    public void FullSquareCropMatchesLegacyContainOutput()
    {
        var bgra = new byte[]
        {
            0, 0, 255, 255, 0, 255, 0, 128,
            255, 0, 0, 64, 0, 0, 0, 0,
        };

        Assert.Equal(
            DeviceIconImageCodec.NormalizeToRgba(bgra, 2, 2),
            DeviceIconImageCodec.NormalizeToRgba(bgra, 2, 2, DeviceIconCrop.DefaultFor(2, 2)));
        Assert.Equal(new DeviceIconCrop(1, 0, 2), DeviceIconCrop.DefaultFor(4, 2));
    }

    [Fact]
    public void PreviewPngKeepsAspectAndDecodesThroughInspect()
    {
        var bgra = new byte[4 * 2 * 4];
        for (int i = 0; i < bgra.Length; i += 4) bgra[i + 3] = 255;

        var preview = DeviceIconImageCodec.CreatePreviewPng(bgra, 4, 2, maxDimension: 2);
        var structure = DeviceIconImageCodec.Inspect(preview);

        Assert.Equal(2, structure.Width);
        Assert.Equal(1, structure.Height);
        Assert.Equal(DeviceIconImageFormat.Png, structure.Format);
    }

    [Fact]
    public void LargerSourceImagesAreAcceptedWithinLimits()
    {
        var wide = new byte[1200 * 10 * 4];
        var crop = DeviceIconCrop.DefaultFor(1200, 10);
        Assert.Equal(new DeviceIconCrop(595, 0, 10), crop);

        var rgba = DeviceIconImageCodec.NormalizeToRgba(wide, 1200, 10, crop);

        Assert.Equal(DeviceIconImageCodec.NormalizedSize * DeviceIconImageCodec.NormalizedSize * 4, rgba.Length);
        var over = new byte[4097 * 4];
        Assert.Throws<InvalidDataException>(() => DeviceIconImageCodec.NormalizeToRgba(over, 4097, 1));
    }

    [Fact]
    public void EncodePngRejectsMismatchedDimensions()
    {
        Assert.Throws<ArgumentException>(() => DeviceIconImageCodec.EncodePng(new byte[16], 4, 2));
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); }
        catch { }
    }

    private static void WriteEntry(
        byte[] bytes, int index, byte width, byte height, ushort bits, uint size, uint offset)
    {
        int at = 6 + index * 16;
        bytes[at] = width;
        bytes[at + 1] = height;
        bytes[at + 6] = (byte)bits;
        bytes[at + 7] = (byte)(bits >> 8);
        bytes[at + 8] = (byte)size;
        bytes[at + 12] = (byte)offset;
    }
}
