using System.Runtime.InteropServices;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.XInput;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： XInput 手柄监视器的回归：四档电量映射、链路推断、槽位↔设备节点配对、上线/变化/断开推送。
/// 2026/12/31 起因：盖世小鸡 G7 Pro 的接收器（3537:1004，XGIP10）整台是 Xbox 协议复合设备、没有任何 HID 接口，
/// GameInput 对第三方 XGIP 返回 E_NOTIMPL，只剩 XInput 一条路。
/// </summary>
public sealed class XInputGamepadWatcherTests
{
    private static XInputDeviceNode G7Pro() => new(
        @"USB\VID_3537&PID_1004\0000F810C5588C3D", 0x3537, 0x1004, "0000F810C5588C3D", "GameSir-G7 Pro", XInputBus.Usb);

    private static XInputReading Reading(uint slot = 0, XInputBatteryLevel level = XInputBatteryLevel.Full,
        XInputBatteryType type = XInputBatteryType.Alkaline, bool wireless = true)
        => new(slot, new XInputCaps { Type = 1, SubType = 1, Flags = wireless ? XInputCapsFlags.Wireless : (ushort)0 },
            new XInputBatteryInformation { BatteryType = type, BatteryLevel = level });

    private sealed class FakeBackend(params XInputReading[] readings) : IXInputBackend
    {
        public List<XInputReading> Readings { get; } = [.. readings];
        public bool IsAvailable => true;
        public bool TryGetGamepad(uint slot, out XInputReading reading)
        {
            reading = Readings.FirstOrDefault(r => r.Slot == slot);
            return Readings.Any(r => r.Slot == slot);
        }
    }

    [Theory]
    [InlineData(3, 100)]   // Full
    [InlineData(2, 60)]    // Medium
    [InlineData(1, 30)]    // Low
    [InlineData(0, 10)]    // Empty
    public void FourLevelsMapToRepresentativePercent(int level, int expected)
        => Assert.Equal(expected, XInputBatteryMap.PercentOf(new() { BatteryType = XInputBatteryType.Alkaline, BatteryLevel = (XInputBatteryLevel)level }));

    [Fact]
    public void WiredOrUnknownLevelIsNotAPercent()
    {
        // 插线时 XInput 恒报 WIRED/FULL：那是"由 USB 供电"，不代表电池满
        Assert.Null(XInputBatteryMap.PercentOf(new() { BatteryType = XInputBatteryType.Wired, BatteryLevel = XInputBatteryLevel.Full }));
        Assert.Null(XInputBatteryMap.PercentOf(new() { BatteryType = XInputBatteryType.Nimh, BatteryLevel = XInputBatteryLevel.Unknown }));
        Assert.Equal(ChargingState.Unknown, XInputBatteryMap.ChargingOf(new() { BatteryType = XInputBatteryType.Wired, BatteryLevel = XInputBatteryLevel.Full }));
        Assert.Equal(ChargingState.Discharging,
            XInputBatteryMap.ChargingOf(new() { BatteryType = XInputBatteryType.Alkaline, BatteryLevel = XInputBatteryLevel.Medium }));
    }

    [Fact]
    public void ConnectionFollowsWirelessFlagAndBus()
    {
        var wireless = new XInputCaps { Flags = XInputCapsFlags.Wireless };
        var onBattery = new XInputBatteryInformation { BatteryType = XInputBatteryType.Alkaline, BatteryLevel = XInputBatteryLevel.Full };
        var dongle = XInputBatteryMap.ConnectionOf(wireless, XInputBus.Usb, onBattery);
        Assert.Equal(ConnectionKind.Wireless24G, dongle.Value);
        Assert.Equal(TelemetrySource.Inferred, dongle.Source);   // USB 接收器 → 2.4G 是推断

        var bluetooth = XInputBatteryMap.ConnectionOf(wireless, XInputBus.Bluetooth, onBattery);
        Assert.Equal(ConnectionKind.Bluetooth, bluetooth.Value);
        Assert.Equal(TelemetrySource.DeviceReported, bluetooth.Source);

        Assert.False(XInputBatteryMap.ConnectionOf(wireless, XInputBus.Unknown, onBattery).HasValue);   // 无线但总线不明：不猜

        // 第三方 XGIP 接收器可能不报 WIRELESS 能力位：电池类型不是 WIRED 就是在靠电池供电 → 无线
        var byBattery = XInputBatteryMap.ConnectionOf(new XInputCaps(), XInputBus.Usb, onBattery);
        Assert.Equal(ConnectionKind.Wireless24G, byBattery.Value);

        var wired = XInputBatteryMap.ConnectionOf(new XInputCaps(), XInputBus.Usb,
            new XInputBatteryInformation { BatteryType = XInputBatteryType.Wired, BatteryLevel = XInputBatteryLevel.Full });
        Assert.Equal(ConnectionKind.Wired, wired.Value);
        Assert.Equal("2.4G", DeviceConnectionInfo.Label(dongle, DeviceSource.Hid24G));
    }

