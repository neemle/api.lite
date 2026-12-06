using System.Text.Json;
using Xunit;
using static Neemle.ApiLite.McpArgumentValidation;

namespace Neemle.ApiLite.Tests;

// APIL-20 P1 (Runtime, unit stage): the pre-dispatch checks of McpArgumentValidation, each called with the input that
// reaches every branch, and with the input that stops each at its guard.
[Trait("Layer", "Unit")]
public sealed class RuntimeMcpArgumentValidationTests
{
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    private static KeyValuePair<string, string> Kind(string name, string kind) => new(name, kind);

    private static McpArgumentContract Typed(
        string type, bool bare = false, bool arrays = false, bool objects = false) =>
        new(type, bare, arrays, objects);

    private static IReadOnlyDictionary<string, McpArgumentContract> Declared(
        params (string, McpArgumentContract)[] one) =>
        one.ToDictionary(x => x.Item1, x => x.Item2);

    [Fact(DisplayName = "an unknown argument is named with its suggestion, and none is named when nothing is near")]
    public void Validate_names_unknown_arguments()
    {
        var declared = new[] { "limit", "offset" };

        Assert.Null(Validate("t", declared, ["limit"]));
        var one = Validate("t", declared, ["limt"])!;
        var two = Validate("t", declared, ["limt", "qqqqqqqq"])!;
        var bare = Validate("t", [], ["x"])!;

        Assert.StartsWith(
            "Unknown argument for tool 't': 'limt' (did you mean 'limit'?). Declared arguments: limit, offset.", one);
        Assert.StartsWith("Unknown arguments for tool 't': 'limt' (did you mean 'limit'?), 'qqqqqqqq'. ", two);
        Assert.StartsWith("Unknown argument for tool 't': 'x'. Declared arguments: (none). ", bare);
    }

    [Fact(DisplayName = "an argument sent twice is named once, and nothing is named for distinct names")]
    public void ValidateNoDuplicates_names_repeats()
    {
        Assert.Null(ValidateNoDuplicates("t", []));
        Assert.Null(ValidateNoDuplicates("t", ["a", "b"]));
        var message = ValidateNoDuplicates("t", ["a", "b", "a", "a", "b"])!;

        Assert.StartsWith("Tool 't': argument(s) a, b appear more than once in this call. ", message);
    }

    [Fact(DisplayName = "a required argument is satisfied by its name or an alias, and null counts as absent")]
    public void ValidateRequired_reads_the_supplied_kinds()
    {
        var required = new[]
        {
            new McpRequiredArgument("id"),
            new McpRequiredArgument("name", ["title"]),
            new McpRequiredArgument("tag", ["a", "b"]),
            new McpRequiredArgument("empty", []),
        };
        var all = new[]
        {
            Kind("id", "string"), Kind("title", "string"), Kind("b", "string"), Kind("empty", "string"),
        };

        Assert.Null(ValidateRequired("t", required, all));
        var none = ValidateRequired("t", required, [])!;
        var nulls = ValidateRequired("t", required, [Kind("id", "null")])!;
        var some = ValidateRequired("t", [required[0]], [Kind("zz", "string")])!;

        Assert.StartsWith("Missing required arguments for tool 't': 'id', 'name' (or its alias 'title'), "
            + "'tag' (or its aliases 'a' or 'b'), 'empty'. ", none);
        Assert.StartsWith("Missing required arguments for tool 't': 'id', ", nulls);
        Assert.StartsWith("Missing required argument for tool 't': 'id'. ", some);
        Assert.Null(ValidateRequired("t", [], []));
        Assert.NotNull(ValidateRequired("t", [required[1]], [Kind("zz", "string")]));
        Assert.Null(ValidateRequired("t", [required[1]], [Kind("title", "string")]));
    }

    [Fact(DisplayName = "a required group is satisfied by any one spelling and refused with the group's own reason")]
    public void ValidateRequiredGroup_reads_the_supplied_kinds()
    {
        var groups = new[] { new McpRequiredArgument("name", ["title"]), new McpRequiredArgument("id") };

        Assert.Null(ValidateRequiredGroup("t", groups, [Kind("title", "string"), Kind("id", "number")]));
        var none = ValidateRequiredGroup("t", groups, [])!;
        var nulls = ValidateRequiredGroup("t", groups, [Kind("id", "null"), Kind("name", "null")])!;
        var one = ValidateRequiredGroup("t", [groups[1]], [Kind("name", "string")])!;

        Assert.StartsWith(
            "Missing required arguments for tool 't': 'name' (or its alias 'title'), 'id'. Each of ", none);
        Assert.StartsWith("Missing required arguments for tool 't': ", nulls);
        Assert.StartsWith("Missing required argument for tool 't': 'id'. Each of ", one);
    }

