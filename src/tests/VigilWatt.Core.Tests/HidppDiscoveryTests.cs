using VigilWatt.Core.Devices;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Logitech;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 罗技直连、跨链路身份和同一接收器的发现重试，不接触硬件。
/// 2026/12/26 16:20:00 Codex
/// </summary>
public sealed class HidppDiscoveryTests
{
    private static HidDeviceInfo Info(ushort pid, byte col, string instance = "ab12", string mi = "02",
        string serial = "", byte? report = null, string? path = null)
    {
        ushort length = col switch { 1 => 7, 2 => 20, _ => 32 };
        return new HidDeviceInfo
        {
            DevicePath = path ?? $@"\\?\HID#VID_046D&PID_{pid:X4}&MI_{mi}&Col{col:X2}#7&{instance}&0&{col - 1:X4}#{{guid}}",
            VendorId = 0x046D, ProductId = pid, UsagePage = 0xFF00, Usage = col,
            InputReportLength = length, OutputReportLength = length, SerialNumber = serial,
            OutputReportId = report ?? (byte)(col == 1 ? 0x10 : col == 2 ? 0x11 : 0x20)
        };
    }

    [Fact]
    public void G502DirectHasNoPairingSlotsAndOnlyOneChannel()
    {
        var direct = Info(0xC08D, 2);
        var routes = HidppDiscovery.Plan([Info(0xC08D, 1), direct, Info(0xC08D, 4), Info(0xC539, 2)]).ToList();
        Assert.Equal(2, routes.Count);
        Assert.Same(direct, routes[0].Primary);
        Assert.Null(routes[0].Alternate);
        Assert.NotNull(HidppCatalog.FindDirect(direct.ProductId));
        Assert.Null(HidppCatalog.FindReceiver(direct.ProductId));
        Assert.Equal(0, HidppCatalog.MaxSlots(direct.ProductId));
        Assert.Equal(1, HidppCatalog.MaxSlots(0xC539));
        Assert.Equal(1, HidppCatalog.MaxSlots(0xFFFF));
    }

    [Fact]
    public void UnifyingKeepsPhysicalReceiversSeparateRegardlessOfEnumerationOrder()
    {
        var first = Info(0xC52B, 1);
        var second = Info(0xC52B, 1, "ef34");
        var longOne = Info(0xC52B, 2);
        var longTwo = Info(0xC52B, 2, "ef34");
        var routes = HidppDiscovery.Plan([longTwo, first, Info(0xC52B, 4), longOne, second]).ToArray();
        Assert.Equal(2, routes.Length);
        Assert.Same(longOne, routes.Single(r => r.Primary == first).Alternate);
        Assert.Same(longTwo, routes.Single(r => r.Primary == second).Alternate);
    }

    [Fact]
    public void AmbiguousOrMismatchedCollectionsCannotBecomeAlternates()
    {
        var shortOne = Info(0xC52B, 1);
        var longOne = Info(0xC52B, 2);
        foreach (var other in new[] { Info(0xC52B, 2, mi: "03"), Info(0xC52B, 2, serial: "other"),
                     Info(0xC52B, 2, report: 0x20), Info(0xC52B, 2, path: "unknown") })
            Assert.All(HidppDiscovery.Plan([shortOne, other]), route => Assert.Null(route.Alternate));
        Assert.Null(Assert.Single(HidppDiscovery.Plan([shortOne, longOne, longOne])).Alternate);
        Assert.Null(Assert.Single(HidppDiscovery.Plan([Info(0xC52B, 1, path: "a"),
            Info(0xC52B, 2, path: "b")])).Alternate);
        Assert.Same(longOne, Assert.Single(HidppDiscovery.Plan([longOne])).Primary);
    }

    [Theory]
    [InlineData(0xC532, 1)]
    [InlineData(0xC548, 2)]
    [InlineData(0xC539, 2)]
    public void OtherReceiversKeepPreference(int pid, int usage)
    {
        var route = Assert.Single(HidppDiscovery.Plan([Info((ushort)pid, 1), Info((ushort)pid, 2)]));
        Assert.Equal((ushort)usage, route.Primary.Usage);
        Assert.Null(route.Alternate);
    }

    [Fact]
    public void OnlyAnEntireSilentScanCanSpendOneRetry()
    {
        Assert.True(HidppDiscovery.NextUsesLong(true, false, false, 6, 6, true));
        Assert.False(HidppDiscovery.NextUsesLong(true, false, false, 6, 5, true));
        Assert.False(HidppDiscovery.NextUsesLong(false, false, false, 6, 6, true));
        Assert.False(HidppDiscovery.NextUsesLong(true, false, false, 6, 6, false));
        Assert.False(HidppDiscovery.NextUsesLong(true, true, true, 6, 6, true));
        Assert.False(HidppDiscovery.NextUsesLong(true, false, true, 6, 6, true));
    }

