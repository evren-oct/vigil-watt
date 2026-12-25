using VigilWatt.Core.Devices;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Compx;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 验证会话代次拒绝迟到状态、旧释放不删除新确认。
/// 2026/12/21 22:30:00 20211
/// </summary>
public sealed class SessionBoundaryTests
{
    [Fact]
    public void OldStatusCannotReplaceNewSession()
    {
        var sessions = new DeviceSessionRegistry();

        Assert.True(sessions.Accept("mchose:test", 10));
        Assert.True(sessions.Accept("mchose:test", 12));
        Assert.False(sessions.Accept("mchose:test", 10));
        Assert.True(sessions.Accept("mchose:test", 12));
    }

    [Fact]
    public void OldSessionReleaseDoesNotEraseNewSharedConfirmation()
    {
        CompxSharedIdentity.ResetForTests();
        var info = new HidDeviceInfo
        {
            DevicePath = "shared-path",
            VendorId = 0x3554,
            ProductId = 0xFA09,
            UsagePage = 0xFF02,
            Usage = 0x0002,
            InputReportLength = 20,
            OutputReportLength = 20,
            Product = "shared",
        };
        using var oldHandle = new HidDeviceHandle(info, new MemoryStream());
        oldHandle.Authorize(_ => true);
        CompxSharedIdentity.Record(oldHandle, CompxSharedBrand.Mchose);

        using var newHandle = new HidDeviceHandle(info, new MemoryStream());
        newHandle.Authorize(_ => true);
        CompxSharedIdentity.Record(newHandle, CompxSharedBrand.Aula);

        CompxSharedIdentity.Forget(oldHandle);
        Assert.Equal("Aula", CompxSharedIdentity.Snapshot()[CompxSharedIdentity.KeyOf(info)]);
    }

    [Fact]
    public async Task LateMergeAfterNewSessionDoesNotRestoreOldTelemetry()
    {
        var stored = new DeviceStatus
        {
            Id = "test", Name = "old", Source = DeviceSource.Hid24G, SessionId = 1,
            BatteryPercent = 76, Protocol = "old",
            Pointer = new PointerTelemetry { DpiX = TelemetryValue<int>.Reported(1600, DateTimeOffset.Now) },
        };
        var old = stored.Clone();
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task LateUpdate()
        {
            await resume.Task;
            DeviceStatusMerger.Apply(stored, old);
        }
        var delayed = LateUpdate();
        var next = new DeviceStatus
        {
            Id = stored.Id, Name = "new", Source = stored.Source, SessionId = 2, BatteryPercent = 59,
        };
        DeviceStatusMerger.Apply(stored, next);
        resume.SetResult();
        await delayed;
        Assert.Equal(2, stored.SessionId);
        Assert.Equal(59, stored.BatteryPercent);
        Assert.Empty(stored.Protocol);
        Assert.False(stored.Pointer.HasAny);
    }

    [Fact]
    public void DeviceStatusCloneKeepsSessionId()
    {
        var status = new DeviceStatus
        {
            Id = "mchose:test",
            Name = "test",
            Source = DeviceSource.Hid24G,
            SessionId = 42,
        };

        Assert.Equal(42, status.Clone().SessionId);
    }
}
