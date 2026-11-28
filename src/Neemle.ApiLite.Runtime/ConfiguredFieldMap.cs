using System.Collections;

namespace Neemle.ApiLite;

public sealed class ConfiguredFieldMap : IReadOnlyDictionary<string, object?>
{
    private readonly Dictionary<string, object?> _values;
    private readonly Dictionary<string, NumericFieldLexeme>? _numbers;

    internal ConfiguredFieldMap(
        Dictionary<string, object?> values, Dictionary<string, NumericFieldLexeme>? numbers)
    {
        _values = values;
        _numbers = numbers is { Count: > 0 } ? numbers : null;
    }

    // A map a server builds itself (from its own store, to write in a response) carries no number tokens: only a bound
    // argument has a written form to keep. A map that already is a ConfiguredFieldMap is returned as it is.
    public static ConfiguredFieldMap From(IReadOnlyDictionary<string, object?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values is ConfiguredFieldMap map) return map;
        var copy = new Dictionary<string, object?>(values.Count, StringComparer.Ordinal);
        foreach (var pair in values) copy.Add(pair.Key, pair.Value);
        return new ConfiguredFieldMap(copy, null);
    }

    public NumericFieldLexeme? NumberTokenOf(string key) =>
        _numbers is not null && _numbers.TryGetValue(key, out var lexeme) ? lexeme : null;

    public int Count => _values.Count;

    public IEnumerable<string> Keys => _values.Keys;

    public IEnumerable<object?> Values => _values.Values;

    public object? this[string key] => _values[key];

    public bool ContainsKey(string key) => _values.ContainsKey(key);

    public bool TryGetValue(string key, out object? value) => _values.TryGetValue(key, out value);

    public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => _values.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
