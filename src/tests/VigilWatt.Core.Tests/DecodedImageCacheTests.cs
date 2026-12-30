using VigilWatt.Core.Media;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 验证产品图缓存淘汰、替换与释放。
/// 2026/12/30 04:24:40 agent
/// </summary>
public sealed class DecodedImageCacheTests
{
    [Fact]
    public void 命中会续留_不同解码宽度独立_清空后不再命中()
    {
        var cache = new DecodedImageCache<string>(2);
        cache.Store("a.png|64", "small");
        cache.Store("a.png|224", "large");
        Assert.True(cache.TryGetValue("A.png|64", out var value));
        Assert.Equal("small", value);
        cache.Store("b.png|224", "other");
        Assert.False(cache.TryGetValue("a.png|224", out _));
        Assert.True(cache.TryGetValue("a.png|64", out _));
        cache.Clear();
        Assert.False(cache.TryGetValue("a.png|64", out _));
        Assert.False(cache.TryGetValue("b.png|224", out _));
    }

    [Fact]
    public void 替换同名图片不占额外名额()
    {
        var cache = new DecodedImageCache<string>(2);
        cache.Store("b", "keep");
        for (int i = 0; i < 100; i++) cache.Store("a", i.ToString());
        Assert.True(cache.TryGetValue("A", out var value));
        Assert.Equal("99", value);
        Assert.True(cache.TryGetValue("b", out _));
        cache.Store("c", "next");
        Assert.False(cache.TryGetValue("a", out _));
    }
}
