using VigilWatt.Core.Hid;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Mchose;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 迈从主动查询白名单——只有能力为 supported 的已解析接口才允许发查询帧。
/// 2026/12/13 12:00:00 20211
/// Pending 只放行身份查询，见 docs/hardware/safety.md §3。
/// </summary>
public sealed class MchoseActiveQueryPolicyTests
{
    [Fact]
    public void VerifiedKeyboardV1_RemainsAllowed()
    {
        Assert.True(MchoseActiveQueryPolicy.Allows(
            Info(0x41E4, 0x2001, 0xFF02, 0x0002, 20, 20, 0, 0x13), "keyboard-v1"));
        Assert.True(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x201B, 0xFF02, 0x0002, 20, 20, 0, 0x13), "keyboard-v1"));
        var shared = Info(0x3554, 0xFA09, 0xFF02, 0x0002, 20, 20, 0, 0x13);
        Assert.False(MchoseActiveQueryPolicy.Allows(shared, "keyboard-v1"));
        Assert.True(MchoseActiveQueryPolicy.AllowsSharedIdentityProbe(
            MchoseIdentityResolver.Default.Resolve(shared)));
    }

    [Fact]
    public void VerifiedCzAndV2_RemainAllowed()
    {
        Assert.True(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x3033, 0xFF31, 0x0074, 65, 65, 0, 0x00), "cz-block"));
        Assert.True(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x100A, 0xFF00, 0x0002, 65, 65, 0, 0x11), "mouse-v2"));
    }

    [Fact]
    public void VerifiedGmouseAndHeadsets_RemainAllowed()
    {
        Assert.True(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x4245, 0xFF01, 0x0010, 65, 65, 0, 0x00), "gmouse"));
        Assert.True(MchoseActiveQueryPolicy.Allows(
            Info(0x291D, 0x385D, 0xFF90, 0x0001, 64, 64, 0, 0x55), "headset-v9"));
        Assert.True(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x6045, 0xFF90, 0x0001, 64, 64, 0, 0x55), "headset-x9"));
    }

    [Fact]
    public void VerifiedK7Ultra_RemainsAllowed()
    {
        Assert.True(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x1001, 0xFF01, 0x0001, 0, 0, 21, 0x11), "mchose-k7-ultra"));
        Assert.True(MchoseActiveQueryPolicy.Allows(
            Info(0x5253, 0x1021, 0xFF0B, 0x00C4, 0, 0, 21, 0x11), "mchose-k7-ultra"));
    }

    [Fact]
    public void SharedDongleAllowsIdentityQueryButNotBatteryQuery()
    {
        var info = Info(0x3837, 0x1018, 0xFF01, 0x0001, 64, 64, 0, 0x4D);
        Assert.False(MchoseActiveQueryPolicy.Allows(info, "mchose-0x4d"));
        Assert.True(MchoseActiveQueryPolicy.AllowsIdentityQuery(info));

        var a7Dongle = Info(0x3837, 0x100B, 0xFF01, 0x0001, 65, 65, 65, 0x13);
        Assert.False(MchoseActiveQueryPolicy.Allows(a7Dongle, "mchose-k7-ultra"));
        Assert.True(MchoseActiveQueryPolicy.AllowsIdentityQuery(a7Dongle));
    }

    [Fact]
    public void VerifiedKeyboardV3_RemainsAllowed()
    {
        Assert.True(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x2029, 0xFF80, 0x0001, 64, 64, 0, 0x4D), "keyboard-v3"));
        Assert.True(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x2025, 0xFF80, 0x0001, 64, 64, 0, 0x4D), "keyboard-v3"));
    }

    [Fact]
    public void UnknownAndCandidateIdentities_AreDenied()
    {
        Assert.False(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x4099, 0xFF00, 0x0002, 64, 64, 0, 0x4D), "mouse-v2"));
        Assert.False(MchoseActiveQueryPolicy.Allows(
            Info(0x5253, 0x1020, 0xFF01, 0x0001, 0, 0, 21, 0x11), "mchose-k7-ultra"));
        Assert.False(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x2023, 0xFF80, 0x0001, 64, 64, 0, 0x4D), "keyboard-v3"));
    }

    [Fact]
    public void UnverifiedRuntimeEntries_AreDenied()
    {
        Assert.False(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x1014, 0xFF01, 0x0001, 64, 64, 0, 0x4D), "mchose-0x4d"));
        Assert.False(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x4028, 0xFF01, 0x0001, 64, 64, 0, 0x4D), "mchose-0x4d"));
        Assert.False(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x100C, 0xFF01, 0x0001, 0, 0, 21, 0x00), "mouse-a5"));
    }

    [Fact]
    public void ProtocolMismatch_IsDenied()
    {
        var cz = Info(0x3837, 0x3033, 0xFF31, 0x0074, 65, 65, 0, 0x00);
        Assert.False(MchoseActiveQueryPolicy.Allows(cz, "mchose-0x4d"));
        Assert.False(MchoseActiveQueryPolicy.Allows(cz, "mouse-v2"));
    }

    [Fact]
    public void DpiAndRate_RequireIndependentOperations()
    {
        var baseline = MchoseIdentityResolver.Default.Resolve(
            Info(0x3837, 0x4026, 0xFF01, 0x0001, 64, 64, 0, 0x4D));
        var dpiOnly = baseline with
        {
            State = MchoseResolutionState.ExactModel,
            Protocol = "mchose-0x4d",
            ActiveOperations = new HashSet<ActiveOperation> { ActiveOperation.DpiRead },
        };

        Assert.True(MchoseActiveQueryPolicy.Allows(dpiOnly, "mchose-0x4d", ActiveOperation.DpiRead));
        Assert.False(MchoseActiveQueryPolicy.Allows(dpiOnly, "mchose-0x4d", ActiveOperation.RateRead));
        Assert.False(MchoseActiveQueryPolicy.Allows(dpiOnly, "mchose-0x4d", ActiveOperation.BatteryRead));
    }

    [Fact]
    public void Verified0x4DBatteryOnly_DoesNotSendPointerQueries()
    {
        var info = Info(0x3837, 0x4026, 0xFF01, 0x0001, 64, 64, 0, 0x4D);
        using var stream = new MemoryStream();
        using var handle = new HidDeviceHandle(info, stream);
        handle.Authorize(_ => true);

        new MchosePlugin().ReadPointerForTest(handle);

        Assert.Equal(0, stream.Length);
    }

    [Fact]
    public void AuthorizedDpiAndRate_UseProductionQueryChain()
    {
        var info = Info(0x3837, 0x4026, 0xFF01, 0x0001, 64, 64, 0, 0x4D);
        var baseline = MchoseIdentityResolver.Default.Resolve(info);
        var authorized = baseline with
        {
            State = MchoseResolutionState.ExactModel,
            Protocol = "mchose-0x4d",
            ActiveOperations = new HashSet<ActiveOperation>
            {
                ActiveOperation.RateRead,
                ActiveOperation.DpiRead,
            },
        };
        using var stream = new ReplyStream(
            Reply(Mchose0x4DCodec.CmdPerformance, 0x00, 0x20, 0x40),
            Reply(Mchose0x4DCodec.CmdDpi,
                DpiPayload(0, Mchose0x4DCodec.DirectionX, 6, 0, 0)));
        using var handle = new HidDeviceHandle(info, stream);
        handle.Authorize(operation =>
            operation is ActiveOperation.RateRead or ActiveOperation.DpiRead);

        new MchosePlugin().ReadPointerForTest(handle, authorized);

        Assert.Equal(2, stream.WriteCount);
    }

    private static byte[] Reply(ushort cmd, params byte[] payload)
    {
        var frame = new byte[Mchose0x4DCodec.FrameLength];
        frame[0] = Mchose0x4DCodec.ReportId;
        frame[1] = Mchose0x4DCodec.Version;
        frame[2] = Mchose0x4DCodec.Flags;
        frame[3] = (byte)payload.Length;
        frame[4] = (byte)(cmd & 0xFF);
        frame[5] = (byte)(cmd >> 8);
        payload.CopyTo(frame, 8);
        return frame;
    }

    private static byte[] DpiPayload(
        byte profile, byte direction, byte sum, byte active, byte hasY)
    {
        var payload = new byte[5 + Mchose0x4DCodec.DpiStageCount * 2];
        payload[0] = profile;
        payload[1] = direction;
        payload[2] = sum;
        payload[3] = active;
        payload[4] = hasY;
        for (int index = 0; index < Mchose0x4DCodec.DpiStageCount; index++)
        {
            int value = 800 * (index + 1);
            payload[5 + index * 2] = (byte)(value & 0xFF);
            payload[6 + index * 2] = (byte)(value >> 8);
        }
        return payload;
    }

    private static HidDeviceInfo Info(
        ushort vid, ushort pid, ushort page, ushort usage,
        ushort input, ushort output, ushort feature, byte reportId, string? product = null)
        => new()
        {
            DevicePath = $"\\\\?\\hid#vid_{vid:x4}&pid_{pid:x4}&mi_00&col05#test-{page:X4}-{usage:X4}",
            VendorId = vid,
            ProductId = pid,
            UsagePage = page,
            Usage = usage,
            InputReportLength = input,
            OutputReportLength = output,
            FeatureReportLength = feature,
            OutputReportId = reportId,
            Product = product ?? "",
        };

    private sealed class ReplyStream(params byte[][] replies) : Stream
    {
        private readonly Queue<byte[]> _replies = new(replies);
        public int WriteCount { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => 0;
        public override long Position { get => 0; set { } }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => 0;
        public override long Seek(long offset, SeekOrigin origin) => 0;
        public override void SetLength(long value) { }
        public override void Write(byte[] buffer, int offset, int count) { }
        public override Task WriteAsync(
            byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            WriteCount++;
            return Task.CompletedTask;
        }
        public override Task<int> ReadAsync(
            byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            if (_replies.Count == 0) return Task.FromResult(0);
            var reply = _replies.Dequeue();
            int length = Math.Min(count, reply.Length);
            Array.Copy(reply, 0, buffer, offset, length);
            return Task.FromResult(length);
        }
    }
}
