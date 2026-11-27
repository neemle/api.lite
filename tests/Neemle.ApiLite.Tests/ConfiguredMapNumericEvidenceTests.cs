using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public class ConfiguredMapNumericEvidenceTests
{
    private const string Beyond = "9007199254740993";
    private const string Edge = "9007199254740991";

    private static IReadOnlyDictionary<string, object?> Bind(string fieldsJson, bool optIn = false)
    {
        using var doc = JsonDocument.Parse("{\"fields\":" + fieldsJson + "}");
        Assert.True(McpArgs.TryConfiguredMap(doc.RootElement, "fields", optIn, out var value, out var error), error);
        return Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(value);
    }

    private static ConfiguredFieldMap BindMap(string fieldsJson, bool optIn = false) =>
        Assert.IsType<ConfiguredFieldMap>(Bind(fieldsJson, optIn));


    [Fact(DisplayName = "a money-shaped number above 2^53 binds with evidence recording the original token while the dictionary value is still a double")]
    public void The_original_token_survives_beside_the_rounded_scalar()
    {
        var map = BindMap("{\"amount\":" + Beyond + "}");

        var scalar = Assert.IsType<double>(map["amount"]);
        Assert.Equal(9007199254740992d, scalar);

        var evidence = map.NumberTokenOf("amount");
        Assert.NotNull(evidence);
        Assert.True(evidence.Value.IsWellFormed);
        Assert.False(evidence.Value.IsOverlong);
        Assert.False(evidence.Value.IsIntegralWithin(NumericFieldLexeme.MaxSafeInteger, allowNegative: true));
        Assert.Equal(
            NumericFieldLexeme.FromToken(Beyond).IsIntegralWithin(NumericFieldLexeme.MaxSafeInteger, true),
            evidence.Value.IsIntegralWithin(NumericFieldLexeme.MaxSafeInteger, true));
    }


    [Fact(DisplayName = "the evidence is the token, not the scalar: the edge token is within the safe bound and a fractional token that rounds to an integer is not integral")]
    public void The_evidence_differs_from_what_the_scalar_would_say()
    {
        var map = BindMap("{\"edge\":" + Edge + ",\"rounded\":1.0000000000000001,\"tiny\":1e-400}");

        Assert.True(map.NumberTokenOf("edge")!.Value.IsIntegralWithin(NumericFieldLexeme.MaxSafeInteger, true));

        Assert.Equal(1d, map["rounded"]);
        Assert.False(map.NumberTokenOf("rounded")!.Value.IsIntegralWithin(5, true));

        Assert.Equal(0d, map["tiny"]);
        Assert.False(map.NumberTokenOf("tiny")!.Value.IsIntegralWithin(5, true));
    }


    [Fact(DisplayName = "an overlong number token is recorded as overlong while the scalar still binds, with no work proportional to the token")]
    public void An_overlong_token_is_bounded_evidence()
    {
        var hostile = "0." + new string('0', 1_000_000) + "1";

        var map = BindMap("{\"amount\":" + hostile + "}");

        Assert.Equal(0d, map["amount"]);
        Assert.True(map.NumberTokenOf("amount")!.Value.IsOverlong);
    }


    [Fact(DisplayName = "only number entries carry evidence: strings, booleans, nulls and absent keys answer null")]
    public void Only_numbers_carry_evidence()
    {
        var map = BindMap("{\"n\":3,\"s\":\"3\",\"b\":true,\"z\":null}");

        Assert.NotNull(map.NumberTokenOf("n"));
        Assert.Null(map.NumberTokenOf("s"));
        Assert.Null(map.NumberTokenOf("b"));
        Assert.Null(map.NumberTokenOf("z"));
        Assert.Null(map.NumberTokenOf("missing"));
    }


    [Fact(DisplayName = "every value stays the existing scalar: double, string, bool, null or a flat string list, never a wrapper or a lexeme")]
    public void Values_are_scalars_and_never_wrappers()
    {
        var map = BindMap("{\"n\":1.5,\"s\":\"x\",\"b\":false,\"z\":null,\"l\":[\"a\",\"b\"]}", optIn: true);

        Assert.Equal(5, map.Count);
        Assert.Equal(["b", "l", "n", "s", "z"], map.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
        Assert.Equal(1.5d, Assert.IsType<double>(map["n"]));
        Assert.Equal("x", Assert.IsType<string>(map["s"]));
        Assert.False(Assert.IsType<bool>(map["b"]));
        Assert.Null(map["z"]);
        Assert.Equal(["a", "b"], Assert.IsAssignableFrom<IReadOnlyList<string>>(map["l"]));
        Assert.DoesNotContain(map.Values, v => v is NumericFieldLexeme or ConfiguredFieldMap);
        Assert.Null(map.NumberTokenOf("l"));
    }


    [Fact(DisplayName = "both entry points return the evidence-carrying map, and the flat string array opt-in still binds")]
    public void Both_binder_entry_points_carry_evidence()
    {
        using var doc = JsonDocument.Parse("{\"fields\":{\"amount\":" + Beyond + "}}");

        Assert.True(McpArgs.TryScalarMap(doc.RootElement, "fields", out var scalarMap, out _));
        Assert.True(McpArgs.TryConfiguredMap(doc.RootElement, "fields", true, out var configuredMap, out _));

        Assert.NotNull(Assert.IsType<ConfiguredFieldMap>(scalarMap).NumberTokenOf("amount"));
        Assert.NotNull(Assert.IsType<ConfiguredFieldMap>(configuredMap).NumberTokenOf("amount"));

        var arrays = BindMap("{\"labels\":[\"a\",\"b\"],\"amount\":2}", optIn: true);
        Assert.Equal(["a", "b"], Assert.IsAssignableFrom<IReadOnlyList<string>>(arrays["labels"]));
        Assert.NotNull(arrays.NumberTokenOf("amount"));
    }


    [Fact(DisplayName = "the map enumerates, looks up and counts like a plain dictionary")]
    public void The_map_behaves_as_a_read_only_dictionary()
    {
        var map = BindMap("{\"a\":1,\"b\":\"two\"}");
        IReadOnlyDictionary<string, object?> view = map;

        Assert.True(view.ContainsKey("a"));
        Assert.False(view.ContainsKey("c"));
        Assert.True(view.TryGetValue("b", out var b));
        Assert.Equal("two", b);
        Assert.False(view.TryGetValue("c", out var c));
        Assert.Null(c);
        Assert.Equal(2, view.Count);
        Assert.Equal(["a", "b"], view.Select(e => e.Key).ToArray());
        Assert.Equal(2, ((System.Collections.IEnumerable)view).Cast<object>().Count());
        Assert.Throws<KeyNotFoundException>(() => view["c"]);
    }


    [Fact(DisplayName = "an absent, null or empty container binds exactly as before: no map when absent or null, an empty map when {}")]
    public void Omission_and_null_keep_their_behavior()
    {
        using var absent = JsonDocument.Parse("{}");
        Assert.True(McpArgs.TryConfiguredMap(absent.RootElement, "fields", false, out var none, out _));
        Assert.Null(none);

        using var nulled = JsonDocument.Parse("{\"fields\":null}");
        Assert.True(McpArgs.TryConfiguredMap(nulled.RootElement, "fields", false, out var alsoNone, out _));
        Assert.Null(alsoNone);

        var empty = BindMap("{}");
        Assert.Empty(empty);
        Assert.Null(empty.NumberTokenOf("anything"));
    }


    [Theory(DisplayName = "refusals and their precedence are unchanged: a repeated key, a nested value, an array without opt-in and a number outside the double range bind nothing")]
    [InlineData("{\"a\":1,\"a\":2}", "Repeated map key")]
    [InlineData("{\"a\":{\"x\":1}}", "Non-scalar map value")]
    [InlineData("{\"a\":[\"x\"]}", "Non-scalar map value")]
    [InlineData("{\"a\":1e400}", "Unusable numeric map value")]
    public void Refusals_still_bind_nothing(string fieldsJson, string expected)
    {
        using var doc = JsonDocument.Parse("{\"fields\":" + fieldsJson + "}");

        Assert.False(McpArgs.TryScalarMap(doc.RootElement, "fields", out var value, out var error));
        Assert.Null(value);
        Assert.Contains(expected, error, StringComparison.Ordinal);
    }


    [Fact(DisplayName = "the pre-dispatch check discards the evidence: it neither refuses the 2^53 token nor changes its verdict on a number outside the double range")]
    public void The_pre_dispatch_check_is_unchanged()
    {
        var declared = new Dictionary<string, McpArgumentValidation.McpArgumentContract>(StringComparer.Ordinal)
        {
            ["fields"] = new(McpArgumentValidation.TypeObject),
        };

        using var fine = JsonDocument.Parse("{\"fields\":{\"amount\":" + Beyond + "}}");
        Assert.Null(McpArgumentValidation.ValidateMapArguments("some.tool", declared, fine.RootElement));

        using var broken = JsonDocument.Parse("{\"fields\":{\"amount\":1e400}}");
        Assert.Contains(
            "Unusable numeric map value",
            McpArgumentValidation.ValidateMapArguments("some.tool", declared, broken.RootElement),
            StringComparison.Ordinal);
    }


}