    [Fact(DisplayName = "the contracts of a tool carry each declared type and the three map flags")]
    public void Contracts_copy_the_specs()
    {
        var tool = new McpToolSpec("t", "d",
        [
            new McpToolArgumentSpec("a", "array", false, null, AcceptsBareString: true),
            new McpToolArgumentSpec(
                "o", "object", false, null, AllowsStringArrayValues: true, AllowsObjectValues: true),
        ]);

        var contracts = Contracts(tool);

        Assert.Equal(Typed("array", bare: true), contracts["a"]);
        Assert.Equal(Typed("object", arrays: true, objects: true), contracts["o"]);
        Assert.Empty(Contracts(new McpToolSpec("t", "d", [])));
    }

    [Fact(DisplayName = "the declarable types are recognised, and the any type and an unknown type are told apart")]
    public void Declared_types_are_recognised()
    {
        foreach (var type in DeclarableTypes) Assert.True(IsRecognizedDeclaredType(type), type);
        Assert.True(IsRecognizedDeclaredType(TypeAny));
        Assert.False(IsRecognizedDeclaredType("guid"));
        Assert.Equal("a", Article(KindString));
        Assert.Equal("an", Article(KindObject));
        Assert.Equal("an", Article(KindArray));
    }

    [Fact(DisplayName = "ValidateKinds accepts what a declared type takes and refuses each kind it does not")]
    public void ValidateKinds_reads_each_type()
    {
        var declared = Declared(
            ("s", Typed("string")), ("i", Typed("integer")), ("n", Typed("number")), ("b", Typed("boolean")),
            ("a", Typed("array")), ("ab", Typed("array", bare: true)), ("o", Typed("object")), ("x", Typed("any")));
        var fine = new[]
        {
            Kind("s", "string"), Kind("i", "number"), Kind("i", "string"), Kind("n", "number"), Kind("n", "string"),
            Kind("b", "boolean"), Kind("a", "array"), Kind("ab", "string"), Kind("o", "object"), Kind("x", "object"),
            Kind("s", "null"), Kind("undeclared", "number"),
        };

        Assert.Null(ValidateKinds("t", declared, fine));
        var one = ValidateKinds("t", declared, [Kind("s", "number")])!;
        var many = ValidateKinds(
            "t", declared,
            [Kind("i", "boolean"), Kind("n", "array"), Kind("b", "string"), Kind("a", "string"), Kind("ab", "object"),
             Kind("o", "array")])!;

        Assert.StartsWith("Wrong type for argument of tool 't': 's' expects a string, got a number. ", one);
        Assert.Contains("'i' expects an integer (a JSON number, or a string holding one), got a boolean", many);
        Assert.Contains("'n' expects a number (a JSON number, or a string holding one), got an array", many);
        Assert.Contains("'b' expects a boolean (unquoted true or false), got a string", many);
        Assert.Contains("'a' expects an array, got a string", many);
        Assert.Contains("'ab' expects an array (or one bare string), got an object", many);
        Assert.Contains(
            "'o' expects an object whose values are scalars (a string, a number, a boolean, or null for unset), "
            + "got an array", many);
        Assert.StartsWith("Wrong type for arguments of tool 't': ", many);
    }

    [Fact(DisplayName = "an object argument names the nested values its contract allows")]
    public void ValidateKinds_names_the_object_contract()
    {
        var arrays = Declared(("o", Typed("object", arrays: true)));
        var objects = Declared(("o", Typed("object", objects: true)));
        var both = Declared(("o", Typed("object", arrays: true, objects: true)));

        var sent = new[] { Kind("o", "string") };

        Assert.Contains("unset), or flat arrays of strings, got a string", ValidateKinds("t", arrays, sent)!);
        Assert.Contains("unset), or objects of scalars, got a string", ValidateKinds("t", objects, sent)!);
        Assert.Contains(
            "unset), or flat arrays of strings, or objects of scalars, got a string", ValidateKinds("t", both, sent)!);
    }

