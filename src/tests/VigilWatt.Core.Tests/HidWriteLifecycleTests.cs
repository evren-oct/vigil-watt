using VigilWatt.Core.Hid;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： HID 写终态——超时/迟到失败隔离，禁止二次写；提交前失败才可重试。
/// 2026/12/21 21:35:00 20211
/// 对应 docs/architecture/active-query-safety.md §7 与 S3 验收。
/// </summary>
public sealed class HidWriteLifecycleTests
{
    private static HidDeviceInfo Info() => new()
    {
        DevicePath = "test-write-lifecycle",
        VendorId = 0x1234,
        ProductId = 0x5678,
        InputReportLength = 64,
        OutputReportLength = 64,
    };

    [Fact]
    public void Timeout_IsInFlightUnknown_ThenQuarantinesWithoutSecondWrite()
    {
        var stream = new HangingStream();
        using var handle = new HidDeviceHandle(Info(), stream);

        var first = handle.WriteOutputDetailed([1], TimeSpan.FromMilliseconds(20), quiet: true);
        var second = handle.WriteOutputDetailed([2], TimeSpan.FromMilliseconds(20), quiet: true);

        Assert.Equal(HidWriteOutcome.InFlightUnknown, first.Outcome);
        Assert.Equal(HidWriteOutcome.Quarantined, second.Outcome);
        Assert.Equal(1, stream.WriteCount);
    }

    [Fact]
    public void FaultedTaskAfterSubmission_IsUnknownAndQuarantined()
    {
        var stream = new FaultedWriteStream();
        using var handle = new HidDeviceHandle(Info(), stream);

        var first = handle.WriteOutputDetailed([1], TimeSpan.FromMilliseconds(50), quiet: true);
        var second = handle.WriteOutputDetailed([2], TimeSpan.FromMilliseconds(50), quiet: true);

        Assert.Equal(HidWriteOutcome.InFlightUnknown, first.Outcome);
        Assert.Equal(HidWriteOutcome.Quarantined, second.Outcome);
        Assert.Equal(1, stream.WriteCount);
    }

    [Fact]
    public void SynchronousFailureBeforeSubmit_AllowsLaterAttempt()
    {
        var stream = new ThrowBeforeSubmitStream();
        using var handle = new HidDeviceHandle(Info(), stream);

        var first = handle.WriteOutputDetailed([1], TimeSpan.FromMilliseconds(50), quiet: true);
        var second = handle.WriteOutputDetailed([2], TimeSpan.FromMilliseconds(50), quiet: true);

        Assert.Equal(HidWriteOutcome.FailedBeforeSend, first.Outcome);
        Assert.Equal(HidWriteOutcome.FailedBeforeSend, second.Outcome);
        Assert.Equal(2, stream.AttemptCount);
    }

    [Fact]
    public void CompletedWrite_CanBeFollowedByAnotherWrite()
    {
        using var stream = new MemoryStream();
        using var handle = new HidDeviceHandle(Info(), stream);

        Assert.Equal(HidWriteOutcome.Completed,
            handle.WriteOutputDetailed([1], TimeSpan.FromSeconds(1)).Outcome);
        Assert.Equal(HidWriteOutcome.Completed,
            handle.WriteOutputDetailed([2], TimeSpan.FromSeconds(1)).Outcome);
        Assert.Equal(2, stream.Length);
    }

    [Fact]
    public void SessionIdChangesPerHandle_AndDisposeRejectsNewWrites()
    {
        using var firstStream = new MemoryStream();
        using var first = new HidDeviceHandle(Info(), firstStream);
        using var secondStream = new MemoryStream();
        using var second = new HidDeviceHandle(Info(), secondStream);

        Assert.NotEqual(first.SessionId, second.SessionId);
        first.Dispose();
        Assert.True(first.IsDisposed);
        Assert.Equal(HidWriteOutcome.NotAttempted,
            first.WriteOutputDetailed([1], TimeSpan.FromSeconds(1)).Outcome);
    }

    private sealed class HangingStream : Stream
    {
        private readonly TaskCompletionSource _pending = new();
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
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            WriteCount++;
            return _pending.Task;
        }
    }

    private sealed class FaultedWriteStream : Stream
    {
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
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            WriteCount++;
            return Task.FromException(new IOException("late failure"));
        }
    }

    private sealed class ThrowBeforeSubmitStream : Stream
    {
        public int AttemptCount { get; private set; }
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
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            AttemptCount++;
            throw new IOException("synchronous before submit");
        }
    }
}
