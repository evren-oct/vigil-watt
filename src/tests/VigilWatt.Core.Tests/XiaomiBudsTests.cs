using VigilWatt.Core.Devices;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Xiaomi;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 小米/Redmi 耳机适配用的 SAFER+、RFCOMM 帧与 TLV 电量解析。
/// 2026/12/08 18:36:50 home
/// S1 是唯一的真机向量：算法错一个字节就对不上，且耳机不会报错、只会全程静默。
/// </summary>
public class XiaomiBudsTests
{
    /// <summary>真机抓包：Redmi Buds 5 Pro 给出的挑战与它认可的应答。</summary>
    private const string RealChallenge = "9762E8A1836D32CC4B7B8605C553545F";
    private const string RealAnswer = "F7FE2D0211BAB715EFE4C33AC740574D";

    [Fact]
    public void S1_真机挑战应答必须逐字节一致()
    {
        byte[] challenge = Convert.FromHexString(RealChallenge);
        byte[] answer = SaferPlus.ChallengeResponse(challenge);

        Assert.Equal(RealAnswer, Convert.ToHexString(answer));
    }

    [Fact]
    public void S2_不同挑战不能给出相同应答()
    {
        var first = SaferPlus.ChallengeResponse(Convert.FromHexString(RealChallenge));
        var second = SaferPlus.ChallengeResponse(new byte[16]);

        Assert.NotEqual(Convert.ToHexString(first), Convert.ToHexString(second));
    }

    [Fact]
    public void S3_块或密钥长度不对要直接报错而不是算出一个假应答()
    {
        Assert.Throws<ArgumentException>(() => SaferPlus.Encrypt(new byte[15], new byte[16]));
        Assert.Throws<ArgumentException>(() => SaferPlus.Encrypt(new byte[16], new byte[17]));
    }

    [Fact]
    public void F1_请求帧没有00填充_应答帧有()
    {
        byte[] request = XiaomiBudsFrame.BuildPhoneRequest(
            XiaomiBudsFrame.OpGetDeviceInfo, 0x00, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF });
        Assert.Equal("FEDCBAC4020005" + "00" + "FFFFFFFF" + "EF", Convert.ToHexString(request));

