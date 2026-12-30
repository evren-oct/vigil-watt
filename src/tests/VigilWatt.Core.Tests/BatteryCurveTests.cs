using VigilWatt.Core.Storage;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 校验曲线断档、水平线简化和最近点定位。
/// 2026/12/30 04:23:43 agent
/// </summary>
public sealed class BatteryCurveTests
{
    private static readonly DateTimeOffset Origin = DateTimeOffset.UnixEpoch;

    [Fact]
    public void 分段_恰好阈值连续_更长必须断开_保留孤立点()
    {
        (DateTimeOffset, int)[] points =
        [
            (Origin, 50), (Origin.AddMinutes(15), 50),
            (Origin.AddMinutes(31), 50), (Origin.AddMinutes(60), 49)
        ];
        var gap = TimeSpan.FromMinutes(15);
        Assert.Empty(BatteryCurve.Segments([], gap));
        Assert.Equal(new[] { (0, 2), (2, 3), (3, 4) }, BatteryCurve.Segments(points, gap));
        Assert.Equal(new[] { 2 }, BatteryCurve.Vertices(points, 2, 3, false));
    }

    [Fact]
    public void 绘图只略去水平内部顶点_逐点和原始读数保持完整()
    {
        var points = new[] { 95, 95, 95, 94, 94, 94, 94, 95 }
            .Select((p, i) => (Origin.AddMinutes(i), p)).ToArray();
        Assert.Equal(new[] { 0, 2, 3, 6, 7 }, BatteryCurve.Vertices(points, 0, points.Length, false));
        Assert.Equal(Enumerable.Range(0, points.Length), BatteryCurve.Vertices(points, 0, points.Length, true));
        Assert.Equal(4, BatteryCurve.NearestIndex(points, Origin.AddMinutes(4)));
    }

    [Fact]
    public void 最近点_重复时间和中点与顺序扫描一致()
    {
        Assert.Equal(-1, BatteryCurve.NearestIndex([], Origin));
        var points = new[] { 0, 0, 2, 5, 5, 5, 9, 9 }
            .Select((t, i) => (Time: Origin.AddSeconds(t), Percent: i)).ToArray();
        for (int ms = -1000; ms <= 11000; ms += 50)
        {
            var target = Origin.AddMilliseconds(ms);
            int expected = Enumerable.Range(0, points.Length)
                .MinBy(i => Math.Abs((points[i].Time - target).Ticks));
            Assert.Equal(expected, BatteryCurve.NearestIndex(points, target));
        }
    }

    [Fact]
    public void 三十天恒定电量_两端绘制_中间仍可精确命中()
    {
        var points = Enumerable.Range(0, 30 * 24 * 60)
            .Select(i => (Origin.AddMinutes(i), 81)).ToArray();
        var segment = Assert.Single(BatteryCurve.Segments(points, TimeSpan.FromMinutes(15)));
        Assert.Equal(new[] { 0, points.Length - 1 }, BatteryCurve.Vertices(points, segment.Start, segment.End, false));
        Assert.Equal(12345, BatteryCurve.NearestIndex(points, Origin.AddMinutes(12345)));
    }
}
