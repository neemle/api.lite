using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public class ConfiguredMapArrayValueTests
{
    private const string ToolPrefix = "Tool 'some.tool': ";

    public static TheoryData<string, bool> Admissions()
    {
        var data = new TheoryData<string, bool>();
        foreach (var optIn in new[] { false, true })
            foreach (var json in new[]
            {
                """{"fields":{}}""",
                """{"fields":{"a":"text","b":3,"c":true,"d":false,"e":null}}""",
                """{"fields":{"labels":["one","two"]}}""",
                """{"fields":{"labels":[]}}""",
                """{"fields":{"labels":[["one"]]}}""",
                """{"fields":{"labels":["one",1]}}""",
                """{"fields":{"labels":["one",null]}}""",
                """{"fields":{"labels":[1,2]}}""",
                """{"fields":{"labels":[{"deep":1}]}}""",
                """{"fields":{"labels":[true]}}""",
                """{"fields":{"a":{"deep":1}}}""",
                """{"fields":{"a":"1","a":"2"}}""",
                """{"fields":{"a":1e400}}""",
                """{"fields":{"a":"ok","b":[["x"]],"c":{"deep":1},"d":1e400}}""",
                """{"fields":{"a":[["x"]],"b":1e400}}""",
            })
                data.Add(json, optIn);
        return data;
    }


    [Theory(DisplayName = "the pre-dispatch validator and the wire parser return the SAME verdict and the "
                          + "SAME named offences for every map shape, under the opt-in and under the default")]
    [MemberData(nameof(Admissions))]
    public void Both_doors_return_one_verdict(string json, bool optIn)
    {
        var gate = PreDispatch(json, optIn);
        var (ok, value, error) = Parse(json, optIn);

        Assert.Equal(gate is null, ok);

        if (gate is null)
        {
            Assert.Equal("", error);
            Assert.NotNull(value);
            return;
        }

        Assert.Null(value);
        Assert.StartsWith(ToolPrefix, gate, StringComparison.Ordinal);
        Assert.Equal(gate[ToolPrefix.Length..], error);
        Assert.Contains("nothing was written", error, StringComparison.Ordinal);
    }


    [Fact(DisplayName = "under the opt-in a flat string array binds to its elements in order, and an EMPTY "
                        + "array binds to an empty sequence rather than to null")]
    public void The_opt_in_binds_a_flat_string_array_and_never_nulls_an_empty_one()
    {
        var (ok, value, error) = Parse("""{"fields":{"labels":["one","two"],"empty":[],"unset":null}}""", true);

        Assert.True(ok, error);
        Assert.NotNull(value);
        Assert.Equal(new[] { "one", "two" }, Assert.IsAssignableFrom<IReadOnlyList<string>>(value!["labels"]));

        Assert.True(value.ContainsKey("empty"));
        var empty = value["empty"];
        Assert.NotNull(empty);
        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<string>>(empty));

        Assert.True(value.ContainsKey("unset"));
        Assert.Null(value["unset"]);
    }


    [Fact(DisplayName = "the opt-in leaves every scalar binding exactly as the scalar map bound it")]
    public void The_opt_in_changes_no_scalar_binding()
    {
        const string json = """{"fields":{"a":"text","b":3,"c":true,"d":false,"e":null}}""";

        var (scalarOk, scalar, scalarError) = Parse(json, false);
        var (arrayOk, admitted, arrayError) = Parse(json, true);

        Assert.True(scalarOk, scalarError);
        Assert.True(arrayOk, arrayError);
        Assert.NotNull(scalar);
        Assert.NotNull(admitted);
        Assert.Equal(scalar!.Keys, admitted!.Keys);
        foreach (var key in scalar.Keys) Assert.Equal(scalar[key], admitted[key]);
    }


    [Theory(DisplayName = "by DEFAULT every array is refused in the sentence this server already used, "
                          + "so no existing caller of the scalar map is widened by this leaf")]
    [InlineData("""{"fields":{"labels":["one","two"]}}""")]
    [InlineData("""{"fields":{"labels":[]}}""")]
    [InlineData("""{"fields":{"labels":[1]}}""")]
    public void The_default_arm_still_refuses_every_array(string json)
    {
        var (ok, value, error) = Parse(json, false);

        Assert.False(ok);
        Assert.Null(value);
        Assert.Equal(McpArgumentValidation.MapValueRefusal(["'fields.labels' is an array"]), error);
        Assert.Equal(error, ScalarMap(json));
    }


    [Theory(DisplayName = "an opted-in array whose elements are not all strings is refused by its own "
                          + "clause, which names the offending element's kind and not 'non-scalar'")]
    [InlineData("""{"fields":{"labels":[["one"]]}}""", "an array carrying an array element")]
    [InlineData("""{"fields":{"labels":["one",1]}}""", "an array carrying a number element")]
    [InlineData("""{"fields":{"labels":["one",null]}}""", "an array carrying a null element")]
    [InlineData("""{"fields":{"labels":[{"deep":1}]}}""", "an array carrying an object element")]
    [InlineData("""{"fields":{"labels":[true]}}""", "an array carrying a boolean element")]
    public void An_opted_in_array_of_the_wrong_element_type_is_refused_by_its_own_clause(string json, string named)
    {
        var (ok, value, error) = Parse(json, true);

        Assert.False(ok);
        Assert.Null(value);
        Assert.Equal(McpArgumentValidation.MapArrayElementRefusal([$"'fields.labels' is {named}"]), error);
        Assert.Contains("An EMPTY array is accepted and means an empty set", error, StringComparison.Ordinal);
        Assert.DoesNotContain("Non-scalar map", error, StringComparison.Ordinal);
    }


    [Theory(DisplayName = "a nested object, a repeated key and an unrepresentable number are refused "
                          + "under the opt-in exactly as they are under the default")]
    [InlineData("""{"fields":{"a":{"deep":1}}}""", "Non-scalar map value")]
    [InlineData("""{"fields":{"a":"1","a":"2"}}""", "Repeated map key")]
    [InlineData("""{"fields":{"a":1e400}}""", "Unusable numeric map value")]
    public void The_opt_in_widens_nothing_but_the_array_kind(string json, string opening)
    {
        var (ok, value, error) = Parse(json, true);

        Assert.False(ok);
        Assert.Null(value);
        Assert.StartsWith(opening, error, StringComparison.Ordinal);
        Assert.Equal(ScalarMap(json), error);
    }


    [Fact(DisplayName = "an opted-in refusal names at most the cap and then COUNTS the rest, so the "
                        + "diagnostic's length is not chosen by the request")]
    public void An_opted_in_refusal_stays_capped()
    {
        var cap = McpArgumentValidation.MapRefusalNameCap;
        var keys = new List<string>();
        for (var i = 0; i < cap + 5; i++) keys.Add($"\"k{i}\":[1]");

        var (ok, _, error) = Parse("{\"fields\":{" + string.Join(",", keys) + "}}", true);

        Assert.False(ok);
        Assert.Contains($"and 5 more not named here — {cap + 5} in all.", error, StringComparison.Ordinal);
        Assert.Contains($"'fields.k{cap - 1}'", error, StringComparison.Ordinal);
        Assert.DoesNotContain($"'fields.k{cap}'", error, StringComparison.Ordinal);
    }


    [Fact(DisplayName = "an opted-in TRUE flag survives McpToolArgumentSpec through the projection "
                        + "McpController's DeclaredArgContracts is built from, and every other argument stays false")]
    public void The_flag_survives_the_contract_projection()
    {
        var contracts = McpArgumentValidation.Contracts(new McpToolSpec(
            "thing.update",
            "update one thing",
            [
                new("fields", McpArgumentValidation.TypeObject, false, null, AllowsStringArrayValues: true),
                new("scalars", McpArgumentValidation.TypeObject, false, null),
                new("title", McpArgumentValidation.TypeString, false, null),
            ]));

        Assert.True(contracts["fields"].AllowsStringArrayValues);
        Assert.False(contracts["scalars"].AllowsStringArrayValues);
        Assert.False(contracts["title"].AllowsStringArrayValues);
        Assert.Equal(McpArgumentValidation.TypeObject, contracts["fields"].DeclaredType);
        Assert.False(contracts["fields"].AcceptsBareString);
    }


    [Fact(DisplayName = "the opt-in defaults to FALSE on the argument spec and on the runtime contract alike")]
    public void The_opt_in_defaults_to_false_on_both_carriers()
    {
        Assert.False(new McpToolArgumentSpec("fields", "object", false, null).AllowsStringArrayValues);
        Assert.False(new McpToolArgumentSpec("q", "array", false, null, true).AllowsStringArrayValues);
        Assert.False(new McpArgumentValidation.McpArgumentContract("object").AllowsStringArrayValues);
        Assert.False(new McpArgumentValidation.McpArgumentContract("array", true).AllowsStringArrayValues);
    }


    [Fact(DisplayName = "the published expectation for a map argument states the array form only where the "
                        + "container opted in, so the refusal never understates what it would accept")]
    public void The_declared_expectation_follows_the_flag()
    {
        Assert.Contains("or flat arrays of strings", Kinds(true), StringComparison.Ordinal);
        Assert.DoesNotContain("or flat arrays of strings", Kinds(false), StringComparison.Ordinal);
        Assert.Contains("an object whose values are scalars", Kinds(false), StringComparison.Ordinal);
    }


    [Fact(DisplayName = "the argument-level refusal names the array form only where the container opted in")]
    public void The_argument_level_refusal_follows_the_flag()
    {
        var (defaulted, optedIn) = (Parse("""{"fields":"text"}""", false), Parse("""{"fields":"text"}""", true));

        Assert.False(defaulted.Ok);
        Assert.False(optedIn.Ok);
        Assert.Contains("must be an object whose values are scalars; got a string", defaulted.Error,
            StringComparison.Ordinal);
        Assert.Contains("must be an object whose values are scalars or flat arrays of strings; got a string",
            optedIn.Error, StringComparison.Ordinal);
    }


    private static string? PreDispatch(string json, bool optIn)
    {
        var declared = new Dictionary<string, McpArgumentValidation.McpArgumentContract>(StringComparer.Ordinal)
        {
            ["fields"] = new(McpArgumentValidation.TypeObject, AllowsStringArrayValues: optIn),
        };

        using var doc = JsonDocument.Parse(json);
        return McpArgumentValidation.ValidateMapArguments("some.tool", declared, doc.RootElement);
    }


    private static (bool Ok, IReadOnlyDictionary<string, object?>? Value, string Error) Parse(
        string json, bool optIn)
    {
        using var doc = JsonDocument.Parse(json);
        var ok = McpArgs.TryConfiguredMap(doc.RootElement, "fields", optIn, out var value, out var error);
        return (ok, value, error);
    }


    private static string ScalarMap(string json)
    {
        using var doc = JsonDocument.Parse(json);
        Assert.False(McpArgs.TryScalarMap(doc.RootElement, "fields", out _, out var error));
        return error;
    }


    private static string Kinds(bool optIn)
    {
        var declared = new Dictionary<string, McpArgumentValidation.McpArgumentContract>(StringComparer.Ordinal)
        {
            ["fields"] = new(McpArgumentValidation.TypeObject, AllowsStringArrayValues: optIn),
        };

        var refusal = McpArgumentValidation.ValidateKinds(
            "some.tool", declared,
            [new KeyValuePair<string, string>("fields", McpArgumentValidation.KindString)]);

        Assert.NotNull(refusal);
        return refusal!;
    }


}
