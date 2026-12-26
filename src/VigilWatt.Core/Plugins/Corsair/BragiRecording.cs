using System.Buffers.Binary;
using System.Text.Json;
using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Corsair;

/// <summary>
/// 功 能： 离线解码同一独占会话中已配对的 Bragi 电量和充电记录。
/// 2026/12/26 23:20:00 Codex
/// </summary>
internal static class BragiRecording
{
    private static readonly JsonElement Format = Load();

    private static JsonElement Load()
    {
        using var stream = typeof(BragiRecording).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Corsair.corsair-catalog.json")!;
        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.GetProperty("recording").Clone();
    }

    private static int? Value(ReadOnlySpan<byte> request, ReadOnlySpan<byte> reply, string key)
    {
        int length = Format.GetProperty("size").GetInt32();
        var expected = Convert.FromHexString(Format.GetProperty(key).GetString()!);
        var prefix = Convert.FromHexString(Format.GetProperty("replyPrefix").GetString()!);
        if (request.Length != length || reply.Length != length || !request.StartsWith(expected)
            || request[expected.Length..].IndexOfAnyExcept((byte)0) >= 0 || !reply.StartsWith(prefix))
            return null;
        uint value = BinaryPrimitives.ReadUInt32LittleEndian(reply[Format.GetProperty("valueOffset").GetInt32()..]);
        return value <= int.MaxValue ? (int)value : null;
    }

    internal static (int Percent, ChargingState Charging)? Decode(
        ReadOnlySpan<byte> levelRequest, ReadOnlySpan<byte> levelReply,
        ReadOnlySpan<byte> stateRequest, ReadOnlySpan<byte> stateReply)
    {
        if (Value(levelRequest, levelReply, "levelRequest") is not int raw
            || Value(stateRequest, stateReply, "stateRequest") is not int code) return null;
        var scale = Format.GetProperty("scale").GetInt32();
        if (raw > 100 * scale) return null;
        var state = Format.GetProperty("states").TryGetProperty(code.ToString(), out var label)
            ? Enum.Parse<ChargingState>(label.GetString()!) : ChargingState.Unknown;
        return ((raw + scale / 2) / scale, state);
    }

    internal static int? RateHz(ReadOnlySpan<byte> request, ReadOnlySpan<byte> reply)
    {
        if (Value(request, reply, "rateRequest") is not int code) return null;
        return Format.GetProperty("rates").TryGetProperty(
            code.ToString(System.Globalization.CultureInfo.InvariantCulture), out var rate)
            ? rate.GetInt32() : null;
    }

    internal static int? StageIndex(ReadOnlySpan<byte> request, ReadOnlySpan<byte> reply)
    {
        var index = Value(request, reply, "stageRequest");
        return index < Format.GetProperty("stageSlots").GetInt32() ? index : null;
    }
}
