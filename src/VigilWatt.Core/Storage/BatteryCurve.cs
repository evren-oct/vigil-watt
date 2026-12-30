namespace VigilWatt.Core.Storage;

/// <summary>
/// 功 能： 对按时间升序排列的电量采样分段，并查找最近采样。
/// 2026/12/30 04:22:06 agent
/// </summary>
public static class BatteryCurve
{
    public static IEnumerable<(int Start, int End)> Segments(
        IReadOnlyList<(DateTimeOffset Time, int Percent)> points, TimeSpan gap)
    {
        int start = 0;
        for (int i = 1; i < points.Count; i++)
        {
            if (points[i].Time - points[i - 1].Time <= gap) continue;
            yield return (start, i);
            start = i;
        }
        if (start < points.Count) yield return (start, points.Count);
    }

    // 只省略水平线内部顶点。断档边界和逐点标记必须保留，悬停仍查询原始点列。
    public static IEnumerable<int> Vertices(
        IReadOnlyList<(DateTimeOffset Time, int Percent)> points, int start, int end, bool drawDots)
    {
        for (int i = start; i < end; i++)
            if (drawDots || i == start || i == end - 1 ||
                points[i].Percent != points[i - 1].Percent || points[i].Percent != points[i + 1].Percent)
                yield return i;
    }

    /// <summary>距离相同或时间戳重复时取最先出现的采样，与从头扫描的行为一致。</summary>
    public static int NearestIndex(IReadOnlyList<(DateTimeOffset Time, int Percent)> points, DateTimeOffset time)
    {
        if (points.Count == 0) return -1;
        int next = LowerBound(points, time);
        if (next == 0) return 0;
        var prevTime = points[next - 1].Time;
        if (next < points.Count && points[next].Time - time < time - prevTime) return next;
        return next > 1 && points[next - 2].Time == prevTime ? LowerBound(points, prevTime) : next - 1;
    }

    private static int LowerBound(IReadOnlyList<(DateTimeOffset Time, int Percent)> points, DateTimeOffset time)
    {
        int lo = 0, hi = points.Count;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (points[mid].Time < time) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }
}
