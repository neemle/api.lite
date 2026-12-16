using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiMergedPathTests;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class AuthOpenApiComposedPathTests
{
    private const string Get = """
        "/a":{"get":{}}
        """;

    private static string Composed(Action register)
    {
        var document = "";
        Isolated(() =>
        {
            register();
            var modules = ApiLiteRegistry.Modules;
            document = OpenApiDocument.Compose(
                new OpenApiInfo("t", "1"),
                OpenApiDocument.Merge([.. modules.Select(m => m.OpenApiPaths)]),
                OpenApiDocument.Merge([.. modules.Select(m => m.OpenApiSchemas)]),
                []);
        });
        return document;
    }

    private static void JoinedAsWritten(params string[] fragments) => Assert.Equal(
        string.Join(",", fragments.Where(f => f.Length > 0)), OpenApiDocument.Merge(fragments));

    [Theory(DisplayName = "[UC-030] [APIL-131 AC8] a composed document holds each path key once and every operation "
                          + "of both assemblies")]
    [InlineData("", "items", "Post", "/items", "/items=get:First_Run,post:Second_Run")]
    [InlineData("things", "{id:guid}", "Delete", "{id}", "/api/v1/things/{id}=get:First_Run,delete:Second_Run")]
    [InlineData(
        "things", "{id:int}", "Get", "{id:alpha}",
        "/api/v1/things/{id}=get:First_Run|/api/v1/things/{id}#2=get:Second_Run")]
    [InlineData("", "items", "Get", "items", "/items=get:First_Run|/items#2=get:Second_Run")]
    public void A_composed_document_keeps_every_operation(
        string prefix, string first, string verb, string second, string expected)
    {
        var document = Composed(() =>
        {
            Register("First", prefix, "Get", first);
            Register("Second", prefix, verb, second);
        });

        Assert.Equal(expected, string.Join("|", Operations(document).Select(p => p.Key + "=" + p.Operations)));
        Assert.Empty(OpenApiValidator.Validate(document).Findings);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC8] merging joins the items of a path that two fragments hold, across an "
                        + "empty fragment")]
    public void Merge_joins_the_items_of_one_path() => Assert.Equal(
        """
        "/a":{"get":{},"post":{}}
        """,
        OpenApiDocument.Merge([Get, "", """
            "/a":{"post":{}}
            """]));

    [Fact(DisplayName = "[UC-030] [APIL-131 AC8] merging an already merged fragment takes the next free key")]
    public void A_merged_fragment_can_be_merged_again() => Assert.Equal(
        """
        "/a":{"get":{}},"/a#2":{"get":{}},"/a#3":{"get":{}}
        """,
        OpenApiDocument.Merge([OpenApiDocument.Merge([Get, Get]), Get]));

    [Fact(DisplayName = "[UC-030] [APIL-131 AC8] fragments with no path written twice are joined byte for byte")]
    public void No_repeated_path_changes_nothing() => JoinedAsWritten(
        """
        "\/a" : {"get" : {}} ,  "/b":{ }
        """,
        """
           "\/c":{"post":{ }}
        """);

    [Fact(DisplayName = "[UC-030] [APIL-131 AC8] a member that two fragments both hold and that is no path is joined "
                        + "byte for byte")]
    public void A_repeated_schema_changes_nothing() => JoinedAsWritten(
        """
        "Thing" : {"type":"object"}
        """,
        """
        "Thing" : {"type":"string"}
        """);

    [Fact(DisplayName = "[UC-030] [APIL-131 AC8] a member that is no path and is stated twice with one value is "
                        + "written once, and another value of its name is kept")]
    public void A_repeated_value_is_written_once() => Assert.Equal(
        """
        "Thing":{"type":"object"},"Thing":{"type":"string"},"Other":{}
        """,
        OpenApiDocument.Merge(["""
            "Thing":{"type":"object"},"Thing":{"type":"string"}
            """, """
            "Thing":{"type":"object"},"Other":{}
            """]));

    [Fact(DisplayName = "[UC-030] [APIL-131 AC8] merging many repeated paths allocates in proportion to the text")]
    public void A_large_merge_stays_small()
    {
        var get = string.Join(",", Enumerable.Range(0, 5000).Select(i => "\"/p" + i + "\":{\"get\":{}}"));
        var post = get.Replace("get", "post", StringComparison.Ordinal);
        var before = GC.GetAllocatedBytesForCurrentThread();

        var merged = OpenApiDocument.Merge([get, post]);

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.EndsWith("\"/p4999\":{\"get\":{},\"post\":{}}", merged, StringComparison.Ordinal);
        Assert.InRange(allocated, 0, 100_000_000);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC8] a single fragment is returned as given")]
    public void One_fragment_is_not_read() => JoinedAsWritten("", Get + "," + Get, "");

    [Theory(DisplayName = "[UC-030] [APIL-131 AC8] fragments that cannot be decoded are joined as given")]
    [InlineData("a", "b")]
    [InlineData("""
                "/a":{}
                """, """
                "/a\ud800":{}
                """)]
    [InlineData("""
                "/a":{"get":{}}
                """, """
                "/a":{"\ud800":{}}
                """)]
    public void What_cannot_be_decoded_is_only_joined(string first, string second) => JoinedAsWritten(first, second);
}
