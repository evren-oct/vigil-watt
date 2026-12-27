using System.Net;
using System.Net.Http;
using VigilWatt.Core.Media;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： DeviceImageDownloader —— 双源顺序、回退、URL 编码与图片魔数校验。
/// 2026/11/30 10:00:00 20211
/// </summary>
public class DeviceImageDownloaderTests
{
    private static readonly DeviceImageSource Pan = new("123", "https://pan.test/device-images");
    private static readonly DeviceImageSource R2 = new("R2", "https://r2.test/device-images");

    private static readonly byte[] Png =
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x01];

    [Fact]
    public async Task N1_国内优先_先走123()
    {
        var handler = new FakeHandler(_ => Image());
        using var downloader = NewDownloader(handler);

        var result = await downloader.DownloadAsync(
            "mchose/G87/G87_white.png", "1.4.0", DeviceImageSourceMode.Domestic);

        Assert.True(result.Success);
        Assert.Equal(DeviceImageFailureKind.None, result.Failure);
        Assert.Equal("123", result.SourceName);
        Assert.Equal("pan.test", handler.Requests[0].Host);
    }

    [Fact]
    public async Task N2_海外优先_先走R2()
    {
        var handler = new FakeHandler(_ => Image());
        using var downloader = NewDownloader(handler);

        var result = await downloader.DownloadAsync(
            "mchose/G87/G87_white.png", "1.4.0", DeviceImageSourceMode.Overseas);

        Assert.True(result.Success);
        Assert.Equal("R2", result.SourceName);
        Assert.Equal("r2.test", handler.Requests[0].Host);
    }

    [Fact]
    public async Task N3_主源失败_回退备源()
    {
        var handler = new FakeHandler(request =>
            request.RequestUri!.Host == "pan.test"
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                : Image());
        using var downloader = NewDownloader(handler);

        var result = await downloader.DownloadAsync(
            "mchose/G87/G87_white.png", "1.4.0", DeviceImageSourceMode.Domestic);

        Assert.True(result.Success);
        Assert.Equal("R2", result.SourceName);
        Assert.Contains(handler.Requests, uri => uri.Host == "pan.test");
        Assert.Contains(handler.Requests, uri => uri.Host == "r2.test");
    }

    [Fact]
    public async Task N4_HTML即使200也拒绝()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<html>login</html>"),
        });
        using var downloader = NewDownloader(handler);

        var result = await downloader.DownloadAsync(
            "mchose/G87/G87_white.png", "1.4.0", DeviceImageSourceMode.Auto);

        Assert.False(result.Success);
        Assert.Null(result.Data);
        Assert.Equal(DeviceImageFailureKind.NotImage, result.Failure);
    }

    [Fact]
    public async Task N5_路径越界_不发请求()
    {
        var handler = new FakeHandler(_ => Image());
        using var downloader = NewDownloader(handler);

        var result = await downloader.DownloadAsync(
            "../../outside.png", "1.4.0", DeviceImageSourceMode.Auto);

        Assert.False(result.Success);
        Assert.Equal(DeviceImageFailureKind.InvalidPath, result.Failure);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task N6_路径编码并带版本查询()
    {
        var handler = new FakeHandler(_ => Image());
        using var downloader = NewDownloader(handler);

        var result = await downloader.DownloadAsync(
            "mchose/G87/白 色.png", "1.4.0", DeviceImageSourceMode.Domestic);

        Assert.True(result.Success);
        var url = handler.Requests[0].AbsoluteUri;
        Assert.Contains("%E7%99%BD%20%E8%89%B2.png", url);
        Assert.Contains("v=1.4.0", url);
    }

    [Fact]
    public async Task N7_非HTTPS源_直接拒绝()
    {
        var handler = new FakeHandler(_ => Image());
        using var downloader = new DeviceImageDownloader(
            new[] { new DeviceImageSource("123", "http://pan.test/device-images") },
            handler,
            hedgeDelay: TimeSpan.FromMilliseconds(10),
            fallbackDelay: TimeSpan.FromMilliseconds(10));

        var result = await downloader.DownloadAsync(
            "mchose/G87/G87_white.png", "1.4.0", DeviceImageSourceMode.Auto);

        Assert.False(result.Success);
        Assert.Equal(DeviceImageFailureKind.InsecureSource, result.Failure);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(null, DeviceImageSourceMode.Auto)]
    [InlineData("Domestic", DeviceImageSourceMode.Domestic)]
    [InlineData("Overseas", DeviceImageSourceMode.Overseas)]
    [InlineData("bogus", DeviceImageSourceMode.Auto)]
    public void N8_来源模式收敛(string? value, DeviceImageSourceMode expected)
    {
        Assert.Equal(expected, DeviceImageSourceModes.Parse(value));
    }

    [Fact]
    public async Task N9_双源都失败_种类取先试的那个()
    {
        // 主源 200 但不是图、备源 404：种类要报"不是图片"，因为那才是主源真被拒绝的原因。
        var handler = new FakeHandler(request => request.RequestUri!.Host == "pan.test"
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>login</html>") }
            : new HttpResponseMessage(HttpStatusCode.NotFound));
        using var downloader = NewDownloader(handler);

        var result = await downloader.DownloadAsync(
            "mchose/G87/G87_white.png", "1.4.0", DeviceImageSourceMode.Domestic);

        Assert.False(result.Success);
        Assert.Equal(DeviceImageFailureKind.NotImage, result.Failure);
        Assert.Equal("123 返回的不是图片；R2 HTTP 404", result.Error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task N10_请求中取消_不误报为超时(bool dualSource)
    {
        using var cts = new CancellationTokenSource();
        using var handler = new FakeHandler(_ =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        });
        using var downloader = new DeviceImageDownloader(
            dualSource ? new[] { Pan, R2 } : new[] { Pan }, handler);

        var result = await downloader.DownloadAsync(
            "mchose/G87/G87_white.png", "1.4.0", DeviceImageSourceMode.Auto, cts.Token);

        Assert.False(result.Success);
        Assert.Equal(DeviceImageFailureKind.Cancelled, result.Failure);
        Assert.Equal("已取消", result.Error);
        Assert.Single(handler.Requests);
    }

    private static DeviceImageDownloader NewDownloader(FakeHandler handler) =>
        new(new[] { Pan, R2 }, handler,
            hedgeDelay: TimeSpan.FromMilliseconds(10),
            fallbackDelay: TimeSpan.FromMilliseconds(10));

    private static HttpResponseMessage Image() => new(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent(Png),
    };

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(responder(request));
        }
    }
}