        byte[] response = XiaomiBudsFrame.BuildResponse(
            XiaomiBudsFrame.OpGetDeviceInfo, 0x00, new byte[] { 0x01 });
        Assert.Equal("FEDCBA" + "04" + "020003" + "00" + "00" + "01" + "EF", Convert.ToHexString(response));
    }

    [Fact]
    public void F2_一次读取里塞了多条帧要能全部拆出来()
    {
        byte[] a = XiaomiBudsFrame.BuildResponse(XiaomiBudsFrame.OpAuthConfirm, 0x01, new byte[] { 0x01 });
        byte[] b = XiaomiBudsFrame.BuildResponse(XiaomiBudsFrame.OpAuthChallenge, 0x02, new byte[] { 0x01, 0x02 });

        var frames = XiaomiBudsFrame.ParseStream(a.Concat(b).ToArray());

        Assert.Equal(2, frames.Count);
        Assert.Equal(XiaomiBudsFrame.OpAuthConfirm, frames[0].Opcode);
        Assert.Equal((byte)0x02, frames[1].Seq);
    }

    [Fact]
    public void F3_长度不自洽的残帧要丢掉不能猜()
    {
        byte[] truncated = XiaomiBudsFrame
            .BuildResponse(XiaomiBudsFrame.OpGetDeviceInfo, 0x00, new byte[] { 0x01, 0x02, 0x03 })
            .AsSpan(0, 8).ToArray();

        Assert.Empty(XiaomiBudsFrame.ParseStream(truncated));
    }

    [Fact]
    public void D1_设备信息里的电量字段解出三路读数()
    {
        // [12][00]"Redmi Buds 5 Pro" + [04][07][4B][5A][FF]
        byte[] payload = BuildDeviceInfoPayload(new byte[] { 0x4B, 0x5A, 0xFF });
        var frame = XiaomiBudsFrame.ParseStream(
            XiaomiBudsFrame.BuildResponse(XiaomiBudsFrame.OpGetDeviceInfo, 0x00, payload))[0];

        Assert.True(XiaomiBudsCodec.TryReadBattery(frame, out var battery));
        Assert.Equal(75, battery.Left);
        Assert.Equal(90, battery.Right);
        Assert.Null(battery.Case);
        Assert.Equal(75, battery.Percent);          // 取较低的那只
        Assert.Equal(ChargingState.Discharging, battery.Charging);
    }

    [Fact]
    public void D2_两只耳机都读不到时退回充电仓的电量()
    {
        byte[] payload = BuildDeviceInfoPayload(new byte[] { 0xFF, 0xFF, 0x64 });
        var frame = XiaomiBudsFrame.ParseStream(
            XiaomiBudsFrame.BuildResponse(XiaomiBudsFrame.OpGetDeviceInfo, 0x00, payload))[0];

        Assert.True(XiaomiBudsCodec.TryReadBattery(frame, out var battery));
        Assert.Equal(100, battery.Percent);
        Assert.Equal(ChargingState.Full, battery.Charging);
    }

    [Fact]
    public void D3_设备名文本不能被当成电量()
    {
        // REPORT_STATUS 的 id 00 承载电量，但设备信息里的 id 00 是名字——
        // 不做长度/取值范围校验就会把 "Red" 读成 82%/101%/100%。
        byte[] payload = new byte[] { 0x12, 0x00 }
            .Concat(System.Text.Encoding.ASCII.GetBytes("Redmi Buds 5 Pro")).ToArray();
        var frame = XiaomiBudsFrame.ParseStream(
            XiaomiBudsFrame.BuildResponse(XiaomiBudsFrame.OpReportStatus, 0x00, payload))[0];

        Assert.False(XiaomiBudsCodec.TryReadBattery(frame, out _));
    }

    [Fact]
    public void D4_最高位是充电标志不是电量的一部分()
    {
        // 0x80|75 = 0xCB：电量 75%、正在充电
        byte[] payload = BuildDeviceInfoPayload(new byte[] { 0xCB, 0xCB, 0xFF });
        var frame = XiaomiBudsFrame.ParseStream(
            XiaomiBudsFrame.BuildResponse(XiaomiBudsFrame.OpGetDeviceInfo, 0x00, payload))[0];

        Assert.True(XiaomiBudsCodec.TryReadBattery(frame, out var battery));
        Assert.Equal(75, battery.Left);
        Assert.True(battery.LeftCharging);
        Assert.Equal(ChargingState.Charging, battery.Charging);
    }

    /// <summary>
    /// 同一台耳机还会被经典蓝牙通道上报一次，那条没有分项。
    /// 合并规则若写成无条件覆盖，刚读到的左/右/仓会被空值洗掉，界面上那行字会闪没。
    /// </summary>
    [Fact]
    public void D5_经典通道的无分项上报不能清空分体电量()
    {
        var status = new DeviceStatus
        {
            Id = "btc:x", Name = "Redmi Buds 5 Pro", Source = DeviceSource.BluetoothClassic,
            BatteryPercent = 80, PartLeftPercent = 80, PartRightPercent = 80, PartCasePercent = 100,
        };
        var incoming = new DeviceStatus
        {
            Id = "btc:x", Name = "Redmi Buds 5 Pro", Source = DeviceSource.BluetoothClassic,
            BatteryPercent = 80,
        };

        DeviceStatusMerger.Apply(status, incoming);

        Assert.Equal(80, status.PartLeftPercent);
        Assert.Equal(80, status.PartRightPercent);
        Assert.Equal(100, status.PartCasePercent);
    }

    /// <summary>反过来：耳机取出后仓确实要变回未知，所以不能写成"逐字段非空才覆盖"。</summary>
    [Fact]
    public void D6_耳机取出后仓电量要变回未知()
    {
        var status = new DeviceStatus
        {
            Id = "btc:x", Name = "Redmi Buds 5 Pro", Source = DeviceSource.BluetoothClassic,
            BatteryPercent = 80, PartLeftPercent = 80, PartRightPercent = 80, PartCasePercent = 100,
        };
        var incoming = new DeviceStatus
        {
            Id = "btc:x", Name = "Redmi Buds 5 Pro", Source = DeviceSource.BluetoothClassic,
            BatteryPercent = 80, PartLeftPercent = 80, PartRightPercent = 80,
        };

        DeviceStatusMerger.Apply(status, incoming);

        Assert.Null(status.PartCasePercent);
    }

    /// <summary>
    /// 左耳从 81 掉到 80、右耳仍是 80 时，整体 min 还是 80。
    /// 变化判定若只看整体，界面会一直显示旧的"左 81%"，用户看到的就是"变化不及时"。
    /// </summary>
    [Fact]
    public void D7_只有分项变化也要判定为有变化()
    {
        var stored = new DeviceStatus
        {
            Id = "btc:x", Name = "Redmi Buds 5 Pro", Source = DeviceSource.BluetoothClassic,
            BatteryPercent = 80, PartLeftPercent = 81, PartRightPercent = 80,
        };
        var incoming = new DeviceStatus
        {
            Id = "btc:x", Name = "Redmi Buds 5 Pro", Source = DeviceSource.BluetoothClassic,
            BatteryPercent = 80, PartLeftPercent = 80, PartRightPercent = 80,
        };

        Assert.True(DeviceChangeDetector.HasChanged(stored, incoming));

        // 完全相同的分项不应产生无谓刷新（否则每分钟都在重建整行）
        var same = new DeviceStatus
        {
            Id = "btc:x", Name = "Redmi Buds 5 Pro", Source = DeviceSource.BluetoothClassic,
            BatteryPercent = 80, PartLeftPercent = 81, PartRightPercent = 80,
        };
        Assert.False(DeviceChangeDetector.HasChanged(stored, same));
    }

    /// <summary>缺失部件不占位：耳机取出后仓未知，写"仓 --"只会让人以为读失败了。</summary>
    [Fact]
    public void D8_分体文本缺失部件不占位()
    {
        Assert.Equal("左 80% · 右 90%", DeviceStatusFormatter.PartsText(80, 90, null));
        Assert.Equal("仓 100%", DeviceStatusFormatter.PartsText(null, null, 100));
        Assert.Equal("", DeviceStatusFormatter.PartsText(null, null, null));
    }

    /// <summary>贴片空间紧张：左右相同就退回单值，别为了"80/80"白占两个字宽。</summary>
    [Fact]
    public void D9_贴片紧凑文本规则()
    {
        var same = new DeviceStatus
        {
            Id = "x", Name = "n", Source = DeviceSource.BluetoothClassic,
            BatteryPercent = 80, PartLeftPercent = 80, PartRightPercent = 80,
        };
        Assert.Equal("80%", DeviceStatusFormatter.CompactPartsText(same));

        var diff = new DeviceStatus
        {
            Id = "x", Name = "n", Source = DeviceSource.BluetoothClassic,
            BatteryPercent = 80, PartLeftPercent = 80, PartRightPercent = 90,
        };
        Assert.Equal("80/90%", DeviceStatusFormatter.CompactPartsText(diff));

        var single = new DeviceStatus
        {
            Id = "x", Name = "n", Source = DeviceSource.BluetoothClassic, BatteryPercent = 55,
        };
        Assert.Equal("55%", DeviceStatusFormatter.CompactPartsText(single));
    }

    /// <summary>
    /// 系统经典蓝牙通道也会给同一台耳机报一个粗略单值（实测 85%）。
    /// 它若覆盖过来，"左 85 / 右 90"就塌成一个数，分体显示直接失效。
    /// </summary>
    [Fact]
    public void D10_单值通道不能抹掉分体读数()
    {
        var status = new DeviceStatus
        {
            Id = "btc:x", Name = "Redmi Buds 5 Pro", Source = DeviceSource.BluetoothClassic,
            BatteryPercent = 85, PartLeftPercent = 85, PartRightPercent = 90,
        };
        var fromClassic = new DeviceStatus
        {
            Id = "btc:x", Name = "Redmi Buds 5 Pro", Source = DeviceSource.BluetoothClassic,
            BatteryPercent = 88,
        };

        DeviceStatusMerger.Apply(status, fromClassic);

        Assert.Equal(85, status.BatteryPercent);
        Assert.Equal(85, status.PartLeftPercent);
        Assert.Equal(90, status.PartRightPercent);
    }

    /// <summary>反过来，普通单值设备（键盘/鼠标）的更新不能被这条规则误伤。</summary>
    [Fact]
    public void D11_普通单值设备照常更新()
    {
        var status = new DeviceStatus
        {
            Id = "mchose:x", Name = "G87", Source = DeviceSource.Hid24G, BatteryPercent = 50,
        };
        var incoming = new DeviceStatus
        {
            Id = "mchose:x", Name = "G87", Source = DeviceSource.Hid24G, BatteryPercent = 40,
        };

        DeviceStatusMerger.Apply(status, incoming);

        Assert.Equal(40, status.BatteryPercent);
    }

    /// <summary>按真机布局拼一条设备信息应答：设备名 TLV 在前，电量 TLV 在后。</summary>
    private static byte[] BuildDeviceInfoPayload(byte[] triple)
    {
        const string name = "Redmi Buds 5 Pro";
        var payload = new List<byte> { (byte)(1 + name.Length), 0x00 };
        payload.AddRange(System.Text.Encoding.ASCII.GetBytes(name));
        payload.Add(0x04);
        payload.Add(XiaomiBudsCodec.TlvBatteryInDeviceInfo);
        payload.AddRange(triple);
        return payload.ToArray();
    }
}
