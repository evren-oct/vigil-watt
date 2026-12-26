using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;

namespace VigilWatt.Core.Plugins.HyperX;

/// <summary>
/// 功 能： 校验同一会话中已配对的 Haste 当前配置录制。
/// 2026/12/27 03:00:00 Codex
/// </summary>
internal static class HasteTableRecording
{
    private static readonly JsonElement Layout = LoadLayout();

    private static JsonElement LoadLayout()
    {
        using var stream = typeof(HasteTableRecording).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.HyperX.hyperx-catalog.json")!;
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.GetProperty("liveTableRecording").Clone();
    }

    private static int Number(string key) => Layout.GetProperty(key).GetInt32();

    internal static (int Dpi, int Level, int Count, int RateHz)? Decode(
        ReadOnlySpan<byte> request, ReadOnlySpan<byte> reply)
    {
        int size = Number("size");
        if (request.Length != size || reply.Length != size) return null;
        var live = Convert.FromHexString(Layout.GetProperty("requestPrefix").GetString()!);
        var header = Convert.FromHexString(Layout.GetProperty("replyPrefix").GetString()!);
        if (!request.StartsWith(live) || request[live.Length..].IndexOfAnyExcept((byte)0) >= 0
            || !reply.StartsWith(header)) return null;

        uint mask = reply[Number("maskOffset")];
        int selected = reply[Number("activeOffset")];
        int slots = Number("slots");
        if (selected >= slots || (mask >> slots) != 0 || (mask & (1u << selected)) == 0) return null;
        if (!Layout.GetProperty("rates").TryGetProperty(
            reply[Number("rateOffset")].ToString(System.Globalization.CultureInfo.InvariantCulture),
            out var rate)) return null;

        int offset = Number("firstCode") + selected * Number("stride");
        int dpi = (BinaryPrimitives.ReadUInt16LittleEndian(reply[offset..]) + 1) * Number("step");
        if (dpi > Number("maxDpi")) return null;
        int level = 1 + BitOperations.PopCount(mask & ((1u << selected) - 1));
        return (dpi, level, BitOperations.PopCount(mask), rate.GetInt32());
    }
}
