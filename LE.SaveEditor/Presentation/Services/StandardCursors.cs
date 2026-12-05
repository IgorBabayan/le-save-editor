using Avalonia.Input;

namespace LE.SaveEditor.Presentation.Services;

/// <summary>
/// One shared <see cref="Cursor"/> per <see cref="StandardCursorType"/>. A cursor wraps a platform cursor and is
/// disposable; creating a new one on every drag or every time the mouse reaches a window edge piled up cursors that were
/// never disposed. The shared ones live as long as the app and are only used on the UI thread.
/// </summary>
public static class StandardCursors
{
    private static readonly KeyedInstanceCache<StandardCursorType, Cursor> Cache = new(type => new Cursor(type));

    /// <summary>The shared cursor of <paramref name="type"/>; created on first use.</summary>
    public static Cursor Get(StandardCursorType type) => Cache.Get(type);
}

/// <summary>
/// Creates the value of each key once, on first use, and hands out that same instance afterwards. Not thread-safe:
/// meant for UI-thread objects.
/// </summary>
public sealed class KeyedInstanceCache<TKey, TValue>(Func<TKey, TValue> create) where TKey : notnull
{
    private readonly Dictionary<TKey, TValue> _values = [];

    /// <summary>Number of values created so far.</summary>
    public int Count => _values.Count;

    public TValue Get(TKey key)
    {
        if (!_values.TryGetValue(key, out var value))
            _values[key] = value = create(key);
        return value;
    }
}
