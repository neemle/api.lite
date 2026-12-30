using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): the query type of a parameter and whether it may be absent, asked of the type of
// each parameter of one method, and the role of a parameter whose attribute does not resolve.
[Trait("Layer", "Unit")]
public sealed class ParameterRolesQueryTests
{
    private const string Source = """
        using System;
        using System.Collections.Generic;
        namespace Q
        {
            public sealed class C
            {
                public void M(
                    string s, bool b, int i, long l, double d, float f, decimal m, DateTime t, Guid g, DateOnly o,
                    object x, int? ni, Guid? ng, string? ns, List<int>? li, List<int> nli,
                    Dictionary<string, string> dic, IReadOnlyList<string> many, IReadOnlyList<int> ints,
                    List<string> strings, int[] array, int[]? narray,
                    IReadOnlySet<string> set, [Missing] string broken, [Obsolete] string other) { }
            }
        }
        """;

    private static readonly GeneratorCompileHarness.Uncompilable StrayAttributes = new(
        "two parameters carry an attribute that does not resolve and one that may not stand there",
        "CS0246 The type or namespace name 'Missing' could not be found",
        "CS0246 The type or namespace name 'MissingAttribute' could not be found",
        "CS0592 Attribute 'Obsolete' is not valid");

    private static readonly Lazy<IMethodSymbol> Method = new(() =>
        GeneratorCompileHarness.Compile(
                "QueryTypes", Source, GeneratorCompileHarness.PlatformReferences(), doesNotCompile: StrayAttributes)
            .GetTypeByMetadataName("Q.C")!.GetMembers("M").OfType<IMethodSymbol>().Single());

    private static IParameterSymbol Parameter(string name) => Method.Value.Parameters.Single(p => p.Name == name);

    [Theory(DisplayName = "a query value is bound as the spelling of its type, a nullable one as the type it wraps, "
                          + "and a list only when it is a read-only list of one string argument")]
    [InlineData("s", "string")]
    [InlineData("b", "bool")]
    [InlineData("i", "int")]
    [InlineData("l", "long")]
    [InlineData("d", "double")]
    [InlineData("f", "float")]
    [InlineData("m", "decimal")]
    [InlineData("t", "datetime")]
    [InlineData("g", "guid")]
    [InlineData("o", "dateonly")]
    [InlineData("ni", "int")]
    [InlineData("ng", "guid")]
    [InlineData("many", "multi")]
    [InlineData("x", null)]
    [InlineData("li", null)]
    [InlineData("dic", null)]
    [InlineData("ints", null)]
    [InlineData("strings", null)]
    [InlineData("array", null)]
    [InlineData("set", null)]
    public void The_query_type(string name, string? expected) =>
        Assert.Equal(expected, ParameterRoles.QueryTypeOf(Parameter(name).Type));

    [Theory(DisplayName = "a query value may be absent when it is a nullable value type or an annotated reference "
                          + "type, a generic one included, and not otherwise")]
    [InlineData("s", false)]
    [InlineData("ns", true)]
    [InlineData("i", false)]
    [InlineData("ni", true)]
    [InlineData("ng", true)]
    [InlineData("li", true)]
    [InlineData("nli", false)]
    [InlineData("array", false)]
    [InlineData("narray", true)]
    [InlineData("dic", false)]
    public void An_optional_query(string name, bool optional) =>
        Assert.Equal(optional, ParameterRoles.IsOptionalQuery(Parameter(name).Type));

    [Theory(DisplayName = "an attribute that does not resolve, or is another one, makes a parameter neither the "
                          + "caller nor the token")]
    [InlineData("broken")]
    [InlineData("other")]
    public void An_unrelated_attribute_gives_no_role(string name) =>
        Assert.Equal(ParameterRole.Query, ParameterRoles.Of(Parameter(name), []));
}
