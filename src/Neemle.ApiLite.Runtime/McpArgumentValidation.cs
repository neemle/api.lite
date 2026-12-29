using System.Runtime.InteropServices;
using System.Text.Json;

namespace Neemle.ApiLite;

public static class McpArgumentValidation
{
    public static string RefusedBeforeDispatch(string id, string message) =>
        McpWire.ToolError(id, message, McpWire.BuildToolErrorEnvelope(OutcomeErrorKind.Validation, message));

    public static string? Validate(
        string toolName, IReadOnlyCollection<string> declared, IEnumerable<string> supplied) =>
        Undeclared("argument", $"for tool '{toolName}'", declared, supplied);

    internal static string? Undeclared(
        string noun, string at, IReadOnlyCollection<string> declared, IEnumerable<string> supplied)
    {
        List<string>? unknown = null;
        foreach (var name in supplied)
            if (!declared.Contains(name))
                (unknown ??= []).Add(name);

        if (unknown is null) return null;

        var parts = new List<string>(unknown.Count);
        foreach (var u in unknown)
        {
            var suggestion = Suggest(u, declared);
            parts.Add(suggestion is null ? $"'{u}'" : $"'{u}' (did you mean '{suggestion}'?)");
        }

        var declaredList = declared.Count == 0 ? "(none)" : string.Join(", ", Ordered(declared));
        var plural = unknown.Count == 1 ? noun : noun + "s";
        return $"Unknown {plural} {at}: {string.Join(", ", parts)}. "
             + $"Declared {noun}s: {declaredList}. "
             + $"{char.ToUpperInvariant(noun[0])}{noun[1..]}s that are not declared are rejected rather than ignored — "
             + $"an ignored {noun} is indistinguishable from one the server chose not to store.";
    }


    public static string? ValidateNoDuplicates(string toolName, IEnumerable<string> supplied)
    {
        var duplicated = Repeated(supplied).Distinct(StringComparer.Ordinal).ToList();
        if (duplicated.Count == 0) return null;

        return $"Tool '{toolName}': argument(s) {string.Join(", ", duplicated)} appear more than once in this call. "
             + "Which occurrence wins is not defined, and a later null would silently REMOVE what an earlier "
             + "occurrence asked for — so this is refused rather than guessed. A bound parameter cannot see the "
             + "second occurrence at all, which is why the check runs here, before dispatch, and not inside a tool. "
             + "Send each argument once.";
    }


