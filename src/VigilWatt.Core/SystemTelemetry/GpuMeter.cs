using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace VigilWatt.Core.SystemTelemetry;

/// <summary>
/// 功 能： 按显卡和硬件引擎聚合 PDH 进程计数器。
/// 2026/12/26 21:40:00 Codex
/// </summary>
public sealed class GpuMeter : IDisposable
{
    private nint _query, _counter;
    private static readonly Regex Instance = new(
        @"^pid_\d+_luid_(0x[\da-f]+_0x[\da-f]+_phys_\d+)_eng_(\d+)_engtype_",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static Dictionary<string, double> Aggregate(IEnumerable<(string Name, double Value)> values)
    {
        var engines = new Dictionary<(string Card, string Engine), double>();
        foreach (var (name, value) in values)
        {
            if (!double.IsFinite(value) || value < 0) continue;
            var match = Instance.Match(name);
            if (!match.Success) continue;
            var key = (match.Groups[1].Value.ToLowerInvariant(), match.Groups[2].Value);
            engines[key] = engines.GetValueOrDefault(key) + value;
        }
        return engines.GroupBy(e => e.Key.Card).ToDictionary(g => g.Key, g => Math.Min(100, g.Max(e => e.Value)));
    }

    public Dictionary<string, double> Read()
    {
        lock (this)
        {
            try
            {
                if (_query == 0)
                {
                    Check(PdhOpenQueryW(null, 0, out _query));
                    Check(PdhAddEnglishCounterW(_query, @"\GPU Engine(*)\Utilization Percentage", 0, out _counter));
                    Check(PdhCollectQueryData(_query));
                    return new();
                }
                Check(PdhCollectQueryData(_query));
                uint bytes = 0;
                if (PdhGetFormattedCounterArrayW(_counter, 0x8200, ref bytes, out _, 0) != 0x800007D2 ||
                    bytes is 0 or > 16777216) throw new InvalidOperationException();
                var buffer = Marshal.AllocHGlobal((int)bytes);
                try
                {
                    Check(PdhGetFormattedCounterArrayW(_counter, 0x8200, ref bytes, out uint count, buffer));
                    var values = new List<(string, double)>();
                    int stride = Marshal.SizeOf<Item>();
                    if (count > bytes / stride) throw new InvalidOperationException();
                    for (int i = 0; i < count; i++)
                    {
                        var item = Marshal.PtrToStructure<Item>(buffer + i * stride);
                        if (item.Status <= 1 && Marshal.PtrToStringUni(item.Name) is string name)
                            values.Add((name, item.Value));
                    }
                    return Aggregate(values);
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
            catch { Dispose(); return new(); }
        }
    }

    private static void Check(uint code)
    {
        if (code != 0) throw new InvalidOperationException($"PDH {code:X8}");
    }

    public void Dispose()
    {
        lock (this)
        {
            if (_query != 0) PdhCloseQuery(_query);
            _query = _counter = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Item
    {
        public nint Name;
        public uint Status;
        public double Value;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint PdhOpenQueryW(string? source, nuint data, out nint query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint PdhAddEnglishCounterW(nint query, string path, nuint data, out nint counter);
    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(nint query);
    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint size, out uint count, nint data);
    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(nint query);
}
