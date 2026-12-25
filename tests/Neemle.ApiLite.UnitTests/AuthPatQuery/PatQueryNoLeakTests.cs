using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using static Neemle.ApiLite.Tests.PatKit;
using static Neemle.ApiLite.Tests.PatLeakKit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class PatQueryNoLeakTests
{
    private const string Marker = "marker-query-41d8";
    private const string Carried = "?access_token=" + Sentinel + "&trace=" + Marker;

    private static ChainHost Start(PatLookups lookups, PatLogCapture logs) =>
        PatLeakKit.Start(lookups, logs, PatQueryKit.On());

    private static Action<HttpContext> Carrying(string query, string? token) => context =>
    {
        context.Request.QueryString = new QueryString(query);
        if (token is not null)
        {
            Authorize(token)(context);
        }
    };

    private static Task<ChainReply[]> Both(ChainHost host, string query, string? token = null) =>
        PatLeakKit.Both(host, Carrying(query, token));

    private static string Observed(ChainReply reply, PatLogCapture logs) =>
        PatLeakKit.Observed(reply, logs.NotFramework);

    private static void Silent(string observed)
    {
        Assert.DoesNotContain(Sentinel, observed, StringComparison.Ordinal);
        Assert.DoesNotContain("access_token=", observed, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Marker, observed, StringComparison.Ordinal);
    }

    private static string RefusedQuery(string refusal) => refusal switch
    {
        "repeated" => Carried + "&access_token=" + Sentinel,
        "bad-character" => "?access_token=" + Sentinel + "%20x&trace=" + Marker,
        "too-long" => "?access_token=" + Sentinel + new string('a', 300) + "&trace=" + Marker,
        _ => Carried,
    };

    [Theory(DisplayName = "[SEC][UC-033] [APIL-159 AC3] with the query carrier on, a sentinel token and its query "
        + "string are in no principal, response, library logger line or HttpContext.Items entry, on REST and on MCP")]
    [InlineData("accepted")]
    [InlineData("unknown")]
    [InlineData("throwing")]
    [InlineData("faulting")]
    public async Task A_query_token_leaves_no_trace(string outcome)
    {
        var logs = new PatLogCapture();
        var lookups = Lookups(outcome);

        var replies = await Both(Start(lookups, logs), Carried);

        Assert.All(replies, reply => Silent(Observed(reply, logs)));
        Assert.Equal([Sentinel, Sentinel], lookups.Tokens);
    }

    [Theory(DisplayName = "[SEC][UC-033] [APIL-159 AC3] a query token the provider refuses (two carriers, a repeated "
        + "parameter, a bad character, too long) is never looked up and leaves no trace")]
    [InlineData("two-carriers")]
    [InlineData("repeated")]
    [InlineData("bad-character")]
    [InlineData("too-long")]
    public async Task A_refused_query_token_leaves_no_trace(string refusal)
    {
        var logs = new PatLogCapture();
        var lookups = PatLookups.Accepting();
        var header = refusal == "two-carriers" ? Sentinel : null;

        var replies = await Both(Start(lookups, logs), RefusedQuery(refusal), header);

        Assert.All(replies, reply => Assert.Equal(401, reply.Status));
        Assert.All(replies, reply => Silent(Observed(reply, logs)));
        Assert.Equal(0, lookups.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-033] [APIL-159 AC3] no outcome of a query token prints it or the query: the "
        + "result's ToString, and no exception leaves the provider")]
    public async Task No_result_prints_the_query()
    {
        var outcomes = new List<AuthResult>();
        foreach (var lookups in new[] { "accepted", "unknown", "throwing", "faulting" }.Select(Lookups))
        {
            var provider = Provider(lookups, PatQueryKit.On());
            outcomes.Add(await Present(provider, PatQueryKit.Query(Carried)));
        }

        Assert.All(outcomes, result => Silent(result.ToString()!));
        Assert.Equal(
            [AuthResultKind.Authenticated, AuthResultKind.Failed, AuthResultKind.Failed, AuthResultKind.Failed],
            outcomes.Select(result => result.Kind));
    }

    [Fact(DisplayName = "[SEC][UC-033] [APIL-159 AC3] the capture sees a line written in the provider's category "
        + "and leaves out the framework's")]
    public void The_capture_sees_the_library_category()
    {
        var logs = new PatLogCapture();
        var host = Start(PatLookups.Accepting(), logs);
        var factory = host.Services.GetRequiredService<ILoggerFactory>();

        factory.CreateLogger<PatAuthenticationProvider>().LogTrace("seen {Value}", Sentinel);
        factory.CreateLogger("Microsoft.AspNetCore.Probe").LogTrace("unseen {Value}", Marker);

        Assert.Contains(Sentinel, logs.NotFramework, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, logs.NotFramework, StringComparison.Ordinal);
    }
}
