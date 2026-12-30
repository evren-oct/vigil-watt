using System.Reflection;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Ganss;
using VigilWatt.Core.Plugins.TurtleBeach;
using VigilWatt.Core.Plugins.Valkyrie;
using VigilWatt.Core.Settings;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 查询型插件的句柄授权回归：基类 <c>AuthorizeHandle</c> 安装的策略默认拒绝一切主机主动操作
/// （<c>AllowsActiveOperation => false</c>），插件必须靠 <c>AllowsActiveOperation</c> / <c>AllowsRequest</c>
/// 放行自己的查询帧与应答读取。2026/12/30 瓦尔基里 / 乌龟海岸都曾因没覆写而"一帧都发不出去"
/// （VK99 永不认领；TB 认领后每轮轮询都失败、熔断百余次、电量永不刷新）。
/// </summary>
public sealed class QueryPluginAuthorizationTests
{
    private const string Vk99Product = "VK99Pro Wireless Receiver";
    private const string StealthProduct = "Stealth 600X Gen 3";

    private static HidDeviceInfo Vk99(string product = Vk99Product, ushort page = 0xFF60) => new()
    {
        DevicePath = @"\\?\hid#vid_05ac&pid_024f&mi_03#test#{4d1e55b2-f16f-11cf-88cb-001111000030}",
        Product = product, VendorId = 0x05AC, ProductId = 0x024F,
        UsagePage = page, Usage = 0x0061, InputReportLength = 33, OutputReportLength = 33, OutputReportId = 0,
    };

    private static HidDeviceInfo Stealth600(ushort page = 0xFF13, ushort usage = 0x0001) => new()
    {
        DevicePath = @"\\?\hid#vid_10f5&pid_2275&mi_03&col02#test#{4d1e55b2-f16f-11cf-88cb-001111000030}",
        Product = StealthProduct, VendorId = 0x10F5, ProductId = 0x2275,
        UsagePage = page, Usage = usage, InputReportLength = 62, OutputReportLength = 62, OutputReportId = 0x06,
    };

    /// <summary>与 GANSS 真机应答同构的 33 字节电量帧：头 20 01 00、[4]=电量、尾字节=前 32 字节之和。</summary>
    private static byte[] Reply(int percent)
    {
        var frame = new byte[33];
        frame[1] = 0x20;
        frame[2] = 0x01;
        frame[4] = (byte)percent;
        int sum = 0;
        for (int i = 0; i < 32; i++) sum += frame[i];
        frame[32] = (byte)sum;
        return frame;
    }

    /// <summary>走基类真实的授权入口（AttachAsync 探测 / 认领后都调它），验证"开关 + 认领判据 + 品牌规则"整条链路。</summary>
    private static void AuthorizeLikeBase(BatteryPluginBase plugin, HidDeviceHandle handle, HidDeviceInfo info)
        => typeof(BatteryPluginBase)
            .GetMethod("AuthorizeHandle", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(plugin, [handle, info, null, null]);

    private static T Protected<T>(BatteryPluginBase plugin, string name)
        => (T)typeof(BatteryPluginBase).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(plugin)!;

    private static async Task WithPluginAsync(string name, Func<Task> action)
    {
        var settings = AppSettings.Load();
        settings.PluginEnabled.TryGetValue(name, out bool previous);
        settings.PluginEnabled[name] = true;
        try { await action(); }
        finally { settings.PluginEnabled[name] = previous; }
    }

    // 收到 OUT 后才交付应答（模拟键盘对查询的应答经中断 IN 管道回来）。
    private sealed class ExchangeStream(byte[]? reply) : MemoryStream
    {
        private readonly TaskCompletionSource<bool> _sent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<byte> Written { get; } = [];

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token)
        {
            await _sent.Task.WaitAsync(token).ConfigureAwait(false);
            if (reply is null) throw new IOException("silent");
            reply.CopyTo(buffer, offset);
            return reply.Length;
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken token)
        {
            Written.AddRange(buffer.Skip(offset).Take(count));
            _sent.TrySetResult(true);
            return Task.CompletedTask;
        }
    }

