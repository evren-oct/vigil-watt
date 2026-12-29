using System.Text.Json;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.GWolves;

/// <summary>
/// 功 能： GWolves 离线协议回放，不注册 HID 插件。
/// 2026/12/28 08:50:00 Codex
/// </summary>
internal static class GWolvesReplay
{
    private sealed record Route(string Protocol, string Command, int Wait, string Format);
    private sealed record Layout(string[] Headers, string Mask, int Level, int Charge);
    private sealed record CompxSpec(ushort Receiver, ushort Page, ushort Usage, byte Command, int Level, int Charge);
    private sealed record Catalog(int Vendor, int Page, int Usage, int Length, byte Report,
        Dictionary<string, string[]> Devices, Dictionary<string, Route> Routes,
        Dictionary<string, Layout> Formats, byte Charging, byte Discharging, CompxSpec Compx);
    private sealed record Device(string Model, Route Route, Layout Layout, byte[] Payload, byte[][] Headers, byte[] Mask);

    private static Catalog Load()
    {
        using var file = typeof(GWolvesReplay).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.GWolves.gwolves-catalog.json")!;
        var data = JsonSerializer.Deserialize<Catalog>(file) ?? throw new InvalidDataException();
        if (data.Compx.Level is <= 1 or >= Protocol.Vendor17Frame.Length - 1 ||
            data.Compx.Charge is <= 1 or >= Protocol.Vendor17Frame.Length - 1 ||
            data.Compx.Level == data.Compx.Charge || data.Charging == data.Discharging ||
            data.Devices.ContainsKey(data.Compx.Receiver.ToString("X4")))
            throw new InvalidDataException("Invalid G-Wolves receiver layout");
        return data;
    }

    private static readonly Catalog S = Load();
    private static readonly Dictionary<ushort, Device> Devices = S.Devices.ToDictionary(
        item => Convert.ToUInt16(item.Key, 16), item =>
        {
            var route = S.Routes[item.Value[1]];
            var layout = S.Formats[route.Format];
            if (layout.Headers.Length == 0 || layout.Headers.Any(h => h.Length != layout.Mask.Length)
                || layout.Mask.Length > (S.Length - 1) * 2 || layout.Level <= 0 || layout.Level >= S.Length
                || layout.Charge <= 0 || layout.Charge >= S.Length)
                throw new InvalidDataException("Invalid G-Wolves layout");
            var payload = new byte[S.Length - 1];
            Convert.FromHexString(route.Command).CopyTo(payload, 0);
            return new Device(item.Value[0], route, layout, payload,
                layout.Headers.Select(h => Convert.FromHexString(h)).ToArray(), Convert.FromHexString(layout.Mask));
        });

    // 共享 8K 接收器的录制帧只能说明当前读数，不能据此给本体命名。
    internal static int? ParseReceiver(ushort vid, ushort pid, ushort page, ushort usage, ReadOnlySpan<byte> frame)
    {
        var c = S.Compx;
        if (vid != S.Vendor || pid != c.Receiver || page != c.Page || usage != c.Usage ||
            frame.Length != Protocol.Vendor17Frame.Length || frame[0] != Protocol.Vendor17Frame.DefaultReportId ||
            frame[1] != c.Command || frame[^1] != Protocol.Vendor17Frame.Checksum(frame) ||
            frame[c.Level] is 0 or > 100 || (frame[c.Charge] != S.Charging && frame[c.Charge] != S.Discharging)) return null;
        return frame[c.Level];
    }

    // 录制工具必须明确提供 USB 来源，不接受共享或目录外身份。
    internal static byte[]? MatchRecording(bool usb, ushort vid, ushort pid, ushort page, ushort usage,
        int featureLength, byte report)
        => usb && vid == S.Vendor && page == S.Page && usage == S.Usage && featureLength == S.Length &&
           report == S.Report && Devices.ContainsKey(pid) ? Request(pid) : null;

    internal static byte[] Request(ushort pid) => [S.Report, .. Devices[pid].Payload];

    internal static (int? Percent, ChargingState Charging)? Parse(ushort pid, byte[] frame)
    {
        if (!Devices.TryGetValue(pid, out var device) || frame.Length != S.Length || frame[0] != S.Report) return null;
        bool matches = device.Headers.Any(header =>
        {
            for (int i = 0; i < header.Length; i++)
                if ((frame[i + 1] & device.Mask[i]) != header[i]) return false;
            return true;
        });
        if (!matches) return null;
        byte level = frame[device.Layout.Level], charge = frame[device.Layout.Charge];
        if (level is < 1 or > 100 || (charge != S.Charging && charge != S.Discharging)) return null;
        return (level, ChargingStateMap.FromChargingFlag(charge == S.Charging, level));
    }
}
