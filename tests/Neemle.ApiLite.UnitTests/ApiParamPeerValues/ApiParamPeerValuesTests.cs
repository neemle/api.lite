using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-221: [ApiParam] Values naming a constant another source generator writes. No generator sees that constant, so
// every reader of the attribute is given a value it cannot read: no generator throws, and the build refuses it.
[Trait("Layer", "Unit")]
public sealed class ApiParamPeerValuesTests
{
    private const string Peer = """
        namespace Wire { public static class PeerTexts { public const string A = "a"; } }
        """;

    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Wire
        {
            public sealed record Row(int A);
            public static class RowView { public static string Render(Row row) => ""; }
            /*types*/
            /*controller*/
            public sealed class Things
            {
                /*verb*/
                public Task<Outcome<Row>> Read(/*parameters*/) => throw new NotImplementedException();
            }
            /*host*/
        }
        """;

    private const string Rest = "[ApiController]";
    private const string Get = "[Get(\"x\")]";
    private const string Post = "[Post(\"x\")]";
    private const string Tool = "[McpTool(\"thing.read\", Description = \"d\", Mask = \"m\", View = typeof(RowView))]";
    private const string Host = "[McpToolHost] public partial class Host : McpHost;";
    private const string Named = "[ApiParam(\"k\", Values = new[] { PeerTexts.A })] string kind";
    private const string Unseen = "another source generator";

    private const string Tagged =
        "public sealed record Put([property: ApiParam(\"t\", Values = new[] { PeerTexts.A })] string Tag);";

    private const string Twinned = "public sealed record Put("
        + "[property: OneOf(\"a\"), ApiParam(\"t\", Values = new[] { PeerTexts.A })] string Tag);";

    private const string Card = "public sealed class Card "
        + "{ [ApiParam(\"t\", Values = new[] { PeerTexts.A })] public string Tag { get; set; } = \"\"; }";

    // A tool with no route verb is told what a literal is told there.
    public static TheoryData<string, string, string, string, string> Parameters => new()
    {
        { Rest, Get, Named, "APILITE012", Unseen },
        { Rest, Get, "[ApiParam(\"k\", Values = new[] { \"b\", PeerTexts.A })] string kind", "APILITE012", Unseen },
        { Rest, Get, "[ApiParam(\"k\", Values = [PeerTexts.A])] string kind", "APILITE012", Unseen },
        { Rest, Get + " " + Tool, Named, "APILITE012", Unseen },
        { Rest, Tool, Named, "APILITE012", "verified by nothing" },
        { "", Tool, Named, "APILITE011", "carries no [ApiController]" },
    };

    public static TheoryData<string, string, string, string, string> Members => new()
    {
        { Tagged, Rest, Post, "Put put", "Wire.Put.Tag" },
        { Twinned, Rest, Post, "Put put", "Wire.Put.Tag" },
        { Tagged, "", Tool, "Put put", "Wire.Put.Tag" },
        { Card, "", "", "", "Wire.Card.Tag" },
    };

    [Theory(DisplayName = "[APIL-221] Values naming a peer generator's constant on a parameter refuses the build")]
    [MemberData(nameof(Parameters))]
    public void A_parameter_is_refused(string controller, string verb, string parameter, string id, string reason)
    {
        var refusal = Refusal("", controller, verb, parameter);

        Assert.Equal(id, refusal.Id);
        Assert.Contains("'kind'", refusal.GetMessage(), StringComparison.Ordinal);
        Assert.Contains(reason, refusal.GetMessage(), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[APIL-221] Values naming a peer generator's constant on a body member is APILITE069")]
    [MemberData(nameof(Members))]
    public void A_member_is_refused(string types, string controller, string verb, string parameters, string member)
    {
        var refusal = Refusal(types, controller, verb, parameters);

        Assert.Equal("APILITE069", refusal.Id);
        Assert.Contains("'" + member + "'", refusal.GetMessage(), StringComparison.Ordinal);
        Assert.Contains(Unseen, refusal.GetMessage(), StringComparison.Ordinal);
        Assert.NotEqual(Location.None, refusal.Location);
    }

    // The one error every generator together reports, with none of them throwing and the output compiling.
    private static Diagnostic Refusal(string types, string controller, string verb, string parameters)
    {
        var source = Source.Replace("/*types*/", types).Replace("/*controller*/", controller)
            .Replace("/*verb*/", verb).Replace("/*parameters*/", parameters)
            .Replace("/*host*/", verb.Contains("McpTool", StringComparison.Ordinal) ? Host : "");
        var compilation = GeneratorCompileHarness.Compile("PeerValues", source, McpGoldenReferences.All());

        var outcome = GeneratorCompileHarness.Run(
            compilation, new ApiGenerator(), new OpenApiGenerator(), new McpToolGenerator(), new ValidationGenerator(),
            new JsonCodecGenerator(), new SeenMembersGenerator(), new PeerTestDoubles.TextGenerator(Peer));

        Assert.All(outcome.Result.Results, x => Assert.Null(x.Exception));
        Assert.Empty(outcome.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return Assert.Single(outcome.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }
}
