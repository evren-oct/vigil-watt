using VigilWatt.Core.Hid;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Pulsar;

/// <summary>
/// 功 能： Pulsar 与 HECATE Wireless 共用的 17 字节查询收发序列。
/// 2026/12/21 21:45:00 20211
/// 只在调用方已有 S3 写终态与操作许可后使用；不包含品牌响应解释。
/// </summary>
internal static class Pulsar17Query
{
    private static readonly TimeSpan ReplyWindow = TimeSpan.FromMilliseconds(1200);

    public static byte[]? Run(
        HidDeviceHandle handle, byte command, string label, ActiveOperation operation)
    {
        Drain(handle);
        var write = handle.WriteOutputDetailed(
            PulsarCodec.BuildFrame(command), TimeSpan.FromMilliseconds(500), operation);
        if (!write.Completed) return null;

        var deadline = DateTime.UtcNow + ReplyWindow;
        while (DateTime.UtcNow < deadline)
        {
            var input = handle.ReadInput(TimeSpan.FromMilliseconds(300));
            if (input == null) continue;
            if (PulsarCodec.TryParse(input, command, out var payload))
                return handle.IsOperationAllowed(operation) ? payload : null;
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"{label} 无关帧: {Log.Hex(input)}");
        }
        return null;
    }

    private static void Drain(HidDeviceHandle handle)
    {
        for (int i = 0; i < 4; i++)
        {
            if (handle.ReadInput(TimeSpan.FromMilliseconds(1)) == null) return;
        }
    }
}