    // 永不应答（键盘睡着）：读一直挂着，直到窗口到期。
    private sealed class SilentStream : MemoryStream
    {
        private readonly TaskCompletionSource<int> _pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<byte> Written { get; } = [];
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token)
            => _pending.Task.WaitAsync(token);
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken token)
        {
            Written.AddRange(buffer.Skip(offset).Take(count));
            return Task.CompletedTask;
        }
    }

    [Fact]
    public Task Valkyrie_BasePolicyLetsTheQueryOutAndReadsTheInterruptReply()
        => WithPluginAsync("Valkyrie", async () =>
        {
            var info = Vk99();
            var plugin = new ValkyriePlugin();
            var stream = new ExchangeStream(Reply(56));
            using var handle = new HidDeviceHandle(info, stream);
            AuthorizeLikeBase(plugin, handle, info);

            Assert.True(handle.IsOperationAllowed(ActiveOperation.BatteryRead));
            Assert.True(handle.IsOperationAllowed(ActiveOperation.DiscoveryProbe));
            Assert.False(handle.IsOperationAllowed(ActiveOperation.DpiRead));

            var probe = await plugin.ProbeForTestAsync(handle);
            Assert.Equal("vk99-query", probe?.Protocol);
            Assert.Equal(56, probe?.Percent);
            Assert.Equal(ChargingState.Unknown, probe?.Charging);
            // 发出去的就是 GANSS 同族查询帧（官方驱动抓包同款），一个字节不多不少
            Assert.Equal(GanssCodec.CreateQuery(), stream.Written.ToArray());
            Assert.False(handle.IsQuarantined);
        });

    [Fact]
    public Task Valkyrie_SilentKeyboard_ReturnsNullWithoutTrippingTheSession()
        => WithPluginAsync("Valkyrie", async () =>
        {
            var info = Vk99();
            var stream = new SilentStream();
            using var handle = new HidDeviceHandle(info, stream);
            AuthorizeLikeBase(new ValkyriePlugin(), handle, info);

            Assert.Null(await new ValkyriePlugin().ProbeForTestAsync(handle));
            Assert.Equal(GanssCodec.CreateQuery(), stream.Written.ToArray());
            // 没应答只是键盘在睡：句柄必须完好，下一拍才能再问
            Assert.False(handle.IsQuarantined);
            Assert.True(handle.IsOperationAllowed(ActiveOperation.BatteryRead));
        });

    [Fact]
    public Task Valkyrie_PluginSwitchOff_BlocksEveryActiveOperation()
        => WithPluginAsync("Valkyrie", async () =>
        {
            var info = Vk99();
            var stream = new SilentStream();
            using var handle = new HidDeviceHandle(info, stream);
            var plugin = new ValkyriePlugin();
            AuthorizeLikeBase(plugin, handle, info);
            AppSettings.Load().PluginEnabled["Valkyrie"] = false;

            Assert.False(handle.IsOperationAllowed(ActiveOperation.BatteryRead));
            Assert.False(handle.WriteOutput(GanssCodec.CreateQuery(), TimeSpan.FromMilliseconds(100), ActiveOperation.BatteryRead));
            Assert.Null(await plugin.ProbeForTestAsync(handle));
            Assert.Empty(stream.Written);   // 关开关 = 一个字节都不发
        });

    [Fact]
    public void Valkyrie_OnlyTheExactQueryFrameMayLeaveTheHandle()
    {
        var plugin = new ValkyriePlugin();
        var info = Vk99();
        var query = GanssCodec.CreateQuery();
        bool Allowed(ActiveOperation op, HidRequest r) => plugin.AllowsRequest(info, op, r);

        Assert.True(Allowed(ActiveOperation.BatteryRead, new HidRequest(HidTransfer.Output, 0, 33, query)));
        Assert.True(Allowed(ActiveOperation.DiscoveryProbe, new HidRequest(HidTransfer.Output, 0, 33, query)));

        // 改一个字节就不是电量查询；控制传输 / GET_REPORT / 别的操作一律不放行（应答走中断 IN，无需控制传输）
        var tampered = GanssCodec.CreateQuery();
        tampered[2] = 0x02;
        Assert.False(Allowed(ActiveOperation.BatteryRead, new HidRequest(HidTransfer.Output, 0, 33, tampered)));
        Assert.False(Allowed(ActiveOperation.BatteryRead, new HidRequest(HidTransfer.ControlOutput, 0, 33, query)));
        Assert.False(Allowed(ActiveOperation.BatteryRead, new HidRequest(HidTransfer.GetInput, 0, 33, default)));
        Assert.False(Allowed(ActiveOperation.DpiRead, new HidRequest(HidTransfer.Output, 0, 33, query)));
        // 同 VID/PID 的别家品牌（GANSS 自家键盘）不属于本插件
        Assert.False(plugin.AllowsRequest(Vk99("GANSS GS3104T-Pro"), ActiveOperation.BatteryRead,
            new HidRequest(HidTransfer.Output, 0, 33, query)));
    }

    [Fact]
    public void Valkyrie_QueriesInTheDiscoveryCadenceWithHalfOpenProbing()
    {
        var plugin = new ValkyriePlugin();
        // 要写帧的插件走 SupportsDiscoveryProbe（不是只给零写入插件的 SupportsFastDiscovery），冷却必须小于 15 秒
        Assert.True(plugin.SupportsDiscoveryProbe);
        Assert.False(plugin.SupportsFastDiscovery);
        Assert.True(Protected<TimeSpan>(plugin, "ProbeCooldown") < TimeSpan.FromSeconds(15));
        Assert.True(plugin.HasHalfOpenProbe);
        Assert.False(Protected<bool>(plugin, "SupportsPassiveListen"));
    }

    [Fact]
    public void TurtleBeach_OnlySgsiOutAndReplyReportInMayPass()
    {
        var plugin = new TurtleBeachPlugin();
        var info = Stealth600();
        bool Allowed(ActiveOperation op, HidRequest r) => plugin.AllowsRequest(info, op, r);

        // 出：任意计数器的 SGSI 查询帧，中断 OUT 与控制传输 SET_REPORT 回退两条路都只认这一帧
        foreach (ushort counter in new ushort[] { 1, 2, 0x1234, ushort.MaxValue })
        {
            var frame = TurtleBeachCodec.BuildSgsi(counter);
            Assert.True(Allowed(ActiveOperation.BatteryRead, new HidRequest(HidTransfer.Output, 6, 62, frame)));
            Assert.True(Allowed(ActiveOperation.DiscoveryProbe, new HidRequest(HidTransfer.ControlOutput, 6, 62, frame)));
        }
        var tampered = TurtleBeachCodec.BuildSgsi(3);
        tampered[4] = 0x5B;   // 不是 0x5A 命令
        Assert.False(Allowed(ActiveOperation.BatteryRead, new HidRequest(HidTransfer.Output, 6, 62, tampered)));
        var gss = TurtleBeachCodec.BuildSgsi(3);
        gss[26] = (byte)'G';  // 载荷不是 "SGSI"
        Assert.False(Allowed(ActiveOperation.BatteryRead, new HidRequest(HidTransfer.Output, 6, 62, gss)));

        // 入：应答只走 GET_REPORT，仅 7 号输入报告、整报长度（基类默认拒绝 GetInput，这里必须显式放行）
        Assert.True(Allowed(ActiveOperation.BatteryRead, new HidRequest(HidTransfer.GetInput, 7, 62, default)));
        Assert.False(Allowed(ActiveOperation.BatteryRead, new HidRequest(HidTransfer.GetInput, 6, 62, default)));
        Assert.False(Allowed(ActiveOperation.BatteryRead, new HidRequest(HidTransfer.GetInput, 7, 61, default)));

        Assert.False(Allowed(ActiveOperation.DpiRead, new HidRequest(HidTransfer.Output, 6, 62, TurtleBeachCodec.BuildSgsi(1))));
        // 消费者控制集合（0x000C）不是厂商通道
        Assert.False(plugin.AllowsRequest(Stealth600(page: 0x000C), ActiveOperation.BatteryRead,
            new HidRequest(HidTransfer.Output, 6, 62, TurtleBeachCodec.BuildSgsi(1))));
    }

    [Fact]
    public void TurtleBeach_QueriesInTheDiscoveryCadenceWithHalfOpenProbing()
    {
        var plugin = new TurtleBeachPlugin();
        Assert.True(plugin.SupportsDiscoveryProbe);
        Assert.False(plugin.SupportsFastDiscovery);
        Assert.True(Protected<TimeSpan>(plugin, "ProbeCooldown") < TimeSpan.FromSeconds(15));
        Assert.True(plugin.HasHalfOpenProbe);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0x0102)]
    public void TurtleBeach_IsSgsiQueryMatchesAnyCounter(ushort counter)
    {
        Assert.True(TurtleBeachCodec.IsSgsiQuery(TurtleBeachCodec.BuildSgsi(counter)));
        // 逐个固定字节破坏都应被识别为"不是查询帧"
        var frame = TurtleBeachCodec.BuildSgsi(counter);
        foreach (int index in new[] { 0, 1, 3, 4, 5, 7, 8, 9, 10, 11, 21, 22, 23, 26 })
        {
            frame[index] ^= 0xFF;
            Assert.False(TurtleBeachCodec.IsSgsiQuery(frame));
            frame[index] ^= 0xFF;
        }
        Assert.False(TurtleBeachCodec.IsSgsiQuery(frame[..61]));
        Assert.False(TurtleBeachCodec.IsSgsiQuery(GanssCodec.CreateQuery()));
    }
}
