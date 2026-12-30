using Island.Core.Launcher;

namespace Island.Core.Tests.Launcher;

public class BoundedCacheTests
{
    [Fact]
    public void Evicts_the_least_recently_used()
    {
        var created = new List<int>();
        var cache = new BoundedCache<int, string>(2);
        string Get(int k) => cache.GetOrAdd(k, x => { created.Add(x); return "v" + x; });
        Get(1); Get(2); Get(1); Get(3);
        Assert.Equal("v1", Get(1));
        Assert.Equal([1, 2, 3], created);
        Get(2);
        Assert.Equal([1, 2, 3, 2], created);
        cache.Remove(2);
        Get(2);
        Assert.Equal(5, created.Count);
    }
}