    [Fact]
    public void PairingRequiresEqualCounts()
    {
        var one = new[] { Reading(slot: 1) };
        var node = new[] { G7Pro() };
        Assert.Same(node[0], Assert.Single(XInputBatteryMap.Pair(one, node)));

        // 数量不等：身份未知，全部 null（XInput 不给 VID/PID，不能猜）
        Assert.All(XInputBatteryMap.Pair([Reading(), Reading(slot: 1)], node), Assert.Null);
        Assert.All(XInputBatteryMap.Pair(one, [G7Pro(), G7Pro() with { InstanceId = @"USB\VID_045E&PID_0B12\9BB5CBFE", VendorId = 0x045E, ProductId = 0x0B12 }]), Assert.Null);
        Assert.Empty(XInputBatteryMap.Pair([], node));

        // 相等时按槽位升序 ↔ 实例 ID 升序
        var a = G7Pro() with { InstanceId = @"USB\VID_045E&PID_0B12\A" };
        var b = G7Pro() with { InstanceId = @"USB\VID_3537&PID_1004\B" };
        var paired = XInputBatteryMap.Pair([Reading(slot: 2), Reading(slot: 0)], [a, b]);
        Assert.Same(b, paired[0]);   // 返回数组与入参下标对齐：入参第 0 项是槽位 2 → 第二个节点
        Assert.Same(a, paired[1]);   // 槽位 0 → 排序后的第一个节点
    }

    [Theory]
    [InlineData(@"USB\VID_3537&PID_1004\0000F810C5588C3D", "0000F810C5588C3D")]
    [InlineData(@"USB\VID_045E&PID_028E\7&2635C113&0&0004", null)]   // 按端口位置生成的实例 ID，换口就变
    public void SerialOnlyWhenNotAPortPath(string instanceId, string? expected)
        => Assert.Equal(expected, XInputDeviceNodes.SerialFromInstanceId(instanceId));

    [Theory]
    [InlineData(@"USB\VID_3537&PID_1004\X", 1)]              // Usb
    [InlineData(@"BTHENUM\DEV_001122334455\7&X", 2)]         // Bluetooth
    [InlineData(@"ROOT\SYSTEM\Y", 0)]                        // Unknown
    public void BusFromInstanceId(string instanceId, int expected)
        => Assert.Equal((XInputBus)expected, XInputDeviceNodes.BusFromInstanceId(instanceId));

