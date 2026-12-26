using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Hecate;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： HECATE 每轮预算的回归测试（CR-100）——关机时不许再堵住共享的插件 pass。
/// 2026/10/29 21:40:00 dotisland
/// 重试只允许发生在已发送但未收到电量的轮次。
/// </summary>
public class HecateQueryBudgetTests
{
    /// <summary>关机/休眠是稳定状态：已经连续无应答就别再付重试代价。</summary>
    [Fact]
    public void OfflineDeviceIsQueriedOnce()
        => Assert.Equal(1, HecateQueryBudget.Attempts(halfOpenProbe: false, bypassActive: false, consecutiveFailures: 1));

    /// <summary>半开探活失败是预期结果，且基类要求单台探活 ≤700ms，只能问一次。</summary>
    [Fact]
    public void HalfOpenProbeIsQueriedOnce()
        => Assert.Equal(1, HecateQueryBudget.Attempts(halfOpenProbe: true, bypassActive: false, consecutiveFailures: 0));

    [Fact]
    public void BreakerConfirmIsQueriedOnceEvenWhenCounterWasReset()
        => Assert.Equal(1, HecateQueryBudget.Attempts(halfOpenProbe: false, bypassActive: true, consecutiveFailures: 0));

    /// <summary>刚掉线的过渡轮多问一次，滤掉单帧丢包（别把偶发丢包当离线）。</summary>
    [Fact]
    public void HealthyTransitionIsQueriedTwice()
        => Assert.Equal(2, HecateQueryBudget.Attempts(halfOpenProbe: false, bypassActive: false, consecutiveFailures: 0));

    /// <summary>单次查询最坏耗时：500ms 写（与仓库其余写帧一致）+ 150ms 听 = 650ms，
    /// 必须守住基类对半开探活的单台预算 ≤700ms（BatteryPluginBase.RunHalfOpenProbe 注释）。</summary>
    [Fact]
    public void SingleQueryFitsBaseHalfOpenBudget()
        => Assert.True(HecateQueryBudget.WorstCaseQuery <= TimeSpan.FromMilliseconds(700),
            $"单次查询最坏 {HecateQueryBudget.WorstCaseQuery.TotalMilliseconds}ms 超过基类 700ms 预算");

    /// <summary>过渡轮（问 2 次 + 1 个间隔）的最坏耗时，避免"修好稳态又冒出个更长的尾巴"。</summary>
    [Fact]
    public void TransitionRoundStaysBounded()
    {
        var worst = HecateQueryBudget.WorstCaseQuery * 2 + HecateQueryBudget.RetryGap;
        Assert.True(worst <= TimeSpan.FromMilliseconds(1800),
            $"过渡轮最坏 {worst.TotalMilliseconds}ms 超过 1800ms");
    }

    [Fact]
    public void UnconfirmedSendDoesNotRetryOrCountAsNoReply()
    {
        int calls = 0;
        var result = HecatePlugin.QueryWithRetry(2,
            () => { calls++; return null; }, _ => Assert.Fail("发送未确认时不能进入重试"));
        Assert.Null(result);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void RevocationDuringGapStopsSecondSend()
    {
        bool allowed = true;
        int writes = 0;
        var result = HecatePlugin.QueryWithRetry(2, () =>
        {
            if (!allowed) return null;
            writes++;
            return (null, ChargingState.Unknown);
        }, gap =>
        {
            Assert.True(gap >= TimeSpan.FromMilliseconds(500));
            allowed = false;
        });
        Assert.Null(result);
        Assert.False(allowed);
        Assert.Equal(1, writes);
    }

    [Fact]
    public void FirstReplyEndsRoundEvenAtZeroPercent()
    {
        var result = HecatePlugin.QueryWithRetry(2, () => (0, ChargingState.Discharging),
            _ => Assert.Fail("有效应答不应重试"));
        Assert.Equal(0, result?.Percent);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(72)]
    public void OnlyOneRetryAfterMissingReply(int? secondPercent)
    {
        int calls = 0;
        var waits = new List<TimeSpan>();
        var result = HecatePlugin.QueryWithRetry(2,
            () => (++calls == 1 ? null : secondPercent, ChargingState.Unknown), waits.Add);
        Assert.Equal(2, calls);
        Assert.Equal(HecateQueryBudget.RetryGap, Assert.Single(waits));
        Assert.True(result.HasValue);
        Assert.Equal(secondPercent, result?.Percent);
    }
}
