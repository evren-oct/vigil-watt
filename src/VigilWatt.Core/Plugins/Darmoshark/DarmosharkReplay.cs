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
        string Mouse, int BondOffset, int PairedOffset, int IdentityOffset, int ReadyOffset, byte Ready, int LevelOffset);

    private static Spec Load()
    {
        using var stream = typeof(DarmosharkReplay).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Darmoshark.darmoshark-catalog.json")!;
        var data = JsonSerializer.Deserialize<Spec>(stream) ?? throw new InvalidDataException();
        int size = Convert.FromHexString(data.Mouse).Length;
        if (size == 0 || data.Bond == data.Battery ||
            new[] { data.Echo, data.PairedOffset, data.ReadyOffset, data.LevelOffset }.Any(i => i <= 0 || i >= data.Feature)
            || new[] { data.BondOffset, data.IdentityOffset }.Any(i => i <= 0 || i + size > data.Feature))
            throw new InvalidDataException("Invalid M3 replay");
        return data;
    }

    private static readonly Spec S = Load();
    private static readonly byte[] Bond = Convert.FromHexString(S.Bond);
    private static readonly byte[] Battery = Convert.FromHexString(S.Battery);

    private static readonly byte[] Mouse = Convert.FromHexString(S.Mouse);
    private static readonly byte[] Disconnected = Convert.FromHexString(S.Disconnected);

    internal static int? Read(Func<byte[], bool> send, Func<byte[]?> receive, Func<byte[]?> input)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        byte[]? Exchange(byte[] command)
        {
            if (timer.ElapsedMilliseconds >= 1000 || !send(command)) return null;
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
        if (bond == null || bond[S.PairedOffset] == 0 || !bond.AsSpan(S.BondOffset).StartsWith(Mouse)) return null;
        var status = Exchange(Battery);
        if (status == null || status[S.ReadyOffset] != S.Ready || !status.AsSpan(S.IdentityOffset).StartsWith(Mouse))
            return null;
        return status[S.LevelOffset] <= 100 ? status[S.LevelOffset] : null;
    }
}