    [Theory]
    [InlineData("timeout", 1)]
    [InlineData("denied", 0)]
    [InlineData("read-error", 0)]
    [InlineData("protocol-error", 0)]
    [InlineData("reply", 0)]
    [InlineData("receiver-info", 0)]
    public void OnlyCompletedSilentSlotQueriesCount(string scenario, int expected)
    {
        using var stream = new ProbeStream(scenario);
        using var io = new HidppIO(new HidDeviceHandle(Info(0xC52B, 1), stream))
        {
            WritesAllowed = () => scenario != "denied"
        };
        var reply = scenario == "receiver-info"
            ? io.Request(255, 0x83B5, [3], ActiveOperation.IdentityQuery, patchSw: false, timeout: TimeSpan.FromMilliseconds(100))
            : io.Request(1, 0x0010, [0, 0, 23], ActiveOperation.DiscoveryProbe, timeout: TimeSpan.FromMilliseconds(100));
        Assert.Equal(scenario == "reply", reply != null);
        Assert.Equal(expected, io.SilentProbes);
        Assert.Equal(scenario == "denied" ? 0 : 1, stream.Writes);
    }

    private sealed class ProbeStream(string scenario) : MemoryStream
    {
        public int Writes { get; private set; }
        private readonly TaskCompletionSource<int> _read = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Writes++;
            return Task.CompletedTask;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            if (scenario == "read-error") return Task.FromException<int>(new IOException());
            if (scenario is "timeout" or "receiver-info") return _read.Task;
            byte[] input = scenario == "reply" ? [0x10, 1, 0, 0x1B, 4, 0, 23] : [0x10, 1, 0xFF, 0, 0x1B, 1, 0];
            input.CopyTo(buffer, offset);
            return Task.FromResult(input.Length);
        }

        protected override void Dispose(bool disposing)
        {
            _read.TrySetResult(0);
            base.Dispose(disposing);
        }
    }

    private static byte[] Identity() => [1, 11, 2, 1, 2, 3, 4, 0, 12, 0x40, 0x7F, 0xC0, 0x8D, 0, 0, 0, 0, 0];

    private static DeviceStatus Mouse(string id, ushort pid, byte[] identity) => new()
    {
        Id = id, Name = "G502", Source = DeviceSource.Hid24G, BatteryPercent = 73,
        Link = HidppCodec.ParseDisplayLink(pid, identity), SessionId = 1
    };

    [Fact]
    public void OnlyMatchedDirectAndReceiverCollapseAcrossHotplug()
    {
        var receiver = Mouse("radio", 0xC539, Identity());
        var cable = Mouse("usb", 0xC08D, Identity());
        receiver.LastUpdated = cable.LastUpdated.AddSeconds(-1);
        Assert.Same(receiver, Assert.Single(DeviceDisplayDeduplicator.Dedupe([receiver])));
        Assert.Same(cable, Assert.Single(DeviceDisplayDeduplicator.Dedupe([receiver, cable])));
        cable.IsOnline = false;
        Assert.Same(receiver, Assert.Single(DeviceDisplayDeduplicator.Dedupe([receiver, cable])));
        cable.IsOnline = true;
        var other = Mouse("other", 0xC539, Identity());
        Assert.Equal(2, DeviceDisplayDeduplicator.Dedupe([receiver, other]).Count);
        Assert.Equal(3, DeviceDisplayDeduplicator.Dedupe([receiver, other, cable]).Count);
        var unit = Identity();
        unit[3]++;
        Assert.Equal(2, DeviceDisplayDeduplicator.Dedupe([receiver, Mouse("other", 0xC08D, unit)]).Count);
        var stored = cable.Clone();
        Assert.NotNull(stored.Link);
        DeviceStatusMerger.Apply(stored, new DeviceStatus { Id = "usb", Name = "G502", Source = DeviceSource.Hid24G, SessionId = 2 });
        Assert.Null(stored.Link);
    }

    [Fact]
    public void InvalidUnitModelTransportOrShortResponseCannotLink()
    {
        var data = Identity();
        Assert.Null(HidppCodec.ParseDisplayLink(0xC548, data));
        Assert.Null(HidppCodec.ParseDisplayLink(0xC08D, data.AsSpan(0, 14)));
        data[8] = 4;
        Assert.Null(HidppCodec.ParseDisplayLink(0xC08D, data));
        data[8] = 12;
        data[9]++;
        Assert.Null(HidppCodec.ParseDisplayLink(0xC08D, data));
        data = Identity();
        data.AsSpan(3, 4).Clear();
        Assert.Null(HidppCodec.ParseDisplayLink(0xC08D, data));
        data.AsSpan(3, 4).Fill(255);
        Assert.Null(HidppCodec.ParseDisplayLink(0xC08D, data));
    }
}
