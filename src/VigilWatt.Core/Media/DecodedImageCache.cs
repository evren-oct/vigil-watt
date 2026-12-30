namespace VigilWatt.Core.Media;

/// <summary>
/// 功 能： 以最近使用顺序限制已解码产品图的强引用数量。
/// 2026/12/30 04:24:40 agent
/// 调用方用同一把锁保护缓存、请求和清理代次，避免旧图片在清理后重新入库。
/// </summary>
public sealed class DecodedImageCache<T> where T : class
{
    private readonly int _limit;
    private readonly LinkedList<(string Key, T Value)> _order = new();
    private readonly Dictionary<string, LinkedListNode<(string Key, T Value)>> _entries =
        new(StringComparer.OrdinalIgnoreCase);

    public DecodedImageCache(int limit)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        _limit = limit;
    }

    public bool TryGetValue(string key, out T value)
    {
        if (!_entries.TryGetValue(key, out var node))
        {
            value = null!;
            return false;
        }
        if (node != _order.First)
        {
            _order.Remove(node);
            _order.AddFirst(node);
        }
        value = node.Value.Value;
        return true;
    }

    public void Store(string key, T value)
    {
        if (_entries.Remove(key, out var prior)) _order.Remove(prior);
        _entries.Add(key, _order.AddFirst((key, value)));
        if (_entries.Count <= _limit) return;
        _entries.Remove(_order.Last!.Value.Key);
        _order.RemoveLast();
    }

    public void Clear()
    {
        _order.Clear();
        _entries.Clear();
    }
}