    [Fact(DisplayName = "a declared type nothing checks is refused for every value sent under it, null excepted")]
    public void ValidateKinds_refuses_an_unknown_type()
    {
        var declared = Declared(("g", Typed("guid")), ("h", Typed("hash")));

        Assert.Null(ValidateKinds("t", declared, [Kind("g", "null")]));
        var one = ValidateKinds("t", declared, [Kind("g", "string")])!;
        var two = ValidateKinds("t", declared, [Kind("g", "string"), Kind("h", "number")])!;

        Assert.StartsWith("Unvalidatable argument for tool 't': 'g' is declared 'guid'. ", one);
        Assert.StartsWith(
            "Unvalidatable arguments for tool 't': 'g' is declared 'guid'; 'h' is declared 'hash'. ", two);
        Assert.Contains("The declarable types are: string, integer, number, boolean, array, object.", one);
    }

    [Fact(DisplayName = "the map refusal names at most ten values and counts the rest")]
    public void Capped_names_ten()
    {
        var short1 = Enumerable.Range(1, 10).Select(i => "k" + i).ToArray();
        var long1 = Enumerable.Range(1, 12).Select(i => "k" + i).ToArray();

        Assert.Equal(string.Join("; ", short1), Capped(short1));
        var capped = Capped(long1);
        Assert.StartsWith(string.Join("; ", short1) + "; and 2 more not named here — 12 in all. ", capped);
        Assert.DoesNotContain("k11", capped.Substring(0, capped.IndexOf("and 2 more", StringComparison.Ordinal)));
    }

    [Fact(DisplayName = "each map refusal pluralises on its count and states its own contract")]
    public void Map_refusals_pluralise()
    {
        Assert.StartsWith("Non-scalar map value: a. ", MapValueRefusal(["a"]));
        Assert.StartsWith("Non-scalar map values: a; b. ", MapValueRefusal(["a", "b"]));
        Assert.StartsWith("Unusable configured array value: a. ", MapArrayElementRefusal(["a"]));
        Assert.StartsWith("Unusable configured array values: a; b. ", MapArrayElementRefusal(["a", "b"]));
        Assert.StartsWith("Unusable configured object value: a. ", MapObjectMemberRefusal(["a"]));
        Assert.StartsWith("Unusable configured object values: a; b. ", MapObjectMemberRefusal(["a", "b"]));
        Assert.StartsWith("Repeated map key: a. ", MapDuplicateKeyRefusal(["a"]));
        Assert.StartsWith("Repeated map keys: a; b. ", MapDuplicateKeyRefusal(["a", "b"]));
        Assert.StartsWith("Unusable numeric map value: a. ", MapNumberRefusal(["a"]));
        Assert.StartsWith("Unusable numeric map values: a; b. ", MapNumberRefusal(["a", "b"]));
    }

    [Fact(DisplayName = "MapRefusal answers the first refusal in its order, with the tool's name when it has one")]
    public void MapRefusal_orders_the_refusals()
    {
        var one = new[] { "x" };

        Assert.Null(MapRefusal(null, null, null, null, null));
        Assert.StartsWith("Repeated map key", MapRefusal(null, one, one, one, one, one));
        Assert.StartsWith("Tool 't': Non-scalar map value", MapRefusal("t", null, one, one, one, one));
        Assert.StartsWith("Unusable configured array", MapRefusal(null, null, null, one, one, one));
        Assert.StartsWith("Unusable configured object", MapRefusal(null, null, null, null, one, one));
        Assert.StartsWith("Unusable numeric map", MapRefusal(null, null, null, null, one));
    }

    private static MapValueAdmission Admit(
        string json, bool arrays, bool objects, out object? bound, out string? refused) =>
        AdmitMapValue("m", "k", Json(json), arrays, objects, out bound, out _, out refused);

    [Fact(DisplayName = "AdmitMapValue binds each scalar kind, a flat string array and an object of scalars")]
    public void AdmitMapValue_binds_each_kind()
    {
        Assert.Equal(MapValueAdmission.Admitted, Admit("\"s\"", false, false, out var bound, out _));
        Assert.Equal("s", bound);
        Assert.Equal(MapValueAdmission.Admitted, Admit("2.5", false, false, out bound, out _));
        Assert.Equal(2.5, bound);
        Assert.Equal(MapValueAdmission.Admitted, Admit("true", false, false, out bound, out _));
        Assert.Equal(true, bound);
        Assert.Equal(MapValueAdmission.Admitted, Admit("false", false, false, out bound, out _));
        Assert.Equal(false, bound);
        Assert.Equal(MapValueAdmission.Admitted, Admit("null", false, false, out bound, out _));
        Assert.Null(bound);
        Assert.Equal(MapValueAdmission.Admitted, Admit("[\"a\",\"b\"]", true, false, out bound, out _));
        Assert.Equal(new[] { "a", "b" }, Assert.IsType<List<string>>(bound));
        Assert.Equal(MapValueAdmission.Admitted, Admit("{\"x\":1}", false, true, out bound, out _));
        Assert.IsType<FieldObjectValue>(bound);
    }

