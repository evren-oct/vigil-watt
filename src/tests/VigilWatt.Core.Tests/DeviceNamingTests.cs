using System.Text.Json;
using VigilWatt.Core.Models;
using VigilWatt.Core.Settings;
using Xunit;

namespace VigilWatt.Core.Tests;

public class DeviceNamingTests
{
    [Theory]
    [InlineData("Mchose", "迈从", "MCHOSE", "G87", "迈从 G87")]
    [InlineData("Mchose", "迈从", "MCHOSE", "迈从G87", "迈从 G87")]
    [InlineData("Mchose", "迈从", "MCHOSE", "MCHOSE G87 V2 (1K)", "迈从 G87 V2 (1K)")]
    [InlineData("Mchose", "迈从", "MCHOSE", "Wireless Receiver", "Wireless Receiver")]
    [InlineData("Rapoo", "雷柏", "RAPOO", "雷柏 RAPOO VT3", "雷柏 VT3")]
    [InlineData("Rapoo", "雷柏", "RAPOO", "RAPOOX VT3", "RAPOOX VT3")]
    [InlineData("Ganss", "高斯 / 狼蛛", "GANSS / AULA", "AULA F108 Pro", "狼蛛 F108 Pro")]
    [InlineData("Atk", "ATK", "ATK", "VXE R1 Pro", "VXE R1 Pro")]
    [InlineData("HecateWireless", "漫步者电竞（查询型）", "HECATE (Query)", "HECATE G3M Pro", "漫步者电竞 G3M Pro")]
    public void FormatsOnce(string key, string zh, string en, string raw, string expected)
    {
        var result = DeviceNameFormatter.Format(raw, key, zh, en);
        Assert.Equal(expected, result.FullName);
        Assert.Equal(expected, DeviceNameFormatter.Format(result.FullName, key, zh, en).FullName);
    }

    [Fact]
    public void KeepsAliasAndModel()
    {
        Assert.Equal(("MCHOSE G87", "G87"),
            DeviceNameFormatter.Format("G87", "Mchose", "迈从", "MCHOSE", useEnglish: true));
        Assert.Equal(("书房  G87", "书房  G87"),
            DeviceNameFormatter.Format("G87", "Mchose", "迈从", "MCHOSE", "书房  G87"));
    }

    [Fact]
    public void LegacyRenameKeepsMembershipWithoutClaimingOtherDevices()
    {
        var settings = new AppSettings { TaskbarBatterySelectedDevices = ["G87", "g87", " "] };
        var old = TaskbarSelection.Read(settings);
        Assert.Null(settings.TaskbarBatterySelectionV2);
        Assert.Single(old.PendingLegacyNames);
        var updated = old.Rename("a", "G87", "工作").Rename("b", "VT3", "G87");
        Assert.True(updated.Selected("a", "工作"));
        Assert.False(updated.Selected("b", "G87"));
        Assert.True(updated.Selected("c", "g87"));
        Assert.False(updated.Selected("d", "VT3"));
    }

    [Fact]
    public void ExplicitSelectionSurvivesRoundTripAndClearOverridesOldFields()
    {
        var settings = new AppSettings
        {
            TaskbarBatterySelectionV2 = new(["a"], [], []),
            TaskbarBatterySelectedDevices = ["G87"]
        };
        var restored = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;
        var selected = TaskbarSelection.Read(restored);
        Assert.False(selected.IsAll);
        Assert.True(selected.Selected("a", "办公室键盘"));
        Assert.False(selected.Selected("b", "G87"));
        restored.TaskbarBatterySelectionV2 = new([], [], []);
        Assert.True(TaskbarSelection.Read(restored).IsAll);
    }

    [Fact]
    public void CorruptSelectionCannotSilentlyEnableAll()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AppSettings>(
            """{"TaskbarBatterySelectionV2":{"DeviceIds":null}}"""));
    }

    [Fact]
    public void FailedCommitKeepsPreviousSelection()
    {
        var settings = new AppSettings { TaskbarBatterySelectedDevices = ["G87"] };
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "settings.json");
            File.WriteAllText(path, "{");
            Assert.False(settings.TrySaveTaskbarSelectionAt(path, new(["a"], [], []), ["VT3"]));
            Assert.Null(settings.TaskbarBatterySelectionV2);
            Assert.Equal("G87", Assert.Single(settings.TaskbarBatterySelectedDevices));
            Assert.Equal("{", File.ReadAllText(path));
        }
        finally { dir.Delete(true); }
    }
}
