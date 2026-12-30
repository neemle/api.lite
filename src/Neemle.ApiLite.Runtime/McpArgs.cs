using System.Globalization;
using System.Text.Json;

namespace Neemle.ApiLite;

public readonly struct StrictNumeric<T> where T : struct
{
    private StrictNumeric(ClearableState state, T? value)
    {
        State = state;
        Value = value;
    }

    public ClearableState State { get; }

    public T? Value { get; }

    public bool IsUnchanged => State == ClearableState.Unchanged;

    public bool IsCleared => State == ClearableState.Cleared;

    public bool IsSet => State == ClearableState.Set;

    public static StrictNumeric<T> Unchanged => default;

    public static StrictNumeric<T> Cleared => new(ClearableState.Cleared, null);

    public static StrictNumeric<T> Of(T value) => new(ClearableState.Set, value);
}

public static class McpArgs
{
    public static string? Str(JsonElement a, string name) =>
        McpScalarReads.Member(a, name, out var v) ? McpScalarReads.Text(v) : null;

    // Any JSON value, read as a JsonLiteValue; absent and JSON null are both null, as every other argument reads them.
    public static Neemle.JsonLite.JsonLiteValue? ValueN(JsonElement a, string name) =>
        McpScalarReads.Member(a, name, out var v) && v.ValueKind != JsonValueKind.Null ? McpScalarReads.Any(v) : null;

    public static string? StrNonBlank(JsonElement a, string name) =>
        Str(a, name) is { } s && !string.IsNullOrWhiteSpace(s) ? s : null;

    public static string Echo(string? value) =>
        value is null ? "(null)" : value.Length <= 80 ? value : value[..80] + "…";

    public static bool OnlyEmpty(JsonElement a, params string[] names)
    {
        var empty = false;
        foreach (var name in names)
        {
            if (!McpScalarReads.Member(a, name, out var value) || value.ValueKind == JsonValueKind.Null) continue;
            if (McpScalarReads.Text(value) is not { } text || !string.IsNullOrWhiteSpace(text)) return false;
            empty = true;
        }

        return empty;
    }

    public static bool TryRefField(JsonElement a, string name, ref Guid? target, out string error)
    {
        if (!TryRefArg(a, name, out var raw, out error)) return false;
        if (raw is null) return true;
        target = raw.Length == 0 ? null : Guid.Parse(raw);
        return true;
    }

    public static bool TryRefArg(JsonElement a, string name, out string? value, out string error)
    {
        value = null;
        error = "";
        if (!McpScalarReads.Member(a, name, out var v) || v.ValueKind == JsonValueKind.Null) return true;
        var s = McpScalarReads.Text(v);
        if (s is not null && (s.Length == 0 || McpScalarReads.TryUuid(s, out _))) { value = s; return true; }
        error = $"{name} must be a GUID or an empty string to clear";
        return false;
    }

    public static string? ClearableRef(Clearable<Guid> value) =>
        value.IsUnchanged ? null : value.IsCleared ? "" : value.Value!.Value.ToString();

    public static Guid Gid(JsonElement a, string name) =>
        McpScalarReads.TryUuid(Str(a, name), out var g) ? g : Guid.Empty;

    public static Guid? GidN(JsonElement a, string name) =>
        McpScalarReads.TryUuid(Str(a, name), out var g) ? g : (Guid?)null;

    public static bool TryGuid(JsonElement a, string name, out Guid? value, out string error)
    {
        value = null;
        error = "";
        if (!McpScalarReads.Member(a, name, out var v) || v.ValueKind == JsonValueKind.Null) return true;
        if (McpScalarReads.Text(v) is not { } s)
        {
            error = GuidRefusal(name, null);
            return false;
        }
        if (s.Length == 0) return true;
        if (McpScalarReads.TryUuid(s, out var parsed))
        {
            value = parsed;
            return true;
        }
        error = GuidRefusal(name, s);
        return false;
    }

    private const string NothingWritten = "The whole call was refused and nothing was written.";

    internal static string RepeatedMember(string at) =>
        $"{at} appears more than once. Which occurrence wins is not defined, so one would hide the other. "
        + NothingWritten;

    private static string GuidRefusal(string name, string? sent) =>
        $"{name} must be a UUID"
        + (sent is null ? "" : $"; got \"{Echo(sent)}\"")
        + ". " + McpEmptyString.OptionalId + McpScalarReads.Dropped;