    [Fact(DisplayName = "AdmitMapValue refuses each other value with its own verdict and words")]
    public void AdmitMapValue_refuses_each_other_kind()
    {
        Assert.Equal(MapValueAdmission.Unrepresentable, Admit("1e999", false, false, out _, out var refused));
        Assert.Equal("'m.k' got a JSON number outside the range this server can represent", refused);
        Assert.Equal(MapValueAdmission.ArrayElementNotString, Admit("[\"a\",1]", true, false, out _, out refused));
        Assert.Equal("'m.k' is an array carrying a number element", refused);
        Assert.Equal(MapValueAdmission.ArrayElementNotString, Admit("[[]]", true, false, out _, out refused));
        Assert.Equal("'m.k' is an array carrying an array element", refused);
        Assert.Equal(MapValueAdmission.ObjectMemberNotScalar, Admit("{\"x\":[]}", false, true, out _, out refused));
        Assert.StartsWith("'m.k' is an object that cannot be stored: ", refused);
        Assert.Equal(MapValueAdmission.NotScalar, Admit("[1]", false, false, out _, out refused));
        Assert.Equal("'m.k' is an array", refused);
        Assert.Equal(MapValueAdmission.NotScalar, Admit("{}", true, false, out _, out refused));
        Assert.Equal("'m.k' is an object", refused);
    }

    [Fact(DisplayName = "ValidateMapArguments skips what is not a declared object map and reports each map fault")]
    public void ValidateMapArguments_reads_the_maps()
    {
        var declared = Declared(
            ("m", Typed("object", arrays: true, objects: true)), ("p", Typed("object")), ("s", Typed("string")));

        Assert.Null(ValidateMapArguments("t", declared, Json("[]")));
        Assert.Null(ValidateMapArguments(
            "t", declared, Json("{\"undeclared\":{\"k\":[]},\"s\":{\"k\":[]},\"p\":1,\"m\":{},\"p2\":{}}")));
        Assert.Null(ValidateMapArguments("t", declared, Json("{\"m\":{\"k\":[\"a\"],\"o\":{\"x\":1},\"n\":1}}")));
        Assert.StartsWith(
            "Tool 't': Repeated map key: 'm.k'.",
            ValidateMapArguments("t", declared, Json("{\"m\":{\"k\":1,\"k\":2,\"k\":3}}")));
        Assert.StartsWith(
            "Tool 't': Non-scalar map value: 'p.k' is an array.",
            ValidateMapArguments("t", declared, Json("{\"p\":{\"k\":[1]}}")));
        Assert.StartsWith(
            "Tool 't': Unusable configured array value: 'm.k' is an array carrying a number element.",
            ValidateMapArguments("t", declared, Json("{\"m\":{\"k\":[1]}}")));
        Assert.StartsWith(
            "Tool 't': Unusable numeric map value: 'p.k' got a JSON number",
            ValidateMapArguments("t", declared, Json("{\"p\":{\"k\":1e999}}")));
        Assert.StartsWith(
            "Tool 't': Unusable configured object value: 'm.k' is an object that cannot be stored",
            ValidateMapArguments("t", declared, Json("{\"m\":{\"k\":{\"x\":null}}}")));
    }

    private static Dictionary<string, JsonElement> One(string json) => new() { ["a"] = Json(json) };

