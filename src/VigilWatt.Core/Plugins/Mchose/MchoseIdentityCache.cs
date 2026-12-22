using System.Collections.Concurrent;
using VigilWatt.Core.Hid;

namespace VigilWatt.Core.Plugins.Mchose;

/// <summary>
/// 功 能： 按 HID 会话保存协议自报身份、已定协议与会话 ACK 型号；同路径重开不继承。
/// 2026/12/13 12:00:00 20211
/// 身份未定时不得写 Protocol；见 docs/architecture/mchose-vendor-identity-plan.md §5.5。
/// </summary>
internal sealed class MchoseIdentityCache
{
    private readonly ConcurrentDictionary<long, MchoseReportedIdentity> _reported = new();
    private readonly ConcurrentDictionary<long, string> _protocols = new();
    private readonly ConcurrentDictionary<long, string> _models = new();

    public bool TryGetReported(HidDeviceHandle handle, out MchoseReportedIdentity identity)
        => _reported.TryGetValue(handle.SessionId, out identity);

    public void SetReported(HidDeviceHandle handle, MchoseReportedIdentity identity)
    {
        long session = handle.SessionId;
        if (_reported.TryGetValue(session, out var previous) && previous != identity)
        {
            ForgetProtocol(handle);
            ForgetModel(handle);
        }
        _reported[session] = identity;
    }

    public bool TryGetProtocol(HidDeviceHandle handle, out string protocol)
        => _protocols.TryGetValue(handle.SessionId, out protocol!);

    public void SetProtocol(HidDeviceHandle handle, string protocol)
        => _protocols[handle.SessionId] = protocol;

    public bool TryGetModel(HidDeviceHandle handle, out string model)
        => _models.TryGetValue(handle.SessionId, out model!);

    public void SetModel(HidDeviceHandle handle, string model)
        => _models[handle.SessionId] = model;

    public void ForgetProtocol(HidDeviceHandle handle) => _protocols.TryRemove(handle.SessionId, out _);
    public void ForgetModel(HidDeviceHandle handle) => _models.TryRemove(handle.SessionId, out _);

    public void Prune(IReadOnlyCollection<long> aliveSessions)
    {
        var set = aliveSessions as ISet<long> ?? new HashSet<long>(aliveSessions);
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

    private static void PruneMap<T>(ConcurrentDictionary<long, T> map, ISet<long> alive)
    {
        foreach (var key in map.Keys.Where(key => !alive.Contains(key)).ToList())
            map.TryRemove(key, out _);
    }
}