    [Fact]
    public void ServiceAndBusReportedDescKeysMatchDevpkeyHeader()
    {
        // 两个键 fmtid 不同；12-31 真机把服务名键写成了 BusReportedDeviceDesc 的 fmtid + 6，读到的是 BOOLEAN，节点全匹配不上
        Assert.Equal(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), XInputDeviceNodes.ServiceKey.FmtId);
        Assert.Equal(6u, XInputDeviceNodes.ServiceKey.Pid);
        Assert.Equal(new Guid("540B947E-8B40-45BC-A8A2-6A0B894CBDA2"), XInputDeviceNodes.BusReportedDescKey.FmtId);
        Assert.Equal(4u, XInputDeviceNodes.BusReportedDescKey.Pid);
    }

    [Fact]
    public void SlotPlaceholderWithoutControllerIsNotPresent()
    {
        // 手柄休眠后接收器仍占槽位：XInputGetState 成功，但电池信息是占位值（12-31 真机实测三种都见过）
        Assert.False(NativeXInputBackend.IsPresent(new() { BatteryType = XInputBatteryType.Disconnected, BatteryLevel = XInputBatteryLevel.Empty }));
        Assert.False(NativeXInputBackend.IsPresent(new() { BatteryType = (XInputBatteryType)192, BatteryLevel = XInputBatteryLevel.Unknown }));
        Assert.False(NativeXInputBackend.IsPresent(new() { BatteryType = XInputBatteryType.Alkaline, BatteryLevel = XInputBatteryLevel.Unknown }));

        Assert.True(NativeXInputBackend.IsPresent(new() { BatteryType = XInputBatteryType.Alkaline, BatteryLevel = XInputBatteryLevel.Full }));
        Assert.True(NativeXInputBackend.IsPresent(new() { BatteryType = XInputBatteryType.Wired, BatteryLevel = XInputBatteryLevel.Full }));
        Assert.True(NativeXInputBackend.IsPresent(new() { BatteryType = XInputBatteryType.Unknown, BatteryLevel = XInputBatteryLevel.Medium }));
    }

    [Fact]
    public void NativeStructSizesMatchXinputAbi()
    {
        // xinput.h：BATTERY_INFORMATION 2 字节、GAMEPAD 12、STATE 16、CAPS 20。
        // 12-31 真机：CAPS 只声明 4 字节，XInputGetCapabilities 把栈上旁边的电池档位写成了 0（满电显示 10%）
        Assert.Equal(2, Marshal.SizeOf<XInputBatteryInformation>());
        Assert.Equal(12, Marshal.SizeOf<XInputState.XInputGamepad>());
        Assert.Equal(16, Marshal.SizeOf<XInputState>());
        Assert.Equal(20, Marshal.SizeOf<XInputCaps>());
    }

    [Fact]
    public void WatcherPublishesOnConnectChangeAndDisconnect()
    {
        var backend = new FakeBackend(Reading());
        var nodes = new List<XInputDeviceNode> { G7Pro() };
        using var watcher = new XInputGamepadWatcher(backend, () => nodes);
        var pushes = new List<DeviceStatus>();
        watcher.DeviceUpdated += pushes.Add;

        watcher.Refresh();   // 未启动：零读取、零推送
        Assert.Empty(pushes);

        watcher.Start();
        watcher.Refresh();
        var status = Assert.Single(pushes);
        Assert.Equal(XInputGamepadWatcher.IdPrefix + "3537:1004:" + PluginUtils.StableHash(G7Pro().InstanceId), status.Id);
        Assert.Equal("GameSir-G7 Pro", status.Name);
        Assert.Equal(DeviceKind.Gamepad, status.Kind);
        Assert.Equal(100, status.BatteryPercent);
        Assert.Equal(ChargingState.Discharging, status.Charging);
        Assert.Equal(ConnectionKind.Wireless24G, status.Connection.Value);
        Assert.Equal(DeviceSource.Hid24G, status.Source);
        Assert.Equal("VID_3537&PID_1004", status.Usb?.VidPid);
        Assert.StartsWith("XInput 四档电量", status.Protocol);

        watcher.Refresh();   // 读数没变：不重复推送
        Assert.Single(pushes);

        backend.Readings[0] = Reading(level: XInputBatteryLevel.Medium);
        watcher.Refresh();
        Assert.Equal(2, pushes.Count);
        Assert.Equal(60, pushes[1].BatteryPercent);

        backend.Readings.Clear();   // 手柄关机：槽位消失
        watcher.Refresh();
        var gone = pushes[2];
        Assert.False(gone.IsOnline);
        Assert.Equal(60, gone.BatteryPercent);   // 离线保留最后一次读数
        Assert.Empty(watcher.Current);
    }

    [Fact]
    public void UnpairedSlotIsNotShown()
    {
        // 两只手柄但只配到一个节点：身份不明，一只都不显示（宁可漏，不错认）
        var backend = new FakeBackend(Reading(), Reading(slot: 1));
        using var watcher = new XInputGamepadWatcher(backend, () => new List<XInputDeviceNode> { G7Pro() });
        var pushes = 0;
        watcher.DeviceUpdated += _ => pushes++;
        watcher.Start();
        watcher.Refresh();
        Assert.Equal(0, pushes);
        Assert.Empty(watcher.Current);
    }

    [Fact]
    public void WiredKeepsLastKnownPercent()
    {
        var backend = new FakeBackend(Reading());
        using var watcher = new XInputGamepadWatcher(backend, () => new List<XInputDeviceNode> { G7Pro() });
        var pushes = new List<DeviceStatus>();
        watcher.DeviceUpdated += pushes.Add;
        watcher.Start();
        watcher.Refresh();

        // 改用 USB 线连：XInput 报 WIRED/FULL，电量按未知（保留上次读数），链路变有线
        backend.Readings[0] = Reading(level: XInputBatteryLevel.Full, type: XInputBatteryType.Wired, wireless: false);
        watcher.Refresh();
        var wired = pushes[^1];
        Assert.Equal(ConnectionKind.Wired, wired.Connection.Value);
        Assert.Equal(ChargingState.Unknown, wired.Charging);
        Assert.Equal(100, wired.BatteryPercent);
    }

    [Fact]
    public void StopDropsEntriesAndIgnoresLateRefresh()
    {
        var backend = new FakeBackend(Reading());
        using var watcher = new XInputGamepadWatcher(backend, () => new List<XInputDeviceNode> { G7Pro() });
        var pushes = new List<DeviceStatus>();
        watcher.DeviceUpdated += pushes.Add;
        watcher.Start();
        watcher.Refresh();
        watcher.Stop();
        Assert.False(pushes[^1].IsOnline);
        watcher.Refresh();   // 停止后再刷新：不能把条目加回来
        Assert.Equal(2, pushes.Count);
        Assert.Empty(watcher.Current);
    }
}
