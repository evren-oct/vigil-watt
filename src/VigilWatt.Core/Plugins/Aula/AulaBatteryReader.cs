using System.Runtime.CompilerServices;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using Report = VigilWatt.Core.Hid.NativeHid.HIDP_REPORT_TYPE;

namespace VigilWatt.Core.Plugins.Aula;

/// <summary>
/// 功 能：狼蛛单次读数事务，序号随句柄重置。
/// 2026/12/25 08:39:00 Codex
/// </summary>
internal static class AulaBatteryReader
{
    private sealed class Counter
    {
        private int _value;
        public byte Next() => (byte)(((uint)Interlocked.Increment(ref _value) - 1) % byte.MaxValue + 1);
    }

    private static readonly ConditionalWeakTable<HidDeviceHandle, Counter> Sequences = new();

    internal static (int? Percent, ChargingState Charging)? Read(HidDeviceHandle handle, AulaCatalog.Route route)
    {
        if (!ReferenceEquals(AulaCatalog.Match(handle.Info), route)) return null;
        const ActiveOperation operation = ActiveOperation.BatteryRead;
        if (route.Feature)
        {
            if (!handle.HasReport(Report.HidP_Feature, route.Prefix[0], route.Size)) return null;
            byte seq = Sequences.GetOrCreateValue(handle).Next();
            var frame = route.Build(seq);
            if (!handle.SetFeature(frame[0], frame[1..], operation, frame.Length)) return null;
            Thread.Sleep(20);
            var reply = handle.GetFeature(frame[0], operation, frame.Length);
            return reply == null || !handle.IsOperationAllowed(operation) ? null : AulaCatalog.Decode(route, reply, seq);
        }

        if (!route.Passive && (!handle.HasReport(Report.HidP_Output, route.Build()[0], route.Size) ||
            !handle.HasReport(Report.HidP_Input, route.Prefix[0], route.Size))) return null;
        var result = Exchange(route,
            frame => handle.WriteOutput(frame, TimeSpan.FromMilliseconds(500), operation, quiet: true),
            () => handle.ReadInput(TimeSpan.FromMilliseconds(100)));
        return route.Passive || handle.IsOperationAllowed(operation) ? result : null;
    }

    internal static (int? Percent, ChargingState Charging)? Exchange(AulaCatalog.Route route,
        Func<byte[], bool> send, Func<byte[]?> receive)
    {
        if (route.Feature || (!route.Passive && !send(route.Build()))) return null;
        for (int i = 0; i < 6; i++)
        {
            var input = receive();
            if (input == null || AulaCatalog.Decode(route, input) is not { } first) continue;
            if (route.NextHeader == null) return first;
            // F99 MAX 首包已核对固件身份，第二页回显缺失时不得发布首包读数。
            if (!send(route.Build(next: true))) return null;
            var end = Convert.FromHexString(route.NextHeader);
            for (int n = 0; n < 6; n++)
            {
                var next = receive();
                if (next?.Length != route.Size) continue;
                // 再次出现首页意味着事务边界不明，不拼接后续尾页。
                if (next.AsSpan().StartsWith(route.Prefix)) return null;
                if (next.AsSpan().StartsWith(end)) return first;
            }
            return null;
        }
        return null;
    }
}
