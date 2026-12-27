using VigilWatt.Core.Hid;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Protocol;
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
        DevicePath = $"test-write-{Guid.NewGuid():N}",
        VendorId = 0x1234,
        ProductId = 0x5678,
        InputReportLength = 64,
        OutputReportLength = 64,
        FeatureReportLength = 64,
    };

    [Fact]
    public void ReadOnlyStreamCannotSubmitAndRevocationStillTakesPrecedence()
    {
        using var handle = new HidDeviceHandle(Info(), new MemoryStream(Array.Empty<byte>(), writable: false));
        handle.Authorize(operation => operation == ActiveOperation.BatteryRead);
        Assert.Equal(HidWriteOutcome.FailedBeforeSend, handle.WriteOutputDetailed(
            [1], TimeSpan.FromSeconds(1), ActiveOperation.BatteryRead).Outcome);
        handle.RevokeAuthorization();
        Assert.Equal(HidWriteOutcome.NotAttempted, handle.WriteOutputDetailed(
            [1], TimeSpan.FromSeconds(1), ActiveOperation.BatteryRead).Outcome);
    }

    [Fact]
    public void Timeout_IsInFlightUnknown_ThenQuarantinesWithoutSecondWrite()
    {
        var stream = new HangingStream();
        using var handle = new HidDeviceHandle(Info(), stream);
        handle.Authorize(_ => true);

        var first = handle.WriteOutputDetailed(
            [1], TimeSpan.FromMilliseconds(20), ActiveOperation.BatteryRead, quiet: true);
        var second = handle.WriteOutputDetailed(
            [2], TimeSpan.FromMilliseconds(20), ActiveOperation.BatteryRead, quiet: true);

        Assert.Equal(HidWriteOutcome.InFlightUnknown, first.Outcome);
        Assert.Equal(HidWriteOutcome.Quarantined, second.Outcome);
        Assert.Equal(1, stream.WriteCount);
        stream.Complete();
    }

    [Fact]
    public void FaultedTaskAfterSubmission_IsUnknownAndQuarantined()
    {
        var stream = new FaultedWriteStream();
        using var handle = new HidDeviceHandle(Info(), stream);
        handle.Authorize(_ => true);

        var first = handle.WriteOutputDetailed(
            [1], TimeSpan.FromMilliseconds(50), ActiveOperation.BatteryRead, quiet: true);
        var second = handle.WriteOutputDetailed(
            [2], TimeSpan.FromMilliseconds(50), ActiveOperation.BatteryRead, quiet: true);

        Assert.Equal(HidWriteOutcome.InFlightUnknown, first.Outcome);
        Assert.Equal(HidWriteOutcome.Quarantined, second.Outcome);
        Assert.Equal(1, stream.WriteCount);
    }

    [Fact]
    public void SynchronousSubmitException_IsUnknownAndQuarantined()
    {
        var stream = new ThrowBeforeSubmitStream();
        using var handle = new HidDeviceHandle(Info(), stream);
        handle.Authorize(_ => true);

        var first = handle.WriteOutputDetailed(
            [1], TimeSpan.FromMilliseconds(50), ActiveOperation.BatteryRead, quiet: true);
        var second = handle.WriteOutputDetailed(
            [2], TimeSpan.FromMilliseconds(50), ActiveOperation.BatteryRead, quiet: true);

        Assert.Equal(HidWriteOutcome.InFlightUnknown, first.Outcome);
        Assert.Equal(HidWriteOutcome.Quarantined, second.Outcome);
        Assert.Equal(1, stream.AttemptCount);
    }

    [Fact]
    public void CompletedWrite_CanBeFollowedByAnotherWrite()
    {
        using var stream = new MemoryStream();
        using var handle = new HidDeviceHandle(Info(), stream);
        handle.Authorize(_ => true);

        Assert.Equal(HidWriteOutcome.Completed,
            handle.WriteOutputDetailed(
                [1], TimeSpan.FromSeconds(1), ActiveOperation.BatteryRead).Outcome);
        Assert.Equal(HidWriteOutcome.Completed,
            handle.WriteOutputDetailed(
                [2], TimeSpan.FromSeconds(1), ActiveOperation.BatteryRead).Outcome);
        Assert.Equal(2, stream.Length);
    }

    [Fact]
    public void SessionIdChangesPerHandle_AndDisposeRejectsNewWrites()
    {
        using var firstStream = new MemoryStream();
        using var first = new HidDeviceHandle(Info(), firstStream);
        using var secondStream = new MemoryStream();
        using var second = new HidDeviceHandle(Info(), secondStream);
        first.Authorize(_ => true);
        second.Authorize(_ => true);

        Assert.NotEqual(first.SessionId, second.SessionId);
        first.Dispose();
        Assert.True(first.IsDisposed);
        Assert.Equal(HidWriteOutcome.Quarantined,
            first.WriteOutputDetailed(
                [1], TimeSpan.FromSeconds(1), ActiveOperation.BatteryRead).Outcome);
    }

    [Fact]
    public void RevocationBlocksEveryFollowingSubmit()
    {
        using var stream = new MemoryStream();
        using var handle = new HidDeviceHandle(Info(), stream);
        bool allowed = true;
        handle.Authorize(operation => allowed && operation == ActiveOperation.BatteryRead);

        Assert.Equal(HidWriteOutcome.Completed, handle.WriteOutputDetailed(
            [1], TimeSpan.FromSeconds(1), ActiveOperation.BatteryRead).Outcome);
        allowed = false;
        Assert.Equal(HidWriteOutcome.NotAttempted, handle.WriteOutputDetailed(
            [2], TimeSpan.FromSeconds(1), ActiveOperation.BatteryRead).Outcome);
        Assert.Equal(1, stream.Length);
    }

    [Fact]
    public void UnknownOutputBlocksFeatureAndControlWrites()
    {
        using var stream = new HangingStream();
        using var safe = new Microsoft.Win32.SafeHandles.SafeFileHandle(new IntPtr(1), ownsHandle: false);
        using var handle = new HidDeviceHandle(Info(), stream, safe);
        handle.Authorize(_ => true);

        Assert.Equal(HidWriteOutcome.InFlightUnknown, handle.WriteOutputDetailed(
            [1], TimeSpan.FromMilliseconds(20), ActiveOperation.BatteryRead, quiet: true).Outcome);
        Assert.Equal(HidWriteOutcome.Quarantined,
            handle.SendOutputReportDetailed([2], ActiveOperation.BatteryRead));
        Assert.Equal(HidWriteOutcome.Quarantined,
            handle.SetFeatureDetailed(0, [2], ActiveOperation.BatteryRead));
        Assert.Null(handle.GetFeature(0, ActiveOperation.BatteryRead));
        Assert.Null(handle.GetInputReport(0, ActiveOperation.BatteryRead));
        stream.Complete();
    }

    [Fact]
    public void NewHandleProvidesCleanRecoverySession()
    {
        using var firstStream = new HangingStream();
        using var first = new HidDeviceHandle(Info(), firstStream);
        first.Authorize(_ => true);
        Assert.Equal(HidWriteOutcome.InFlightUnknown, first.WriteOutputDetailed(
            [1], TimeSpan.FromMilliseconds(20), ActiveOperation.BatteryRead, quiet: true).Outcome);
        first.Dispose();

        using var secondStream = new MemoryStream();
        using var second = new HidDeviceHandle(first.Info, secondStream);
        second.Authorize(_ => true);
        Assert.NotEqual(first.SessionId, second.SessionId);
        Assert.False(second.WriteOutput([2], TimeSpan.FromSeconds(1), ActiveOperation.BatteryRead));
        Assert.Equal(0, secondStream.Length);
        firstStream.Complete();
        Assert.True(SpinWait.SpinUntil(() => !first.HasInflightWrite, TimeSpan.FromSeconds(1)));
        Assert.Equal(HidWriteOutcome.Completed, second.WriteOutputDetailed(
            [2], TimeSpan.FromSeconds(1), ActiveOperation.BatteryRead).Outcome);
    }

    [Fact]
    public void DisposeKeepsInflightMarkerUntilOldTaskActuallyCompletes()
    {
        var stream = new HangingStream();
        var handle = new HidDeviceHandle(Info(), stream);
        handle.Authorize(_ => true);

        Assert.Equal(HidWriteOutcome.InFlightUnknown, handle.WriteOutputDetailed(
            [1], TimeSpan.FromMilliseconds(20), ActiveOperation.BatteryRead, quiet: true).Outcome);
        handle.Dispose();
        Assert.True(handle.HasInflightWrite);

        stream.Complete();
        SpinWait.SpinUntil(() => !handle.HasInflightWrite, TimeSpan.FromSeconds(1));
        Assert.False(handle.HasInflightWrite);
    }

    [Fact]
    public void RevocationBetweenRetries_PreventsNextQuerySubmit()
    {
        bool allowed = true;
        var stream = new RevokingStream(() => allowed = false);
        using var handle = new HidDeviceHandle(Info(), stream);
        handle.Authorize(operation => allowed && operation == ActiveOperation.BatteryRead);
        var active = new ActiveSpec
        {
            Query = new QuerySpec { Fixed = [1] },
            WindowMs = 5,
            Attempts = 3,
            Response = new FrameSpec
            {
                ReportId = [1],
                Length = new IntMatch(1, null, null, null, null),
            },
        };

        Assert.Equal(QueryAttempt.NotAttempted,
            QueryRunner.Run(handle, active, ActiveOperation.BatteryRead).Attempt);
        Assert.Equal(1, stream.WriteCount);
    }

    [Fact]
    public void QueryRunnerPreservesBeforeSendNoResponseUnknownAndQuarantined()
    {
        var active = new ActiveSpec
        {
            Query = new QuerySpec { Fixed = [1] },
            WindowMs = 5,
            Attempts = 3,
            Response = new FrameSpec
            {
                ReportId = [1],
                Length = new IntMatch(1, null, null, null, null),
            },
        };

        using var nonWritable = new NonWritableStream();
        using var beforeSend = new HidDeviceHandle(Info(), nonWritable);
        beforeSend.Authorize(_ => true);
        Assert.Equal(QueryAttempt.FailedBeforeSend,
            QueryRunner.Run(beforeSend, active, ActiveOperation.BatteryRead).Attempt);
        Assert.Equal(0, nonWritable.WriteCount);

        using var silent = new SilentReadStream();
        using var noResponse = new HidDeviceHandle(Info(), silent);
        noResponse.Authorize(_ => true);
        Assert.Equal(QueryAttempt.NoResponse,
            QueryRunner.Run(noResponse, active, ActiveOperation.BatteryRead).Attempt);
        Assert.True(silent.Length > 0);

        using var failing = new FailingWriteStream();
        using var unknown = new HidDeviceHandle(Info(), failing);
        unknown.Authorize(_ => true);
        Assert.Equal(QueryAttempt.TransportUnknown,
            QueryRunner.Run(unknown, active, ActiveOperation.BatteryRead).Attempt);
        Assert.Equal(QueryAttempt.Quarantined,
            QueryRunner.Run(unknown, active, ActiveOperation.BatteryRead).Attempt);
        Assert.Equal(1, failing.WriteCount);
    }

    private sealed class NonWritableStream : MemoryStream
    {
        public int WriteCount { get; private set; }
        public override bool CanWrite => false;
        public override Task WriteAsync(
            byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            WriteCount++;
            return base.WriteAsync(buffer, offset, count, cancellationToken);
        }
    }

    private sealed class SilentReadStream : MemoryStream
    {
        private readonly Task<int> _pendingRead = new TaskCompletionSource<int>().Task;

        public override Task<int> ReadAsync(
            byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => _pendingRead;
    }

    private sealed class FailingWriteStream : MemoryStream
    {
        public int WriteCount { get; private set; }
        public override Task WriteAsync(
            byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            WriteCount++;
            return Task.FromException(new IOException("injected write failure"));
        }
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
        public void Complete() => _pending.TrySetResult();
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

    private sealed class RevokingStream(Action afterWrite) : Stream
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
        public override Task WriteAsync(
            byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            WriteCount++;
            afterWrite();
            return Task.CompletedTask;
        }
        public override Task<int> ReadAsync(
            byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => Task.FromResult(0);
    }
}
