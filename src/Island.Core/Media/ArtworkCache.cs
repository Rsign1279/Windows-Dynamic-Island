namespace Island.Core.Media;

/// <summary>Least-recently-used artwork by content hash, bounded by count and by bytes. Thread-safe.</summary>
public sealed class ArtworkCache(int maxItems = 24, long maxBytes = 16 * 1024 * 1024)
{
    private readonly Lock _lock = new();
    private readonly LinkedList<Artwork> _order = new(); // most recent first
    private readonly Dictionary<string, LinkedListNode<Artwork>> _byHash = [];
    private long _bytes;

    public int Count { get { lock (_lock) return _byHash.Count; } }

    public Artwork? Get(string hash)
    {
        lock (_lock)
        {
            if (!_byHash.TryGetValue(hash, out var node)) return null;
            _order.Remove(node);
            _order.AddFirst(node);
            return node.Value;
        }
    }

    public void Add(Artwork artwork)
    {
        if (artwork.Bytes.LongLength > maxBytes) return;
        lock (_lock)
        {
            if (_byHash.ContainsKey(artwork.Hash)) return;
            _byHash[artwork.Hash] = _order.AddFirst(artwork);
            _bytes += artwork.Bytes.LongLength;
            while (_byHash.Count > maxItems || _bytes > maxBytes)
            {
                var oldest = _order.Last!.Value;
                _order.RemoveLast();
                _byHash.Remove(oldest.Hash);
                _bytes -= oldest.Bytes.LongLength;
            }
        }
    }
}
