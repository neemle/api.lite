using System.Collections;

namespace Neemle.Api.Lite;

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
