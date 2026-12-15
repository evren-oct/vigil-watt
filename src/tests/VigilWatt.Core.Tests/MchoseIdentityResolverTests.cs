using System.Text.Json;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Plugins.Mchose;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 用独立 expected 数据回放 MchoseIdentityResolver；expected 带 source，不从运行账本反推。
/// 2026/12/13 12:00:00 20211
/// </summary>
public sealed class MchoseIdentityResolverTests
{
    [Fact]
    public void GoldenDataResolvesEveryIdentityToExpectedState()
    {
        var data = LoadGoldenData();
        Assert.NotEmpty(data.Cases);

        foreach (var item in data.Cases)
        {
            Assert.False(string.IsNullOrWhiteSpace(item.Source), $"{item.Name}: source 不能为空");
            var info = Info(item);
            MchoseReportedIdentity? reported = null;
            if (item.ReportedVid is { Length: > 0 } reportedVid
                && item.ReportedPid is { Length: > 0 } reportedPid)
                reported = new MchoseReportedIdentity(ParseHex(reportedVid), ParseHex(reportedPid));

            var resolution = MchoseIdentityResolver.Default.Resolve(info, reported);
            var expectedState = Enum.Parse<MchoseResolutionState>(item.State);
            Assert.True(expectedState == resolution.State,
                $"{item.Name}: 期望 {expectedState}，实际 {resolution.State}");
            Assert.Equal(item.Model, resolution.Model);
            Assert.Equal(item.Protocol, resolution.Protocol ?? "");
            Assert.Equal(item.Claimable, resolution.Claimable);
        }
    }

    [Fact]
    public void TransportAloneNeverProducesModel()
    {
        var resolution = MchoseIdentityResolver.Default.Resolve(
            Info("0x3837", "0x1015", "0xff80", "0x0001", 64, 64, 0, "0x4d"));
        Assert.Equal(MchoseResolutionState.Pending, resolution.State);
        Assert.Empty(resolution.Model);
        Assert.Equal("keyboard-v3", resolution.Protocol);
        Assert.True(resolution.AllowsIdentityQuery);
    }

    [Fact]
    public void CandidateReportedModelIsClaimableButNotSupported()
    {
        var resolution = MchoseIdentityResolver.Default.Resolve(
            Info("0x3837", "0x1015", "0xff80", "0x0001", 64, 64, 0, "0x4d"),
            new MchoseReportedIdentity(0x3837, 0x2023));
        Assert.Equal(MchoseResolutionState.ReportedModel, resolution.State);
        Assert.Equal("K87 V3", resolution.Model);
        Assert.True(resolution.IsCandidate);
        Assert.True(resolution.Claimable);
        Assert.True(resolution.Capabilities.IsEmpty);
    }

    private static GoldenData LoadGoldenData()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "MchoseIdentityGoldenData.json");
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<GoldenData>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
        }) ?? throw new InvalidOperationException("golden data 解析失败");
    }

    private static HidDeviceInfo Info(GoldenCase item)
        => Info(item.Vid, item.Pid, item.UsagePage, item.Usage,
            item.InputLength, item.OutputLength, item.FeatureLength, item.ReportId, item.Path);

    private static HidDeviceInfo Info(string vid, string pid, string? page, string? usage,
        int input, int output, int feature, string? reportId, string? path = null)
        => new()
        {
            DevicePath = path ?? $"test-{vid}-{pid}",
            VendorId = ParseHex(vid),
            ProductId = ParseHex(pid),
            UsagePage = ParseOptionalHex(page),
            Usage = ParseOptionalHex(usage),
            InputReportLength = (ushort)input,
            OutputReportLength = (ushort)output,
            FeatureReportLength = (ushort)feature,
            OutputReportId = string.IsNullOrWhiteSpace(reportId) ? null : (byte)ParseHex(reportId),
        };

    private static ushort ParseHex(string text) => (ushort)ParseOptionalHex(text);

    private static ushort ParseOptionalHex(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var s = text.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
        return ushort.Parse(s, System.Globalization.NumberStyles.HexNumber);
    }

    private sealed class GoldenData
    {
        public int SchemaVersion { get; set; }
        public List<GoldenCase> Cases { get; set; } = [];
    }

    private sealed class GoldenCase
    {
        public string Name { get; set; } = "";
        public string Vid { get; set; } = "";
        public string Pid { get; set; } = "";
        public string? UsagePage { get; set; }
        public string? Usage { get; set; }
        public int InputLength { get; set; }
        public int OutputLength { get; set; }
        public int FeatureLength { get; set; }
        public string? ReportId { get; set; }
        public string? ReportedVid { get; set; }
        public string? ReportedPid { get; set; }
        public string? Path { get; set; }
        public string State { get; set; } = "";
        public string Model { get; set; } = "";
        public string Protocol { get; set; } = "";
        public bool Claimable { get; set; }
        public string Source { get; set; } = "";
    }
}
