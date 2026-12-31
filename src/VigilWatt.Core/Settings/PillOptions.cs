namespace VigilWatt.Core.Settings;

/// <summary>
/// 功 能： 保存贴片排版偏好，设备槽位与系统指标的选择互不覆盖。
/// 2027/01/01 00:40:00 Codex
/// </summary>
public sealed record PillOptions
{
    public bool Advanced { get; init; }
    public int Font { get; init; }
    public int Size { get; init; } = 12;
    public bool Bold { get; init; } = true;
    public int IconSize { get; init; } = 14;
    public int Gap { get; init; } = 5;
    public int MaxWidth { get; init; } = 480;
    public int Alignment { get; init; }
    public int Unit { get; init; }
    public bool ShortLabels { get; init; }
    // 0–9 是指标位号，10 起是筛选后按优先级排列的设备槽位。
    public int[] Columns { get; init; } = [];
    public int[] Lower { get; init; } = [0, 4, 7, 9];
    public static string[] Fonts => ["Segoe UI", "Microsoft YaHei UI", "Consolas"];

    public PillOptions Normalize() => this with
    {
        Font = Math.Clamp(Font, 0, Fonts.Length - 1),
        Size = Math.Clamp(Size, 10, 20),
        IconSize = Math.Clamp(IconSize, 0, 24),
        Gap = Math.Clamp(Gap, 1, 20),
        MaxWidth = Math.Clamp(MaxWidth, 48, 1600),
        Alignment = Math.Clamp(Alignment, 0, 2),
        Unit = Math.Clamp(Unit, 0, 2),
        Columns = Clean(Columns),
        Lower = Clean(Lower)
    };

    private static int[] Clean(int[]? values) =>
        (values ?? []).Where(i => i is >= 0 and < 110).Distinct().ToArray();

    public IEnumerable<int> Order(IEnumerable<int> active)
    {
        var keys = active.ToArray();
        return Columns.Intersect(keys).Union(keys);
    }
}
