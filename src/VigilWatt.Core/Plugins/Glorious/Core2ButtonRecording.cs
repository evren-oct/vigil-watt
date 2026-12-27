using System.Buffers.Binary;
using System.Text.Json;
using VigilWatt.Core.Plugins.Protocol;

namespace VigilWatt.Core.Plugins.Glorious;

/// <summary>
/// 功 能： 离线解析 Model O 2 PRO 的 DPI 按键输入报告。
/// 2026/12/27 04:05:00 Codex
/// </summary>
internal static class Core2ButtonRecording
{
    private static readonly JsonElement Catalog = LoadCatalog();
    private static readonly JsonElement Layout = Catalog.GetProperty("dpiButtonRecording");

    private static JsonElement LoadCatalog()
    {
        using var stream = typeof(Core2ButtonRecording).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Glorious.glorious-catalog.json")!;
        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.Clone();
    }

    private static int Field(string name) => Layout.GetProperty(name).GetInt32();

    internal static (int Stage, int X, int Y)? Decode(
        ushort vid, ushort pid, int interfaceNumber, ReadOnlySpan<byte> report)
    {
        var identity = Layout.GetProperty("identity");
        if (!ProtocolSpecLoader.TryParseHex(identity.GetProperty("vid").GetString(), out var vendor)
            || !ProtocolSpecLoader.TryParseHex(identity.GetProperty("pid").GetString(), out var product)
            || vendor != vid || product != pid || interfaceNumber != Field("interfaceNumber")
            || report.Length != Field("size")) return null;
        if (!report.StartsWith(Convert.FromHexString(Layout.GetProperty("prefix").GetString()!))
            || !report.EndsWith(Convert.FromHexString(Layout.GetProperty("suffix").GetString()!))) return null;

        int stage = report[Field("stageOffset")];
        int x = BinaryPrimitives.ReadUInt16BigEndian(report[Field("xOffset")..]);
        int y = BinaryPrimitives.ReadUInt16BigEndian(report[Field("yOffset")..]);
        if (stage < Field("minStage") || stage > Field("maxStage")
            || x < Field("minDpi") || x > Field("maxDpi")
            || y < Field("minDpi") || y > Field("maxDpi")) return null;
        return (stage, x, y);
    }
}