    [Fact(DisplayName = "ConfiguredMapBody checks only the JSON elements of a bound map and answers a JSON error body")]
    public void ConfiguredMapBody_checks_elements()
    {
        var elements = new Dictionary<string, JsonElement>
        {
            ["fine"] = Json("\"x\""),
            ["array"] = Json("[1]"),
            ["objects"] = Json("{\"x\":[]}"),
            ["big"] = Json("1e999"),
            ["list"] = Json("[\"a\",1]"),
        };
        var plain = new Dictionary<string, object?> { ["a"] = "x", ["b"] = 1 };

        Assert.Null(ConfiguredMapBody<JsonElement>("m", null, false, false));
        Assert.Null(ConfiguredMapBody("m", plain, false, false));
        Assert.Null(ConfiguredMapBody("m", One("1"), false, false));
        var body = ConfiguredMapBody("m", elements, true, true)!;
        var scalar = ConfiguredMapBody("m", One("[1]"), false, false)!;
        var element = ConfiguredMapBody("m", One("[1]"), true, false)!;
        var member = ConfiguredMapBody("m", One("{\"x\":[]}"), false, true)!;
        var number = ConfiguredMapBody("m", One("1e999"), false, false)!;

        Assert.StartsWith("{\"error\":\"Non-scalar map value", scalar);
        Assert.Contains("'m.a' is an array", scalar);
        Assert.StartsWith("{\"error\":\"Unusable configured array value", element);
        Assert.StartsWith("{\"error\":\"Unusable configured object value", member);
        Assert.StartsWith("{\"error\":\"Unusable numeric map value", number);
        Assert.StartsWith("{\"error\":\"Unusable configured array values", body);
        Assert.EndsWith("\"}", body);
    }

    [Fact(DisplayName = "ValidateNumericArguments refuses a fractional or oversized integer and a number out of range")]
    public void ValidateNumericArguments_reads_the_numbers()
    {
        var declared = Declared(("i", Typed("integer")), ("n", Typed("number")), ("s", Typed("string")));

        Assert.Null(ValidateNumericArguments("t", declared, Json("[]")));
        Assert.Null(ValidateNumericArguments(
            "t", declared, Json("{\"i\":3,\"n\":1.5,\"s\":1.5,\"zz\":1.5,\"i2\":1.5}")));
        Assert.Null(ValidateNumericArguments("t", declared, Json("{\"i\":\"x\",\"n\":null}")));
        var one = ValidateNumericArguments("t", declared, Json("{\"i\":1.5}"))!;
        var big = ValidateNumericArguments("t", declared, Json("{\"i\":3000000000,\"n\":1e999}"))!;

        Assert.StartsWith(
            "Unusable numeric argument for tool 't': 'i' got a JSON number that is not a 32-bit integer "
            + "— it is fractional, or outside -2147483648..2147483647. ", one);
        Assert.StartsWith("Unusable numeric arguments for tool 't': 'i' got a JSON number that is not", big);
        Assert.Contains("; 'n' got a JSON number outside the range this server can represent. ", big);
    }

    [Fact(DisplayName = "Suggest prefers a case match, then a prefix, then the nearest within two edits")]
    public void Suggest_ranks_the_candidates()
    {
        Assert.Equal("Limit", Suggest("limit", ["limits", "Limit"]));
        Assert.Equal("offset", Suggest("off", ["offset", "offsetting"]));
        Assert.Equal("off", Suggest("offs", ["off", "offsetting"]));
        Assert.Equal("limit", Suggest("limt", ["limit", "limits"]));
        Assert.Equal("ab", Suggest("aa", ["ab", "ac", "abc"]));
        Assert.Equal("abc", Suggest("abd", ["abx", "abc"]));
        Assert.Equal("be", Suggest("bd", ["bf", "be", "bg"]));
        Assert.Equal("abd", Suggest("abcd", ["abxd", "abd"]));
        Assert.Equal("abd", Suggest("abcd", ["abd", "abxd"]));
        Assert.Null(Suggest("zzzzzz", ["limit", "offset"]));
        Assert.Null(Suggest("abcd", ["abxyz"]));
        Assert.Equal("abxy", Suggest("abcd", ["abxy"]));
        Assert.Null(Suggest("x", []));
        Assert.Equal("ab", Suggest("", ["ab"]));
        Assert.Equal("a", Suggest("ab", ["a"]));
        Assert.Equal("Id", Suggest("id", ["Id"]));
        Assert.Equal("kb", Suggest("ka", ["kb"]));
    }

    [Fact(DisplayName = "RefusedBeforeDispatch answers a tool error carrying the validation envelope")]
    public void RefusedBeforeDispatch_answers_a_validation_error()
    {
        var answer = RefusedBeforeDispatch("1", "no");

        Assert.Equal(
            McpWire.ToolError("1", "no", McpWire.BuildToolErrorEnvelope(OutcomeErrorKind.Validation, "no")), answer);
    }

    [Fact(DisplayName = "Representable accepts a finite number and refuses one beyond double")]
    public void Representable_refuses_infinity()
    {
        Assert.True(Representable(Json("1.5")));
        Assert.True(Representable(Json("-1e300")));
        Assert.False(Representable(Json("1e999")));
    }
}
