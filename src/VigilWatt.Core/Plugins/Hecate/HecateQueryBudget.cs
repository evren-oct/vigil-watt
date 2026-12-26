namespace VigilWatt.Core.Plugins.Hecate;

/// <summary>
/// 功 能： HECATE 主动查询的每轮预算——一轮问几次、一次等多久（CR-100）。
/// 2026/10/29 21:40:00 dotisland
/// 关机是稳定状态而非瞬态，重试没有收益；依据与实测见 hecate.md §3。
/// </summary>
internal static class HecateQueryBudget
{
    // 保持与其它只读查询相同的写超时。
    public static readonly TimeSpan WriteTimeout = TimeSpan.FromMilliseconds(500);

    /// <summary>听窗口：实测应答 &lt;1ms；500+150=650ms 守住基类半开探活单台 ≤700ms 的预算。</summary>
    public static readonly TimeSpan ListenWindow = TimeSpan.FromMilliseconds(150);

    // 设备无应答时也遵守 safety.md §3 的最小重试间隔。
    public static readonly TimeSpan RetryGap = TimeSpan.FromMilliseconds(500);

    // 写入可在临近超时时完成，仍需预留完整应答窗口。
    public static TimeSpan WorstCaseQuery => WriteTimeout + ListenWindow;

    // 核实轮即使失败计数为零也只发一帧。
    public static int Attempts(bool halfOpenProbe, bool bypassActive, int consecutiveFailures)
        => halfOpenProbe || bypassActive || consecutiveFailures > 0 ? 1 : 2;
}