    internal static IEnumerable<string> Repeated(IEnumerable<string> names)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return names.Where(name => !seen.Add(name));
    }


    public readonly record struct McpRequiredArgument(string Name, IReadOnlyList<string>? SatisfiedBy = null);

    public static string? ValidateRequired(
        string toolName,
        IReadOnlyList<McpRequiredArgument> required,
        IEnumerable<KeyValuePair<string, string>> supplied)
    {
        HashSet<string>? sent = null;
        foreach (var (name, kind) in supplied)
        {
            if (kind == KindNull) continue;
            (sent ??= new HashSet<string>(StringComparer.Ordinal)).Add(name);
        }

        List<string>? missing = null;
        foreach (var argument in required)
            if (!Satisfied(argument, sent))
                (missing ??= []).Add(Spell(argument));

        if (missing is null) return null;

        var plural = missing.Count == 1 ? "argument" : "arguments";
        return $"Missing required {plural} for tool '{toolName}': {string.Join(", ", missing)}. "
             + "tools/list publishes these as required, so an absent one is a contract violation the caller was "
             + "told about in advance — the whole call is refused here, before dispatch, and nothing was written. "
             + "An argument sent as JSON null counts as ABSENT rather than as a value, because null is how this "
             + "server is told to leave something unset; there is no way to send a required argument that means "
             + "nothing. This is a verdict on the caller's own input and touches no row, so it never says whether "
             + "the row a masked tool would have read exists.";
    }

    public static string? ValidateRequiredGroup(
        string toolName,
        IReadOnlyList<McpRequiredArgument> groups,
        IEnumerable<KeyValuePair<string, string>> supplied)
    {
        HashSet<string>? sent = null;
        foreach (var (name, kind) in supplied)
        {
            if (kind == KindNull) continue;
            (sent ??= new HashSet<string>(StringComparer.Ordinal)).Add(name);
        }

        List<string>? missing = null;
        foreach (var group in groups)
            if (!Satisfied(group, sent))
                (missing ??= []).Add(Spell(group));

        if (missing is null) return null;

        var plural = missing.Count == 1 ? "argument" : "arguments";
        return $"Missing required {plural} for tool '{toolName}': {string.Join(", ", missing)}. "
             + "Each of those is ONE argument this server reads from more than one spelling, and the call has to "
             + "carry exactly one of them — ANY one satisfies it, and sending none satisfies none. tools/list "
             + "advertises each spelling separately and marks NEITHER required, because an inputSchema's 'required' "
             + "list can name a spelling but cannot say ONE OF: the obligation is a property of the group, so it is "
             + "stated here rather than misstated there. The whole call is refused before dispatch and nothing was "
             + "written. An argument sent as JSON null counts as ABSENT rather than as a value, because null is how "
             + "this server is told to leave something unset. This is a verdict on the caller's own input and "
             + "touches no row, so it never says whether the row a masked tool would have read exists.";
    }

    private static bool Satisfied(McpRequiredArgument argument, HashSet<string>? sent)
    {
        if (sent is null) return false;
        if (sent.Contains(argument.Name)) return true;
        if (argument.SatisfiedBy is not { Count: > 0 } others) return false;
        foreach (var other in others)
            if (sent.Contains(other))
                return true;
        return false;
    }

    internal static string? ValidateSpellings(
        string toolName, IReadOnlyList<McpRequiredArgument> spelled, JsonElement arguments)
    {
        foreach (var argument in spelled)
        {
            if (!TrySent(arguments, argument.Name, out var first)) continue;
            foreach (var other in argument.SatisfiedBy!)
                if (TrySent(arguments, other, out var second) && !JsonElement.DeepEquals(first, second))
                    return McpArgs.RepeatedMember($"Tool '{toolName}': {Spell(argument)}");
        }

        return null;
    }

    private static bool TrySent(JsonElement arguments, string name, out JsonElement value) =>
        McpScalarReads.Member(arguments, name, out value) && value.ValueKind != JsonValueKind.Null;

    private static string Spell(McpRequiredArgument argument)
    {
        if (argument.SatisfiedBy is not { Count: > 0 } others) return $"'{argument.Name}'";
        var spelled = new List<string>(others.Count);
        foreach (var other in others) spelled.Add($"'{other}'");
        var plural = others.Count == 1 ? "alias" : "aliases";
        return $"'{argument.Name}' (or its {plural} {string.Join(" or ", spelled)})";
    }


    public readonly record struct McpArgumentContract(
        string DeclaredType, bool AcceptsBareString = false, bool AllowsStringArrayValues = false,
        bool AllowsObjectValues = false);

    public static IReadOnlyDictionary<string, McpArgumentContract> Contracts(McpToolSpec tool)
    {
        var contracts = new Dictionary<string, McpArgumentContract>(tool.Args.Count, StringComparer.Ordinal);
        foreach (var arg in tool.Args)
            contracts[arg.Name] = new McpArgumentContract(
                arg.Type, arg.AcceptsBareString, arg.AllowsStringArrayValues, arg.AllowsObjectValues);
        return contracts;
    }

    public const string KindString = "string";
    public const string KindNumber = "number";
    public const string KindBoolean = "boolean";
    public const string KindObject = "object";
    public const string KindArray = "array";
    public const string KindNull = "null";

    public const string TypeString = "string";
    public const string TypeInteger = "integer";
    public const string TypeNumber = "number";
    public const string TypeBoolean = "boolean";
    public const string TypeArray = "array";
    public const string TypeObject = "object";

    // An argument that takes any JSON value (a JsonLiteValue): it is published with no type and every kind is accepted.
    // It is not among DeclarableTypes, which are the types that both accept some kind and refuse another.
    public const string TypeAny = "any";

    public static readonly IReadOnlyList<string> DeclarableTypes =
        [TypeString, TypeInteger, TypeNumber, TypeBoolean, TypeArray, TypeObject];

    public static readonly IReadOnlyList<string> WireKinds =
        [KindString, KindNumber, KindBoolean, KindObject, KindArray];

    public static bool IsRecognizedDeclaredType(string declaredType)
    {
        foreach (var kind in WireKinds)
            if (AcceptsKind(declaredType, bareString: false, kind))
                return true;
        return false;
    }

    public static string? ValidateKinds(
        string toolName,
        IReadOnlyDictionary<string, McpArgumentContract> declared,
        IEnumerable<KeyValuePair<string, string>> supplied)
    {
        List<string>? unvalidatable = null;
        List<string>? bad = null;
        foreach (var (name, kind) in supplied)
        {
            if (kind == KindNull) continue;
            if (!declared.TryGetValue(name, out var contract)) continue;
            if (!IsRecognizedDeclaredType(contract.DeclaredType))
            {
                (unvalidatable ??= []).Add($"'{name}' is declared '{contract.DeclaredType}'");
                continue;
            }
            if (Accepts(contract, kind)) continue;
            (bad ??= []).Add($"'{name}' expects {Expected(contract)}, got {Article(kind)} {kind}");
        }

        if (unvalidatable is not null)
        {
            var declaredPlural = unvalidatable.Count == 1 ? "argument" : "arguments";
            return $"Unvalidatable {declaredPlural} for tool '{toolName}': {string.Join("; ", unvalidatable)}. "
                 + "This server checks a declared argument's JSON type against the type this tool declares for "
                 + "it, and it holds no rule for that one, so it cannot tell a value it should accept from a "
                 + "value it should refuse. The call is REFUSED rather than let through: an argument whose type "
                 + "nothing checks accepts every JSON type silently, which reads as a contract and is not one. "
                 + $"The declarable types are: {string.Join(", ", DeclarableTypes)}. Nothing was written. This "
                 + "names a declaration THIS SERVER published rather than the value you sent: every value sent "
                 + "under that name is refused here alike, whatever its JSON type — with ONE exception, JSON "
                 + "null, which is read as ABSENT before any type is looked at and so never reaches this check "
                 + "at all.";
        }

        if (bad is null) return null;

        var plural = bad.Count == 1 ? "argument" : "arguments";
        return $"Wrong type for {plural} of tool '{toolName}': {string.Join("; ", bad)}. "
             + "A declared argument sent with the wrong JSON type is rejected rather than ignored — an "
             + "ignored value is indistinguishable from one that was never sent, and on a filter that "
             + "silently WIDENS the result instead of narrowing it. Omit the argument, or send JSON null, "
             + "to leave it unset.";
    }

    public static string Article(string kind) => kind == KindObject || kind == KindArray ? "an" : "a";

    private static bool Accepts(McpArgumentContract contract, string kind) =>
        AcceptsKind(contract.DeclaredType, contract.AcceptsBareString, kind);

    private static bool AcceptsKind(string declaredType, bool bareString, string kind) => declaredType switch
    {
        TypeString => kind == KindString,
        TypeInteger or TypeNumber => kind is KindNumber or KindString,
        TypeBoolean => kind == KindBoolean,
        TypeArray => kind == KindArray || (bareString && kind == KindString),
        TypeObject => kind == KindObject,
        TypeAny => true,
        _ => false,
    };

    private static string Expected(McpArgumentContract contract) => contract.DeclaredType switch
    {
        TypeString => "a string",
        TypeInteger => "an integer (a JSON number, or a string holding one)",
        TypeNumber => "a number (a JSON number, or a string holding one)",
        TypeBoolean => "a boolean (unquoted true or false)",
        TypeArray => contract.AcceptsBareString ? "an array (or one bare string)" : "an array",
        _ => "an object whose values are scalars (a string, a number, a boolean, or null for unset)"
            + (contract.AllowsStringArrayValues ? ", or flat arrays of strings" : "")
            + (contract.AllowsObjectValues ? ", or objects of scalars" : ""),
    };

    public const int MapRefusalNameCap = 10;

    public static string Capped(IReadOnlyList<string> named)
    {
        if (named.Count <= MapRefusalNameCap) return string.Join("; ", named);
        var shown = new List<string>(MapRefusalNameCap);
        for (var i = 0; i < MapRefusalNameCap; i++) shown.Add(named[i]);
        return string.Join("; ", shown)
            + $"; and {named.Count - MapRefusalNameCap} more not named here — {named.Count} in all. "
            + $"The first {MapRefusalNameCap} are named in the order you sent them, and the rest are "
            + "counted rather than listed: a refusal whose length is chosen by the request is a way to "
            + "make this server write a large string, not a better diagnostic.";
    }

    public static string MapValueRefusal(IReadOnlyList<string> offending)
    {
        var plural = offending.Count == 1 ? "value" : "values";
        return $"Non-scalar map {plural}: {Capped(offending)}. A map argument's values are scalars "
             + $"— {string.Join(", ", ScalarKinds)}, or null for unset — so a nested object or an array is "
             + "refused rather than stored: a value carrying its own structure would put a second schema "
             + "inside an argument whose schema declares none. The whole call was refused and nothing was "
             + "written.";
    }

    public static string MapArrayElementRefusal(IReadOnlyList<string> offending)
    {
        var plural = offending.Count == 1 ? "value" : "values";
        return $"Unusable configured array {plural}: {Capped(offending)}. This argument's values may be a "
             + $"scalar — {string.Join(", ", ScalarKinds)}, or null for unset — or a FLAT array of strings, so "
             + "an array carrying a nested array, an object, a number, a boolean or a null element is refused "
             + "rather than stored: the element type is the whole contract this argument publishes, and "
             + "coercing an element would store a value the caller never sent. An EMPTY array is accepted and "
             + "means an empty set, which is not the same as unset — send JSON null to leave the key unset. "
             + "The whole call was refused and nothing was written.";
    }

    public static string MapObjectMemberRefusal(IReadOnlyList<string> offending)
    {
        var plural = offending.Count == 1 ? "value" : "values";
        return $"Unusable configured object {plural}: {Capped(offending)}. An object value's members are "
             + $"scalars — {string.Join(", ", ScalarKinds)} — so a member that is nested, an array or null "
             + "is refused rather than stored. The whole call was refused and nothing was written.";
    }

    public static string MapDuplicateKeyRefusal(IReadOnlyList<string> duplicated)
    {
        var plural = duplicated.Count == 1 ? "key" : "keys";
        return $"Repeated map {plural}: {Capped(duplicated)}. Which occurrence wins is not defined, and a "
             + "later null would silently REMOVE what an earlier occurrence asked for, because null means "
             + "UNSET here — so this is refused rather than guessed. A bound map cannot see the second "
             + "occurrence at all, which is why the check runs before dispatch. Send each key once. The "
             + "whole call was refused and nothing was written.";
    }

    public static string MapNumberRefusal(IReadOnlyList<string> offending)
    {
        var plural = offending.Count == 1 ? "value" : "values";
        return $"Unusable numeric map {plural}: {Capped(offending)}. A JSON number outside the range this "
             + "server can represent is refused rather than converted: the conversion that would accept it "
             + "produces a value JSON cannot express, so it could be stored and never read back. The whole "
             + "call was refused and nothing was written. Omit the key, or send JSON null, to leave it unset.";
    }

    public static bool Representable(JsonElement number) => TryRepresentable(number, out _);

    // The same test, handing over the value it read so that a caller reads the number once.
    internal static bool TryRepresentable(JsonElement number, out double value) =>
        number.TryGetDouble(out value) & double.IsFinite(value);

    public static readonly IReadOnlyList<string> ScalarKinds = [KindString, KindNumber, KindBoolean];

    public enum MapValueAdmission { Admitted, NotScalar, ArrayElementNotString, Unrepresentable, ObjectMemberNotScalar }

    public static MapValueAdmission AdmitMapValue(
        string argument,
        string key,
        JsonElement value,
        bool allowsStringArrayValues,
        bool allowsObjectValues,
        out object? bound,
        out NumericFieldLexeme? number,
        out string? refused)
    {
        bound = null;
        number = null;
        refused = null;
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                bound = value.GetString();
                return MapValueAdmission.Admitted;
            case JsonValueKind.Number:
                if (!Representable(value))
                {
                    refused = $"'{argument}.{key}' got a JSON number outside the range this server can "
                            + "represent";
                    return MapValueAdmission.Unrepresentable;
                }
                number = NumericFieldLexeme.FromToken(JsonMarshal.GetRawUtf8Value(value));
                bound = value.GetDouble();
                return MapValueAdmission.Admitted;
            case JsonValueKind.True:
                bound = true;
                return MapValueAdmission.Admitted;
            case JsonValueKind.False:
                bound = false;
                return MapValueAdmission.Admitted;
            case JsonValueKind.Null:
                return MapValueAdmission.Admitted;
            case JsonValueKind.Array when allowsStringArrayValues:
            {
                var elements = new List<string>();
                foreach (var element in value.EnumerateArray())
                {
                    if (element.ValueKind == JsonValueKind.String)
                    {
                        elements.Add(element.GetString()!);
                        continue;
                    }
                    var elementKind = McpArgs.WireKind(element.ValueKind);
                    refused = $"'{argument}.{key}' is an array carrying {Article(elementKind)} "
                            + $"{elementKind} element";
                    return MapValueAdmission.ArrayElementNotString;
                }
                bound = elements;
                return MapValueAdmission.Admitted;
            }
            case JsonValueKind.Object when allowsObjectValues:
            {
                if (FieldObjectValue.TryBind(value, out var place, out var why))
                {
                    bound = place;
                    return MapValueAdmission.Admitted;
                }
                refused = $"'{argument}.{key}' is an object that cannot be stored: {why}";
                return MapValueAdmission.ObjectMemberNotScalar;
            }
            default:
            {
                refused = NotScalar(argument, key, value.ValueKind);
                return MapValueAdmission.NotScalar;
            }
        }
    }

    private static string NotScalar(string argument, string key, JsonValueKind sent)
    {
        var kind = McpArgs.WireKind(sent);
        return $"'{argument}.{key}' is {Article(kind)} {kind}";
    }

    public static string? ValidateMapArguments(
        string toolName, IReadOnlyDictionary<string, McpArgumentContract> declared, JsonElement args)
    {
        if (args.ValueKind != JsonValueKind.Object) return null;

        List<string>? duplicated = null;
        List<string>? offending = null;
        List<string>? badElements = null;
        List<string>? unrepresentable = null;
        List<string>? badObjects = null;
        foreach (var prop in args.EnumerateObject())
        {
            if (!declared.TryGetValue(prop.Name, out var contract)) continue;
            if (contract.DeclaredType != TypeObject) continue;
            if (prop.Value.ValueKind != JsonValueKind.Object) continue;

            HashSet<string>? seen = null;
            foreach (var entry in prop.Value.EnumerateObject())
            {
                seen ??= new HashSet<string>(StringComparer.Ordinal);
                if (!seen.Add(entry.Name))
                {
                    (duplicated ??= []).Add($"'{prop.Name}.{entry.Name}'");
                    continue;
                }

                switch (AdmitMapValue(
                    prop.Name, entry.Name, entry.Value, contract.AllowsStringArrayValues,
                    contract.AllowsObjectValues, out _, out _, out var refused))
                {
                    case MapValueAdmission.NotScalar: (offending ??= []).Add(refused!); break;
                    case MapValueAdmission.ArrayElementNotString: (badElements ??= []).Add(refused!); break;
                    case MapValueAdmission.Unrepresentable: (unrepresentable ??= []).Add(refused!); break;
                    case MapValueAdmission.ObjectMemberNotScalar: (badObjects ??= []).Add(refused!); break;
                }
            }
        }

        return MapRefusal(toolName, duplicated, offending, badElements, unrepresentable, badObjects);
    }

    public static string? ConfiguredMapBody<TValue>(
        string argument, IEnumerable<KeyValuePair<string, TValue>>? map, bool allowsStringArrayValues, bool allowsObjectValues)
    {
        if (map is null) return null;
        List<string>? offending = null;
        List<string>? badElements = null;
        List<string>? unrepresentable = null;
        List<string>? badObjects = null;
        foreach (var entry in map)
        {
            var (admission, refused) = (object?)entry.Value switch
            {
                JsonElement element => (AdmitMapValue(
                    argument, entry.Key, element, allowsStringArrayValues, allowsObjectValues, out _, out _,
                    out var why), why),
                List<string> when !allowsStringArrayValues =>
                    (MapValueAdmission.NotScalar, NotScalar(argument, entry.Key, JsonValueKind.Array)),
                FieldObjectValue when !allowsObjectValues =>
                    (MapValueAdmission.NotScalar, NotScalar(argument, entry.Key, JsonValueKind.Object)),
                _ => (MapValueAdmission.Admitted, null),
            };
            switch (admission)
            {
                case MapValueAdmission.NotScalar: (offending ??= []).Add(refused!); break;
                case MapValueAdmission.ArrayElementNotString: (badElements ??= []).Add(refused!); break;
                case MapValueAdmission.Unrepresentable: (unrepresentable ??= []).Add(refused!); break;
                case MapValueAdmission.ObjectMemberNotScalar: (badObjects ??= []).Add(refused!); break;
            }
        }
        return MapRefusal(null, null, offending, badElements, unrepresentable, badObjects) is { } message
            ? "{\"error\":\"" + JsonEncodedText.Encode(
                Scalars(message), System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping) + "\"}"
            : null;
    }

    // A key or a value of a request can hold a lone surrogate, which is no Unicode text and which the encoder refuses
    // with an exception: the UTF-8 round trip writes U+FFFD in its place and leaves every other character as it was.
    private static string Scalars(string text) =>
        System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(text));

    public static string? MapRefusal(
        string? toolName,
        IReadOnlyList<string>? duplicated,
        IReadOnlyList<string>? offending,
        IReadOnlyList<string>? badElements,
        IReadOnlyList<string>? unrepresentable,
        IReadOnlyList<string>? badObjects = null)
    {
        var prefix = toolName is null ? "" : $"Tool '{toolName}': ";
        if (duplicated is not null)
            return prefix + MapDuplicateKeyRefusal(duplicated.Distinct(StringComparer.Ordinal).ToList());
        if (offending is not null) return prefix + MapValueRefusal(offending);
        if (badElements is not null) return prefix + MapArrayElementRefusal(badElements);
        if (badObjects is not null) return prefix + MapObjectMemberRefusal(badObjects);
        return unrepresentable is null ? null : prefix + MapNumberRefusal(unrepresentable);
    }

    public static string? ValidateNumericArguments(
        string toolName, IReadOnlyDictionary<string, McpArgumentContract> declared, JsonElement args)
    {
        if (args.ValueKind != JsonValueKind.Object) return null;

        List<string>? bad = null;
        foreach (var prop in args.EnumerateObject())
        {
            if (!declared.TryGetValue(prop.Name, out var contract)) continue;
            var isInteger = contract.DeclaredType == TypeInteger;
            if (!isInteger && contract.DeclaredType != TypeNumber) continue;

            var value = prop.Value;
            if (value.ValueKind != JsonValueKind.Number) continue;

            string? reason = null;
            if (isInteger && !value.TryGetInt32(out _))
                reason = "a JSON number that is not a 32-bit integer — it is fractional, or outside "
                    + $"{int.MinValue}..{int.MaxValue}";
            else if (!isInteger && !Representable(value))
                reason = "a JSON number outside the range this server can represent";

            if (reason is not null) (bad ??= []).Add($"'{prop.Name}' got {reason}");
        }

        if (bad is null) return null;

        var plural = bad.Count == 1 ? "argument" : "arguments";
        return $"Unusable numeric {plural} for tool '{toolName}': {string.Join("; ", bad)}. "
            + "The whole call was refused and nothing was written. A value the server cannot convert is "
            + "rejected rather than dropped, because a dropped argument is indistinguishable from one "
            + "that was never sent. Omit the argument, or send JSON null, to leave it unset.";
    }

    public static string? Suggest(string supplied, IReadOnlyCollection<string> declared)
    {
        string? best = null;
        var bestTier = int.MaxValue;
        var bestDistance = int.MaxValue;

        foreach (var d in declared)
        {
            int tier, distance;
            if (string.Equals(d, supplied, StringComparison.OrdinalIgnoreCase))
            {
                tier = 1;
                distance = 0;
            }
            else if (StartsWithEither(d, supplied))
            {
                tier = 2;
                distance = Math.Abs(d.Length - supplied.Length);
            }
            else
            {
                if (Math.Abs(d.Length - supplied.Length) > 2) continue;
                distance = Distance(d, supplied);
                if (distance > 2) continue;
                tier = 3;
            }

            if (tier < bestTier
                || (tier == bestTier && distance < bestDistance)
                || (tier == bestTier && distance == bestDistance && best is not null && Prefer(d, best)))
            {
                best = d;
                bestTier = tier;
                bestDistance = distance;
            }
        }

        return best;
    }

    private static bool StartsWithEither(string a, string b) =>
        a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase);

    private static bool Prefer(string candidate, string incumbent) =>
        candidate.Length < incumbent.Length
        || (candidate.Length == incumbent.Length && string.CompareOrdinal(candidate, incumbent) < 0);

    private static int Distance(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) previous[j] = j;

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var substitution = previous[j - 1] + (char.ToLowerInvariant(a[i - 1]) == char.ToLowerInvariant(b[j - 1]) ? 0 : 1);
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), substitution);
            }
            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }

    private static IEnumerable<string> Ordered(IReadOnlyCollection<string> declared)
    {
        var list = new List<string>(declared);
        list.Sort(StringComparer.Ordinal);
        return list;
    }
}
