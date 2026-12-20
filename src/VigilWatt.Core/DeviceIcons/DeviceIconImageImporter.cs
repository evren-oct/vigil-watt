using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace VigilWatt.Core.DeviceIcons;

/// <summary>经结构校验与系统解码后的源图像素（BGRA、直通 Alpha），供裁剪后重新规范化。</summary>
public sealed record DecodedDeviceIcon(byte[] Bgra, int Width, int Height);

/// <summary>
/// 功 能： 用系统图片解码器读取已通过结构检查的 PNG/ICO，并按裁剪区域生成规范化图标。
/// 2026/12/19 18:40:00 20211
/// </summary>
public static class DeviceIconImageImporter
{
    public static async Task<DecodedDeviceIcon> DecodeAsync(
        byte[] input, CancellationToken cancellationToken = default)
    {
        var structure = DeviceIconImageCodec.Inspect(input);
        cancellationToken.ThrowIfCancellationRequested();

        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream))
        {
            writer.WriteBytes(input);
            await writer.StoreAsync().AsTask(cancellationToken);
            writer.DetachStream();
        }
        stream.Seek(0);

        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(cancellationToken);
        if (decoder.FrameCount != (uint)structure.FrameCount)
            throw new InvalidDataException("图片容器声明的帧数与实际解码结果不一致。");
        if ((uint)structure.FrameIndex >= decoder.FrameCount)
            throw new InvalidDataException("ICO 选中的帧不存在。");
        var frame = await decoder.GetFrameAsync((uint)structure.FrameIndex).AsTask(cancellationToken);
        if (frame.PixelWidth != structure.Width || frame.PixelHeight != structure.Height)
            throw new InvalidDataException("ICO 目录声明的尺寸与实际解码尺寸不一致。");

        int sourceWidth = (int)frame.PixelWidth;
        int sourceHeight = (int)frame.PixelHeight;
        double scale = Math.Min(
            1d,
            (double)DeviceIconImageCodec.MaxWorkingDimension / Math.Max(sourceWidth, sourceHeight));
        int width = Math.Max(1, (int)Math.Round(sourceWidth * scale));
        int height = Math.Max(1, (int)Math.Round(sourceHeight * scale));
        using var bitmap = scale < 1d
            ? await frame.GetSoftwareBitmapAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Straight,
                new BitmapTransform
                {
                    ScaledWidth = (uint)width,
                    ScaledHeight = (uint)height,
                    InterpolationMode = BitmapInterpolationMode.Fant,
                },
                ExifOrientationMode.IgnoreExifOrientation,
                ColorManagementMode.DoNotColorManage).AsTask(cancellationToken)
            : await frame.GetSoftwareBitmapAsync(
                BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight).AsTask(cancellationToken);
        if (bitmap.PixelWidth != (uint)width || bitmap.PixelHeight != (uint)height)
            throw new InvalidDataException("图片解码后的尺寸与预期不一致。");
        int byteCount = checked(width * height * 4);
        var buffer = new Windows.Storage.Streams.Buffer((uint)byteCount);
        bitmap.CopyToBuffer(buffer);
        using var reader = DataReader.FromBuffer(buffer);
        var pixels = new byte[byteCount];
        reader.ReadBytes(pixels);

        return new DecodedDeviceIcon(pixels, width, height);
    }

    public static StagedDeviceIcon CreateStaged(DecodedDeviceIcon source, DeviceIconCrop crop)
    {
        var normalized = DeviceIconImageCodec.NormalizeToRgba(
            source.Bgra, source.Width, source.Height, crop);
        var png = DeviceIconImageCodec.EncodePng(normalized);
        return new StagedDeviceIcon(
            DeviceIconImageCodec.Hash(png),
            png,
            source.Width,
            source.Height);
    }

    public static async Task<StagedDeviceIcon> ImportAsync(
        byte[] input, CancellationToken cancellationToken = default)
    {
        var source = await DecodeAsync(input, cancellationToken);
        return CreateStaged(source, DeviceIconCrop.DefaultFor(source.Width, source.Height));
    }
}
