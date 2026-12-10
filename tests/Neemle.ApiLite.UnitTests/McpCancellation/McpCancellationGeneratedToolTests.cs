using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.GeneratedCancellationFixtures;
using static Neemle.ApiLite.Tests.McpToolFixture;

namespace Neemle.ApiLite.Tests;

// APIL-170 (APIL-74 B4g): a generated [McpTool] action takes the request's CancellationToken as a parameter. The token
// is a framework role: never an MCP argument, never in inputSchema. The generated host overrides the seven-parameter
// Dispatch of APIL-89 and gives the token to the per-tool wrapper; a host that wrote its own Dispatch keeps it.
// The abort-to-observed rows of AC1 are in McpCancellationGeneratedPinTests (the two rows APIL-89 left for this leaf).
[Trait("Layer", "Unit")]
[Collection(CancellationProbe.CollectionName)]
public sealed class McpCancellationGeneratedToolTests
{
    private const string Token = "System.Threading.CancellationToken";

    // ---- AC2: the token is not an argument ------------------------------------------------------------------------

    [Fact(DisplayName = "[SEC][UC-043] [APIL-170] the token parameter is not an MCP argument: tools/list is the one "
                        + "the same tools publish without it")]
    public async Task The_token_is_absent_from_the_published_schema()
    {
        CancellationProbe.Reset();
        var withToken = await ListAsync(HostOf(Build(Fixture(PlainHost))));
        var without = await ListAsync(HostOf(Build(Fixture(PlainHost, ToolsWithoutToken))));

        Assert.Equal(without, withToken);
        Assert.Contains("\"name\":\"thing.get\"", withToken, StringComparison.Ordinal);
        Assert.DoesNotContain("cancellation", withToken, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-170] a caller cannot supply the token: an argument named for the parameter "
                        + "is refused as unknown before the action is reached")]
    public async Task A_caller_cannot_supply_the_token_parameter()
    {
        CancellationProbe.Reset();
        var host = HostOf(Build(Fixture(PlainHost)));

        var answer = await CallAsync(
            host, "thing.get", """{"id":"x","cancellationToken":{"IsCancellationRequested":true}}""", ServicesOf(default));

        Assert.StartsWith("Unknown argument for tool 'thing.get'", Text(answer), StringComparison.Ordinal);
        Assert.Equal(0, CancellationProbe.ActionCalls);
    }

    [Fact(DisplayName = "[APIL-170] an action without a CancellationToken parameter is called as before")]
    public async Task An_action_without_a_token_is_unchanged()
    {
        CancellationProbe.Reset();
        var host = HostOf(Build(Fixture(PlainHost)));

        var answer = await CallAsync(host, "thing.plain", """{"id":"x"}""", ServicesOf(default));

        Assert.Equal("row:x", Text(answer));
        Assert.Equal(1, CancellationProbe.ActionCalls);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-170] the token parameter may stand first: the arguments bind around it")]
    public async Task The_token_may_be_the_first_parameter()
    {
        CancellationProbe.Reset();
        using var aborted = new CancellationTokenSource();
        var host = HostOf(Build(Fixture(PlainHost)));

        var answer = await CallAsync(host, "thing.lead", """{"id":"y"}""", ServicesOf(aborted.Token));

        Assert.Equal("row:y", Text(answer));
        Assert.Equal(aborted.Token, CancellationProbe.Seen);
    }

    // ---- AC3: a host that wrote its own Dispatch --------------------------------------------------------------------

    [Fact(DisplayName = "[APIL-170] T1 a host that overrides the six-parameter Dispatch still receives its calls: the "
                        + "generator emits no Dispatch of its own")]
    public async Task A_host_with_its_own_six_parameter_dispatch_keeps_it()
    {
        CancellationProbe.Reset();
        var built = Build(Fixture(SixParameterHost));
        using var aborted = new CancellationTokenSource();

        var answer = await CallAsync(HostOf(built), "thing.get", """{"id":"x"}""", ServicesOf(aborted.Token));

        Assert.Equal("row:x", Text(answer));
        Assert.Equal(1, CancellationProbe.SixParameterCalls);
        Assert.Equal(1, CancellationProbe.ActionCalls);
        Assert.False(CancellationProbe.Seen!.Value.CanBeCanceled);
        Assert.DoesNotContain("Dispatch(", built.Run.Text(RegistrationGenerator.McpHint), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-170] T2 a host that overrides the seven-parameter Dispatch compiles, is "
                        + "reached, and passes the request token to the tool")]
    public async Task A_host_with_its_own_seven_parameter_dispatch_keeps_it()
    {
        CancellationProbe.Reset();
        var built = Build(Fixture(SevenParameterHost));
        using var aborted = new CancellationTokenSource();

        var answer = await CallAsync(HostOf(built), "thing.get", """{"id":"x"}""", ServicesOf(aborted.Token));

        Assert.Equal("row:x", Text(answer));
        Assert.Equal(1, CancellationProbe.SevenParameterCalls);
        Assert.Equal(aborted.Token, CancellationProbe.Seen);
        Assert.DoesNotContain("Dispatch(", built.Run.Text(RegistrationGenerator.McpHint), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-170] T3 an unrelated overload named Dispatch does not stop the generator: "
                        + "the generated override is emitted and the action receives the aborted request's token")]
    public async Task An_unrelated_dispatch_overload_does_not_suppress_the_generated_override()
    {
        CancellationProbe.Reset();
        var built = Build(Fixture(UnrelatedOverloadHost));

        Assert.Contains("Dispatch(", built.Run.Text(RegistrationGenerator.McpHint), StringComparison.Ordinal);
        await AbortedWaitIsObservedAsync(HostOf(built));
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-170] T4 a plain host gets the generated seven-parameter override, and its "
                        + "action receives the aborted request's token")]
    public async Task A_plain_host_gets_the_generated_override()
    {
        CancellationProbe.Reset();
        var built = Build(Fixture(PlainHost));

        Assert.Contains("Dispatch(", built.Run.Text(RegistrationGenerator.McpHint), StringComparison.Ordinal);
        await AbortedWaitIsObservedAsync(HostOf(built));
    }

    // ---- AC4: the emitted text ---------------------------------------------------------------------------------------

    [Fact(DisplayName = "[APIL-170] every arm of the token-carrying GeneratedToolWithToken differs from the old arm only "
                        + "by the token argument; the six-argument GeneratedTool forwards with no token")]
    public void The_arms_differ_from_the_old_ones_only_by_the_token()
    {
        var text = Compact(GeneratedText(Build(Fixture(PlainHost))));

        foreach (var (tool, method) in new[]
                 {
                     ("thing.wait", "ThingWaitTool"), ("thing.get", "ThingGetTool"), ("thing.lead", "ThingLeadTool"),
                     ("thing.plain", "ThingPlainTool"),
                 })
        {
            Assert.Contains($"\"{tool}\"=>{method}(__sp,__pat,__id,__uid,__a,__ct)", text, StringComparison.Ordinal);
            Assert.DoesNotContain($"\"{tool}\"=>{method}(__sp,__pat,__id,__uid,__a)", text, StringComparison.Ordinal);
        }

        Assert.Contains(
            "GeneratedTool(string__name,global::System.IServiceProvider__sp,", text, StringComparison.Ordinal);
        Assert.Contains(
            "=>GeneratedToolWithToken(__name,__sp,__pat,__id,__uid,__a,global::System.Threading.CancellationToken.None);",
            text, StringComparison.Ordinal);
        Assert.Matches(
            new Regex(@"GeneratedToolWithToken\(string__name,[^)]*JsonElement__a,global::System\.Threading\.CancellationToken__ct\)=>"
                      + @"__nameswitch"),
            text);
    }

    [Fact(DisplayName = "[APIL-170] every wrapper takes the token last, and passes it to the action only where the action "
                        + "declares it, at the parameter's own position")]
    public void The_wrapper_takes_the_token_and_passes_it_where_declared()
    {
        var text = Compact(GeneratedText(Build(Fixture(PlainHost))));

        foreach (var method in new[] { "ThingWaitTool", "ThingGetTool", "ThingLeadTool", "ThingPlainTool" })
            Assert.Matches(
                new Regex(method + @"\(global::System\.IServiceProvider__sp,[^)]*JsonElement__a,"
                          + @"global::System\.Threading\.CancellationToken__ct\)"),
                text);
        Assert.Matches(new Regex(@"\.Wait\(__ct\)"), text);
        Assert.Matches(new Regex(@"\.Get\([^;]*,__ct\)"), text);
        Assert.Matches(new Regex(@"\.Lead\(__ct,"), text);
        Assert.DoesNotMatch(new Regex(@"\.Plain\([^)]*__ct"), text);
    }

    [Fact(DisplayName = "[APIL-170] the generated host overrides the seven-parameter Dispatch and gives the token to "
                        + "the token-carrying method, and overrides no six-parameter one")]
    public void The_generated_host_overrides_the_seven_parameter_dispatch()
    {
        var text = Compact(Build(Fixture(PlainHost)).Run.Text(RegistrationGenerator.McpHint));

        Assert.Contains(
            "protectedoverrideglobal::System.Threading.Tasks.Task<string>?Dispatch(stringname,"
            + "global::System.IServiceProviderservices,global::Neemle.ApiLite.McpCallercaller,stringid,"
            + "global::System.GuiduserId,global::System.Text.Json.JsonElementarguments,"
            + "global::System.Threading.CancellationTokencancellationToken)"
            + "=>GeneratedToolWithToken(name,services,caller,id,userId,arguments,cancellationToken);",
            text, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(text, "Dispatch\\("));
    }

    // ---- the refusals that stay -----------------------------------------------------------------------------------------

    [Fact(DisplayName = "[APIL-170] a second CancellationToken parameter is refused: the wrapper holds one token")]
    public void A_second_token_parameter_is_refused()
    {
        var refused = Assert.Single(Run(NoModel(Source(
            Named(), parameters: $"Guid id, {Token} first, {Token} second", body: "=> throw new NotImplementedException();"))));

        Assert.Equal("APILITE007", refused.Id);
        Assert.Contains("more than one CancellationToken parameter", refused.GetMessage(), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[APIL-170] a token parameter that is not the plain request token keeps the existing refusal")]
    [InlineData("ref " + Token + " token", "neither an argument this wrapper can bind")]
    [InlineData("[Neemle.ApiLite.CurrentUser] " + Token + " token", "[CurrentUser] parameter 'token'")]
    public void An_unsupported_token_shape_keeps_its_refusal(string parameter, string sentence)
    {
        var refused = Assert.Single(Run(NoModel(Source(Named(), parameters: parameter))));

        Assert.Equal("APILITE007", refused.Id);
        Assert.Contains(sentence, refused.GetMessage(), StringComparison.Ordinal);
    }

    // ---- REST: the same role on the surface that shares the action ----------------------------------------------

    private const string Rest = Header + PlainHost + """

        [ApiController("things")]
        public sealed class ThingsController
        {
            [McpTool("thing.get", Description = "read", Mask = "Thing unavailable", View = typeof(RowView))]
            [Get("{id}")]
            public Task<Outcome<Row>> Get(string id, CancellationToken cancellationToken) =>
                Task.FromResult(Outcome<Row>.Ok(new Row(id)));
        }
        """;

    [Fact(DisplayName = "[APIL-170] an action published over REST and MCP: REST hands it the request's RequestAborted, "
                        + "the OpenAPI document lists no parameter for it, and nothing is refused")]
    public void A_dual_surface_action_with_a_token_builds()
    {
        var built = Build(Rest);
        var all = GeneratedText(built);

        Assert.Contains("ctx.RequestAborted", all, StringComparison.Ordinal);
        Assert.DoesNotContain("cancellationToken", built.Run.Text("ApiLite.OpenApi.g.cs"), StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "[APIL-170] an [ApiParam] on the token parameter is inert (APILITE011): no surface publishes it")]
    public void A_described_token_parameter_is_inert()
    {
        var source = Rest.Replace(
            "CancellationToken cancellationToken", "[ApiParam(\"stop\")] CancellationToken cancellationToken",
            StringComparison.Ordinal);

        var run = Generate(source);

        var inert = Assert.Single(run.Diagnostics, d => d.Id == "APILITE011");
        Assert.Contains("CancellationToken parameter", inert.GetMessage(), StringComparison.Ordinal);
    }
}
