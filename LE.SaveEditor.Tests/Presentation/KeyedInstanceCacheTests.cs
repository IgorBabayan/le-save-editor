using LE.SaveEditor.Presentation.Services;

namespace LE.SaveEditor.Tests.Presentation;

/// <summary>The cache behind <see cref="StandardCursors"/>: one instance per key, created on first use.</summary>
public class KeyedInstanceCacheTests
{
    [Fact]
    public void Get_SameKey_ReturnsSameInstanceAndCreatesOnce()
    {
        var created = 0;
        var cache = new KeyedInstanceCache<int, object>(_ => { created++; return new object(); });

        var first = cache.Get(1);
        var second = cache.Get(1);

        Assert.Same(first, second);
        Assert.Equal(1, created);
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public void Get_OtherKey_CreatesItsOwnInstance()
    {
        var cache = new KeyedInstanceCache<string, object>(_ => new object());

        Assert.NotSame(cache.Get("a"), cache.Get("b"));
        Assert.Equal(2, cache.Count);
    }

    [Fact]
    public void Get_PassesKeyToFactory()
    {
        var cache = new KeyedInstanceCache<int, string>(key => $"value {key}");

        Assert.Equal("value 7", cache.Get(7));
    }

    [Fact]
    public void NewCache_IsEmpty() => Assert.Equal(0, new KeyedInstanceCache<int, object>(_ => new object()).Count);
}
