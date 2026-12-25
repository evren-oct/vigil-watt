using VigilWatt.Core.Plugins.Mchose;
using VigilWatt.Core.Plugins.Protocol;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 验证公共查询终态到迈从失败记账的映射边界。
/// 2026/12/23 18:10:00 agent
/// </summary>
public sealed class ProtocolTerminalSemanticsTests
{
    [Theory]
    [InlineData(nameof(PollAttempt.NotAttempted), false)]
    [InlineData(nameof(PollAttempt.FailedBeforeSend), false)]
    [InlineData(nameof(PollAttempt.NoResponse), true)]
    [InlineData(nameof(PollAttempt.TransportUnknown), false)]
    [InlineData(nameof(PollAttempt.Quarantined), false)]
    public void OnlySentWithoutResponseCountsAsMchoseFailure(string attemptName, bool expected)
    {
        var attempt = Enum.Parse<PollAttempt>(attemptName);
        Assert.Equal(expected, MchosePlugin.CountsAsPollFailure(attempt));
    }
}
