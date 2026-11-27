using Xunit;

namespace Neemle.ApiLite.Tests;

public class McpArgumentKindValidationTests
{
    private static readonly Dictionary<string, McpArgumentValidation.McpArgumentContract> Search = new(StringComparer.Ordinal)
    {
        ["scopeId"] = new("string"),
        ["q"] = new("string"),
        ["limit"] = new("integer"),
        ["rank"] = new("number"),
        ["active"] = new("boolean"),
        ["status"] = new("array", AcceptsBareString: true),
        ["mentions"] = new("array"),
    };

    private static string? Check(params (string Name, string Kind)[] supplied) =>
        McpArgumentValidation.ValidateKinds(
            "thing.search", Search, supplied.Select(s => new KeyValuePair<string, string>(s.Name, s.Kind)));

    [Fact]
    public void A_correctly_typed_call_is_accepted()
    {
        Assert.Null(Check(
            ("scopeId", "string"), ("q", "string"), ("limit", "number"),
            ("rank", "number"), ("active", "boolean"), ("status", "array")));
    }


    [Theory]
    [InlineData("number", "got a number")]
    [InlineData("boolean", "got a boolean")]
    [InlineData("object", "got an object")]
    [InlineData("array", "got an array")]
    public void A_non_string_kind_on_a_string_argument_is_refused(string kind, string received)
    {
        var error = Check(("q", kind));

        Assert.NotNull(error);
        Assert.Contains("'q'", error);
        Assert.Contains("expects a string", error);
        Assert.Contains(received, error);
        Assert.Contains("thing.search", error);
    }


    [Theory]
    [InlineData("scopeId")]
    [InlineData("q")]
    [InlineData("limit")]
    [InlineData("rank")]
    [InlineData("active")]
    [InlineData("status")]
    [InlineData("mentions")]
    public void Json_null_still_means_absent_and_is_never_a_type_error(string argument)
    {
        Assert.Null(Check((argument, "null")));
    }


    [Theory]
    [InlineData("limit", "string")]
    [InlineData("limit", "number")]
    [InlineData("rank", "string")]
    [InlineData("rank", "number")]
    public void A_numeric_argument_still_accepts_a_string(string argument, string kind)
    {
        Assert.Null(Check((argument, kind)));
    }


    [Theory]
    [InlineData("boolean")]
    [InlineData("object")]
    [InlineData("array")]
    public void A_numeric_argument_still_refuses_a_kind_no_reader_accepts(string kind)
    {
        var error = Check(("limit", kind));

        Assert.NotNull(error);
        Assert.Contains("'limit'", error);
        Assert.Contains("expects an integer", error);
    }


    [Fact]
    public void Value_parseability_is_deliberately_not_this_rule_s_business()
    {
        Assert.Null(Check(("limit", "string")));
    }


    [Theory]
    [InlineData("array")]
    [InlineData("string")]
    public void A_set_argument_accepts_an_array_or_one_bare_string(string kind)
    {
        Assert.Null(Check(("status", kind)));
    }


    [Fact]
    public void An_array_argument_without_that_contract_still_refuses_a_bare_string()
    {
        var error = Check(("mentions", "string"));

        Assert.NotNull(error);
        Assert.Contains("'mentions'", error);
        Assert.Contains("expects an array", error);
        Assert.DoesNotContain("bare string", error);
    }


    [Fact]
    public void A_boolean_argument_refuses_a_quoted_boolean()
    {
        var error = Check(("active", "string"));

        Assert.NotNull(error);
        Assert.Contains("'active'", error);
        Assert.Contains("unquoted true or false", error);
    }


    [Fact]
    public void An_undeclared_name_is_left_to_the_name_check()
    {
        Assert.Null(Check(("query", "number")));
    }


    [Fact]
    public void All_mistyped_arguments_are_reported_together()
    {
        var error = Check(("q", "number"), ("active", "string"), ("status", "object"));

        Assert.NotNull(error);
        Assert.Contains("'q'", error);
        Assert.Contains("'active'", error);
        Assert.Contains("'status'", error);
        Assert.Contains("arguments", error);
    }


    [Fact(DisplayName = "an unrecognised declared type is REFUSED for every kind a value can carry — JSON null excepted, because absence is read first — and the refusal names the type")]
    public void An_unrecognized_declared_type_is_refused_rather_than_accepted_by_fall_through()
    {
        var declared = new Dictionary<string, McpArgumentValidation.McpArgumentContract>(StringComparer.Ordinal)
        {
            ["odd"] = new("some-future-type"),
        };

        Assert.Null(McpArgumentValidation.ValidateKinds(
            "some.tool", declared,
            [new KeyValuePair<string, string>("odd", McpArgumentValidation.KindNull)]));

        foreach (var kind in McpArgumentValidation.WireKinds)
        {
            var error = McpArgumentValidation.ValidateKinds(
                "some.tool", declared, [new KeyValuePair<string, string>("odd", kind)]);

            Assert.NotNull(error);
            Assert.Contains("some-future-type", error);
            Assert.Contains("'odd'", error);
            Assert.DoesNotContain("Wrong type for argument", error);
        }

        Assert.False(McpArgumentValidation.IsRecognizedDeclaredType("some-future-type"));
        foreach (var known in new[] { "string", "integer", "number", "boolean", "array", "object" })
            Assert.True(McpArgumentValidation.IsRecognizedDeclaredType(known), known);
    }


}
