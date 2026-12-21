using System.Collections.Concurrent;

namespace VigilWatt.Core.Plugins.Mchose;

/// <summary>
/// 功 能： 按设备路径保存协议自报身份、已定协议与会话 ACK 型号；路径消失即失效。
/// 2026/12/13 12:00:00 20211
/// 身份未定时不得写 Protocol；见 docs/architecture/mchose-vendor-identity-plan.md §5.5。
/// </summary>
internal sealed class MchoseIdentityCache
{
    private readonly ConcurrentDictionary<string, MchoseReportedIdentity> _reported =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _protocols =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _models =
        new(StringComparer.OrdinalIgnoreCase);

    public bool TryGetReported(string path, out MchoseReportedIdentity identity)
        => _reported.TryGetValue(path, out identity);

    public void SetReported(string path, MchoseReportedIdentity identity)
    {
        if (_reported.TryGetValue(path, out var previous) && previous != identity)
        {
            ForgetProtocol(path);
            ForgetModel(path);
        }
        _reported[path] = identity;
    }

    public bool TryGetProtocol(string path, out string protocol)
        => _protocols.TryGetValue(path, out protocol!);

    public void SetProtocol(string path, string protocol)
        => _protocols[path] = protocol;

    public bool TryGetModel(string path, out string model)
        => _models.TryGetValue(path, out model!);

    public void SetModel(string path, string model)
        => _models[path] = model;

    public void ForgetProtocol(string path) => _protocols.TryRemove(path, out _);
    public void ForgetModel(string path) => _models.TryRemove(path, out _);

    public void Prune(IReadOnlyCollection<string> alive)
    {
        var set = alive as ISet<string> ?? new HashSet<string>(alive, StringComparer.OrdinalIgnoreCase);
        PruneMap(_reported, set);
        PruneMap(_protocols, set);
        PruneMap(_models, set);
    }

    public void Clear()
    {
        _reported.Clear();
        _protocols.Clear();
        _models.Clear();
    }

    private static void PruneMap<T>(ConcurrentDictionary<string, T> map, ISet<string> alive)
    {
        foreach (var key in map.Keys.Where(key => !alive.Contains(key)).ToList())
            map.TryRemove(key, out _);
    }
}