    public static int Int(JsonElement a, string name) => IntN(a, name) ?? 0;

    public static int? IntN(JsonElement a, string name) =>
        McpScalarReads.Member(a, name, out var v) ? McpScalarReads.Int(v) : null;

    public static bool TryClearableInt(JsonElement a, string name, ref int? target, out string error)
    {
        error = "";
        if (!McpScalarReads.Member(a, name, out var v) || v.ValueKind == JsonValueKind.Null) return true;
        if (McpScalarReads.Text(v) is { Length: 0 }) { target = null; return true; }
        if (McpScalarReads.Int(v) is { } read) { target = read; return true; }
        error = ClearableRefusal(name, "a whole number", McpScalarReads.Sent(v));
        return false;
    }

    public static bool TryClearableGuid(JsonElement a, string name, out Clearable<Guid> value, out string error)
    {
        value = Clearable<Guid>.Unchanged;
        error = "";
        if (!McpScalarReads.Member(a, name, out var v) || v.ValueKind == JsonValueKind.Null) return true;
        if (McpScalarReads.Text(v) is not { } s)
        {
            error = ClearableRefusal(name, "a UUID", null);
            return false;
        }
        if (s.Length == 0)
        {
            value = Clearable<Guid>.Cleared;
            return true;
        }
        if (McpScalarReads.TryUuid(s, out var parsed))
        {
            value = Clearable<Guid>.Of(parsed);
            return true;
        }
        error = ClearableRefusal(name, "a UUID", s);
        return false;
    }

    public static bool TryClearableInteger(JsonElement a, string name, out Clearable<int> value, out string error)
    {
        value = Clearable<int>.Unchanged;
        error = "";
        if (!McpScalarReads.Member(a, name, out var v) || v.ValueKind == JsonValueKind.Null) return true;
        if (McpScalarReads.Text(v) is { Length: 0 })
        {
            value = Clearable<int>.Cleared;
            return true;
        }
        if (McpScalarReads.Int(v) is { } read)
        {
            value = Clearable<int>.Of(read);
            return true;
        }
        error = ClearableRefusal(name, "a whole number", McpScalarReads.Sent(v));
        return false;
    }

