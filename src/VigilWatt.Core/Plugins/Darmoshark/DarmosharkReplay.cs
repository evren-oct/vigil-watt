using System.Text.Json;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Darmoshark;

/// <summary>
/// 功 能： Darmoshark 离线协议回放，不注册 HID 插件。
/// 2026/12/28 08:32:00 Codex
/// </summary>
internal static class DarmosharkReplay
{
    private sealed record Spec(string Protocol, string Model, ushort Vid, ushort Pid, ushort Page,
        ushort Usage, string Collection, string Maker, string Product, int Input, int Output,
        int Feature, byte OutputId, byte Report, string Bond, string Battery, int Echo, string Disconnected,
        Dictionary<string, string> Telink, NordicSpec Nordic, int BondOffset, int PairedOffset, int IdentityOffset, int ReadyOffset, byte Ready, int LevelOffset);

    private sealed record NordicSpec(ushort Vendor, ushort Page, ushort Usage, byte Report, int Length,
        byte Sum, int Level, string Request, Dictionary<string, Dictionary<string, string>> Receivers);

    private static Spec Load()
    {
        using var stream = typeof(DarmosharkReplay).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Darmoshark.darmoshark-catalog.json")!;
        var data = JsonSerializer.Deserialize<Spec>(stream) ?? throw new InvalidDataException();
        int size = sizeof(ushort) * 2;
        var n = data.Nordic;
        if (!data.Telink.ContainsKey(data.Pid.ToString("X4")) ||
            data.Telink.Values.Any(id => Convert.FromHexString(id).Length != size) ||
            n.Level <= Convert.FromHexString(n.Request).Length || n.Level >= n.Length - 1 ||
            n.Receivers.Values.Any(routes => routes.Count == 0 || routes.Keys.Any(key =>
                Convert.FromHexString(key).Length != size || key == n.Request)))
            throw new InvalidDataException("Invalid Darmoshark routes");
        if (size == 0 || data.Bond == data.Battery ||
            new[] { data.Echo, data.PairedOffset, data.ReadyOffset, data.LevelOffset }.Any(i => i <= 0 || i >= data.Feature)
            || new[] { data.BondOffset, data.IdentityOffset }.Any(i => i <= 0 || i + size > data.Feature))
            throw new InvalidDataException("Invalid Telink replay");
        return data;
    }

    private static readonly Spec S = Load();
    private static readonly byte[] Bond = Convert.FromHexString(S.Bond);
    private static readonly byte[] Battery = Convert.FromHexString(S.Battery);

    // 只处理含报告 ID 的接收器录制帧，有线回复不具备同一尾校验。
    internal static (string Model, int Percent)? ParseNordic(ushort vid, ushort pid, ushort page,
        ushort usage, ReadOnlySpan<byte> frame)
    {
        var n = S.Nordic;
        if (vid != n.Vendor || page != n.Page || usage != n.Usage ||
            frame.Length != n.Length || frame[0] != n.Report ||
            !n.Receivers.TryGetValue(pid.ToString("X4"), out var routes) ||
            !routes.TryGetValue(Convert.ToHexString(frame.Slice(1, sizeof(ushort) * 2)), out var model) ||
            frame[n.Level] > 100) return null;
        int sum = 0;
        foreach (byte b in frame[1..]) sum += b;
        return unchecked((byte)sum) == n.Sum ? (model, frame[n.Level]) : null;
    }

    private static readonly byte[] Disconnected = Convert.FromHexString(S.Disconnected);

    internal static int? Read(Func<byte[], bool> send, Func<byte[]?> receive, Func<byte[]?> input)
        => Read(S.Pid, send, receive, input);

    internal static int? Read(ushort receiver, Func<byte[], bool> send, Func<byte[]?> receive, Func<byte[]?> input)
    {
        if (!S.Telink.TryGetValue(receiver.ToString("X4"), out var signature)) return null;
        var mouse = Convert.FromHexString(signature);
        var timer = System.Diagnostics.Stopwatch.StartNew();
        byte[]? Exchange(byte[] command)
        {
            if (timer.ElapsedMilliseconds >= 1000 || !send([.. command])) return null;
            for (int attempt = 0; attempt < 25 && timer.ElapsedMilliseconds < 1000; attempt++)
            {
                if (input().AsSpan().StartsWith(Disconnected) || timer.ElapsedMilliseconds >= 1000) return null;
                var frame = receive();
                if (frame == null || frame.Length != S.Feature || frame[0] != S.Report ||
                    timer.ElapsedMilliseconds >= 1000) return null;
                if (frame[S.Echo] == command[0]) return frame;
            }
            return null;
        }

        // 三种鼠标共用接收器，先用配对信息覆盖上一轮电量缓存。
        var bond = Exchange(Bond);
        if (bond == null || bond[S.PairedOffset] == 0 || !bond.AsSpan(S.BondOffset).StartsWith(mouse)) return null;
        var status = Exchange(Battery);
        if (status == null || status[S.ReadyOffset] != S.Ready || !status.AsSpan(S.IdentityOffset).StartsWith(mouse))
            return null;
        return status[S.LevelOffset] <= 100 ? status[S.LevelOffset] : null;
    }
}
