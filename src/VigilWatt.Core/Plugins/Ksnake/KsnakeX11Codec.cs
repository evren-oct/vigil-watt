using System.Text.Json;
using System.Text.Json.Serialization;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Mchose;
using VigilWatt.Core.Plugins.Protocol;

namespace VigilWatt.Core.Plugins.Ksnake;

/// <summary>
/// 功 能：复用 Gmouse 的查询与字段定义，单独校验蝰蛇 X11 的接口和响应头。
/// 2026/12/26 15:00:00 Codex，依据 CCUTlsj 的 PR #108。
/// </summary>
internal static class KsnakeX11Codec
{
    private sealed record Route(string Id, string Collection, string Product, string Protocol,
        string Model, string Reply, string Evidence);
    private static readonly Route Data = Load();
    private static readonly byte[] Header = Convert.FromHexString(Data.Reply);
    internal static ActiveSpec Spec => MchoseSpecs.Get(Data.Protocol).Active!;
    internal static string Model => Data.Model;
    internal static string Protocol => Data.Protocol;

    private static Route Load()
    {
        using var stream = typeof(KsnakeX11Codec).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Ksnake.ksnake-catalog.json") ?? throw new InvalidDataException("Missing Ksnake route");
        var route = JsonSerializer.Deserialize<Route>(stream, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        }) ?? throw new InvalidDataException("Empty Ksnake route");
        if (route.Protocol != "gmouse" || string.IsNullOrWhiteSpace(route.Evidence) ||
            string.IsNullOrWhiteSpace(route.Product) || string.IsNullOrWhiteSpace(route.Collection) ||
            Convert.FromHexString(route.Reply).Length != 8)
            throw new InvalidDataException("Invalid Ksnake route");
        return route;
    }

    internal static bool Matches(HidDeviceInfo info)
    {
        if ($"{info.VendorId:X4}:{info.ProductId:X4}" != Data.Id ||
            info.UsagePage != MchoseGmouseCodec.UsagePage || info.Usage != MchoseGmouseCodec.Usage ||
            info.InputReportLength != MchoseGmouseCodec.FrameLength ||
            info.OutputReportLength != MchoseGmouseCodec.FrameLength || info.OutputReportId != 0 ||
            !info.Product.Trim().Equals(Data.Product, StringComparison.OrdinalIgnoreCase))
            return false;
        return info.DevicePath.StartsWith(
            $@"\\?\hid#{info.VidPid}&{Data.Collection}#", StringComparison.OrdinalIgnoreCase);
    }

    internal static (int Percent, ChargingState Charging)? Decode(byte[] input)
    {
        if (input.Length != MchoseGmouseCodec.FrameLength && input.Length != MchoseGmouseCodec.FrameLength - 1)
            return null;
        int offset = input[0] == 0 ? 1 : 0;
        if (!input.AsSpan(offset).StartsWith(Header) ||
            FrameReader.Read(Spec.Response, input) is not { Percent: { } percent } reading) return null;
        return (percent, reading.Charging);
    }
}