    public static bool TryStrictNumericInteger(
        JsonElement a, string name, out StrictNumeric<int> value, out string error)
    {
        value = StrictNumeric<int>.Unchanged;
        error = "";
        if (!McpScalarReads.Member(a, name, out var v) || v.ValueKind == JsonValueKind.Null) return true;
        if (McpScalarReads.Text(v) is { Length: 0 })
        {
            value = StrictNumeric<int>.Cleared;
            return true;
        }
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var number))
        {
            value = StrictNumeric<int>.Of(number);
            return true;
        }
        error = ClearableRefusal(name, "a whole-number JSON value", McpScalarReads.Sent(v));
        return false;
    }

    public static bool TryStrictNumericDouble(
        JsonElement a, string name, out StrictNumeric<double> value, out string error)
    {
        value = StrictNumeric<double>.Unchanged;
        error = "";
        if (!McpScalarReads.Member(a, name, out var v) || v.ValueKind == JsonValueKind.Null) return true;
        if (McpScalarReads.Text(v) is { Length: 0 })
        {
            value = StrictNumeric<double>.Cleared;
            return true;
        }
        if (v.ValueKind == JsonValueKind.Number && McpArgumentValidation.TryRepresentable(v, out var number))
        {
            value = StrictNumeric<double>.Of(number);
            return true;
        }
        error = ClearableRefusal(name, "a finite JSON number", McpScalarReads.Sent(v));
        return false;
    }

    private static string ClearableRefusal(string name, string form, string? sent) =>
        $"{name} must be {form}, or an empty string to CLEAR it"
        + (sent is null ? "" : $"; got \"{Echo(sent)}\"")
        + ". " + McpEmptyString.Clear + " A value that is neither is refused rather than guessed. Nothing was changed.";

    public static bool TryStrSet(JsonElement a, string name, out List<string>? value, out string error) =>
        TryStrSet(a, name, out value, out error, false);

    public static bool TryStrSet(
        JsonElement a, string name, out List<string>? value, out string error, bool emptyTaken) =>
        ReadStrings(a, name, emptyTaken, out value, out error);

    public static bool TryStrList(JsonElement a, string name, out List<string>? value, out string error) =>
        TryStrSet(a, name, out value, out error, true);

    private static bool ReadStrings(
        JsonElement a, string name, bool emptyTaken, out List<string>? value, out string error)
    {
        value = null;
        error = "";
        if (!McpScalarReads.Member(a, name, out var el)) return true;
        switch (el.ValueKind)
        {
            case JsonValueKind.Null:
                return true;
            case JsonValueKind.String:
            {
                var one = McpScalarReads.Text(el);
                if (string.IsNullOrWhiteSpace(one))
                {
                    error = $"{name} must not be blank; " + McpEmptyString.SetBlankTail;
                    return false;
                }
                value = [one];
                return true;
            }
            case JsonValueKind.Array:
            {
                var list = new List<string>();
                foreach (var item in el.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String)
                    {
                        error = $"{name} must be an array of strings (or a single string); got a {WireKind(item.ValueKind)} element.";
                        return false;
                    }
                    var v = McpScalarReads.Text(item);
                    if (string.IsNullOrWhiteSpace(v))
                    {
                        error = $"{name} must not contain blank values.";
                        return false;
                    }
                    list.Add(v);
                }
                if (list.Count == 0 && !emptyTaken)
                {
                    error = EmptySetArgumentMessage(name);
                    return false;
                }
                value = list;
                return true;
            }
            default:
                error = $"{name} must be an array of strings (or a single string); got a {WireKind(el.ValueKind)}.";
                return false;
        }
    }

    public static bool TryScalarMap(
        JsonElement a, string name, out IReadOnlyDictionary<string, object?>? value, out string error) =>
        TryConfiguredMap(a, name, allowsStringArrayValues: false, out value, out error);

    public static bool TryConfiguredMap(
        JsonElement a,
        string name,
        bool allowsStringArrayValues,
        bool allowsObjectValues,
        out IReadOnlyDictionary<string, object?>? value,
        out string error)
    {
        value = null;
        error = "";
        if (!McpScalarReads.Member(a, name, out var el)) return true;
        if (el.ValueKind == JsonValueKind.Object && !JsonText.IsWellFormed(el))
        {
            error = $"{name} holds text that is not valid. " + NothingWritten;
            return false;
        }
        return TryConfiguredMapValue(el, name, allowsStringArrayValues, allowsObjectValues, out value, out error);
    }

    internal static bool TryConfiguredMapValue(
        JsonElement el,
        string name,
        bool allowsStringArrayValues,
        bool allowsObjectValues,
        out IReadOnlyDictionary<string, object?>? value,
        out string error)
    {
        value = null;
        error = "";
        if (el.ValueKind == JsonValueKind.Null) return true;
        if (el.ValueKind != JsonValueKind.Object)
        {
            var got = WireKind(el.ValueKind);
            var admitted = (allowsStringArrayValues, allowsObjectValues) switch
            {
                (false, false) => "an object whose values are scalars",
                (true, false) => "an object whose values are scalars or flat arrays of strings",
                (false, true) => "an object whose values are scalars or objects of scalars",
                (true, true) => "an object whose values are scalars, flat arrays of strings or objects of scalars",
            };
            error = $"{name} must be {admitted}; got "
                  + $"{McpArgumentValidation.Article(got)} {got}. "
                  + NothingWritten;
            return false;
        }

        var map = new Dictionary<string, object?>(StringComparer.Ordinal);
        List<string>? duplicated = null;
        List<string>? offending = null;
        List<string>? badElements = null;
        List<string>? unrepresentable = null;
        List<string>? badObjects = null;
        Dictionary<string, NumericFieldLexeme>? numbers = null;
        foreach (var entry in el.EnumerateObject())
        {
            if (map.ContainsKey(entry.Name))
            {
                (duplicated ??= []).Add($"'{name}.{entry.Name}'");
                continue;
            }

            var admission = McpArgumentValidation.AdmitMapValue(
                name, entry.Name, entry.Value, allowsStringArrayValues, allowsObjectValues, out var bound,
                out var token, out var refused);
            switch (admission)
            {
                case McpArgumentValidation.MapValueAdmission.Admitted:
                    map[entry.Name] = bound;
                    if (token is { } lexeme)
                    {
                        numbers ??= new Dictionary<string, NumericFieldLexeme>(StringComparer.Ordinal);
                        numbers[entry.Name] = lexeme;
                    }
                    break;
                case McpArgumentValidation.MapValueAdmission.NotScalar: (offending ??= []).Add(refused!); break;
                case McpArgumentValidation.MapValueAdmission.ArrayElementNotString:
                    (badElements ??= []).Add(refused!);
                    break;
                case McpArgumentValidation.MapValueAdmission.ObjectMemberNotScalar:
                    (badObjects ??= []).Add(refused!);
                    break;
                default: (unrepresentable ??= []).Add(refused!); break;
            }
        }

        if (McpArgumentValidation.MapRefusal(
                null, duplicated, offending, badElements, unrepresentable, badObjects) is { } refusal)
        {
            error = refusal;
            return false;
        }

        value = new ConfiguredFieldMap(map, numbers);
        return true;
    }

    public static bool TryConfiguredMap(
        JsonElement a,
        string name,
        bool allowsStringArrayValues,
        out IReadOnlyDictionary<string, object?>? value,
        out string error) =>
        TryConfiguredMap(a, name, allowsStringArrayValues, false, out value, out error);

    public static bool TryGuidSetIgnoringUnreadable(
        JsonElement a, string name, out List<Guid>? value, out string error) =>
        McpScalarReads.TryGuidSet(a, name, true, out value, out error);

    public static bool TryGuidSet(JsonElement a, string name, out List<Guid>? value, out string error) =>
        McpScalarReads.TryGuidSet(a, name, false, out value, out error);

    public static string? Unsent(JsonElement a, string name) => McpScalarReads.Unsent(a, name);

    public static string? Omitted(JsonElement a, bool blankOmits, params string[] names) =>
        !names.Any(name => McpScalarReads.Member(a, name, out _)) || (blankOmits && OnlyEmpty(a, names))
            ? string.Join(" or ", names) + " is required"
            : null;

    public static bool TryReadable(JsonElement a, string name, string form, out string error) =>
        McpScalarReads.TryReadable(a, name, form, out error);

    public delegate bool McpShapeReader<T>(JsonElement element, string path, out T? value, out string error);

    public static bool TryShapeSet<T>(
        JsonElement a, string name, McpShapeReader<T> element, out List<T>? value, out string error) =>
        TryShapeSetAt(a, name, name, element, out value, out error);

    public static bool TryShapeSetAt<T>(
        JsonElement a, string name, string path, McpShapeReader<T> element, out List<T>? value, out string error) =>
        ReadShapeSet(a, (name, path, false), element, out value, out error);

    public static bool TryNullableShapeSet<T>(
        JsonElement a, string name, McpShapeReader<T> element, out List<T>? value, out string error) =>
        ReadShapeSet(a, (name, name, true), element, out value, out error);

    public static bool TryNullableShapeSetAt<T>(
        JsonElement a, string path, McpShapeReader<T> element, out List<T>? value, out string error) =>
        ReadShapeSet(a, (NameOf(path), path, true), element, out value, out error);

    private static string NameOf(string path) =>
        path.LastIndexOf('.') + 1 is var at && at < path.Length && path.IndexOfAny(['[', ']'], at) < 0
            ? path[at..]
            : throw new ArgumentException("the path must end in the name of the list member", nameof(path));

    private static bool ReadShapeSet<T>(
        JsonElement a, (string Name, string Path, bool Nulls) site, McpShapeReader<T> element, out List<T>? value,
        out string error)
    {
        (value, error) = (null, "");
        if (!McpScalarReads.Member(a, site.Name, out var el) || el.ValueKind == JsonValueKind.Null) return true;
        if (el.ValueKind != JsonValueKind.Array)
        {
            error = NotAnArray(site.Path, el.ValueKind);
            return false;
        }
        var list = new List<T>();
        var index = 0;
        foreach (var item in el.EnumerateArray())
        {
            var at = $"{site.Path}[{index}]";
            if (site.Nulls && item.ValueKind == JsonValueKind.Null) list.Add(default!);
            else if (Unbindable(item, at, site.Path) is { } refused)
            {
                error = refused;
                return false;
            }
            else if (!element(item, at, out var bound, out error)) return false;
            else list.Add(bound!);
            index++;
        }
        value = list;
        return true;
    }

    private static string? Unbindable(JsonElement item, string at, string path)
    {
        if (item.ValueKind != JsonValueKind.Object) return NotAnObject(at, path, item.ValueKind);
        return McpArgumentValidation.Repeated(ArgumentNames(item)).FirstOrDefault() is { } twice
            ? RepeatedMember($"{at}.{Echo(twice)}")
            : null;
    }

    private static string NotAnArray(string path, JsonValueKind kind) =>
        NoArray(path, kind, "objects", "LIST of records");

    // The refusal of a value that is no array, for a list of records and for a set.
    internal static string NoArray(string name, JsonValueKind kind, string elements, string collection) =>
        $"{name} must be an array of {elements}; got a {WireKind(kind)}. "
        + $"A single value is not accepted in its place: the argument names a {collection}, and a bare "
        + "value would have to be guessed into one. Nothing was written.";

    private static string NotAnObject(string at, string path, JsonValueKind kind) =>
        $"{at} is a {WireKind(kind)}, and every element of {path} must be an object. "
        + "The whole call was refused and nothing was written: an element this server cannot read is "
        + "rejected rather than skipped, because a skipped element is indistinguishable from one that "
        + "was never sent, and the caller would be told a list was imported that is shorter than the "
        + "one they gave.";

    public static bool TryDeclaredMembers(JsonElement element, string path, string[] declared, out string error)
    {
        var unknown = ArgumentNames(element).Where(name => !declared.Contains(name)).Select(Echo);
        error = McpArgumentValidation.Undeclared("member", "of " + path, declared, unknown) ?? "";
        return error.Length == 0;
    }

    public static string ShapeMemberUnreadable(string path, string member, string expected) =>
        $"{path} has no readable '{member}': it must be present and {expected}. "
        + "The whole call was refused and nothing was written — a member the element's own shape declares as "
        + "required is refused rather than defaulted, because a value this server invented is indistinguishable "
        + "from one the caller sent.";

    public static string EmptySetArgumentMessage(string name) =>
        $"{name} must not be an empty array — supply at least one value, or omit the argument entirely.";

    public static bool TryDate(JsonElement a, string name, out DateTime? value, out string error)
    {
        value = null;
        error = "";
        if (!McpScalarReads.Member(a, name, out var v) || v.ValueKind == JsonValueKind.Null) return true;
        if (McpScalarReads.Text(v) is not { } s)
        {
            error = $"{name} must be a date string like 2026-08-01 (omit it to leave the date unset)";
            return false;
        }
        if (s.Length == 0) return true;
        if (!ApiParamChecks.IsPadded(s)
            && ApiParamChecks.StatesDate(s)
            && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
        {
            value = parsed;
            return true;
        }
        error = $"{name} is not a date: \"{Echo(s)}\". Use yyyy-MM-dd (e.g. 2026-08-01), or omit it to leave the date unset. "
              + "It was NOT ignored — nothing was created.";
        return false;
    }

    public static double? DblN(JsonElement a, string name) =>
        McpScalarReads.Member(a, name, out var v) ? McpScalarReads.Double(v) : null;

    public static bool? BoolN(JsonElement a, string name)
    {
        if (!McpScalarReads.Member(a, name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
    }

    public static IEnumerable<string> ArgumentNames(JsonElement a)
    {
        if (a.ValueKind != JsonValueKind.Object) yield break;
        foreach (var prop in a.EnumerateObject()) yield return McpScalarReads.Name(prop);
    }

    public static IEnumerable<KeyValuePair<string, string>> ArgumentKinds(JsonElement a)
    {
        if (a.ValueKind != JsonValueKind.Object) yield break;
        foreach (var prop in a.EnumerateObject())
            yield return new KeyValuePair<string, string>(McpScalarReads.Name(prop), WireKind(prop.Value.ValueKind));
    }

    public static string WireKind(JsonValueKind kind) => kind switch
    {
        JsonValueKind.String => McpArgumentValidation.KindString,
        JsonValueKind.Number => McpArgumentValidation.KindNumber,
        JsonValueKind.True or JsonValueKind.False => McpArgumentValidation.KindBoolean,
        JsonValueKind.Object => McpArgumentValidation.KindObject,
        JsonValueKind.Array => McpArgumentValidation.KindArray,
        _ => McpArgumentValidation.KindNull,
    };
}
