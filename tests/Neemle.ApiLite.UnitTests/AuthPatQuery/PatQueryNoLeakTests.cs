using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using static Neemle.ApiLite.Tests.PatKit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class PatQueryNoLeakTests
{
    private const string McpBody = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}";
    private const string Marker = "marker-query-41d8";
    private const string Carried = "?access_token=" + Sentinel + "&trace=" + Marker;

    private static ChainHost Start(PatLookups lookups, PatQueryLogCapture logs) => ChainHost.Start(
        options =>
        {
            options.Auth.Rest.Use(Provider(lookups, PatQueryKit.On()));
            options.Auth.Mcp.Use(Provider(lookups, PatQueryKit.On()));
        },
        configureServices: services => services.AddLogging(logging =>
            logging.AddProvider(logs).SetMinimumLevel(LogLevel.Trace)));

    private static Action<HttpContext> Carrying(string query, string? token) => context =>
    {
        context.Request.QueryString = new QueryString(query);
        if (token is not null)
        {
            context.Request.Headers.Authorization = "Bearer " + token;
        }
    };

    private static async Task<ChainReply[]> Both(ChainHost host, string query, string? token = null) =>
    [
        await host.Send(ChainHost.ProtectedPath, prepare: Carrying(query, token)),
        await host.Send("/mcp", "POST", "application/json", McpBody, Carrying(query, token)),
    ];

    private static string Observed(ChainReply reply, PatQueryLogCapture logs)
    {
        var text = new StringBuilder(reply.Body).Append(reply.Challenge).Append(logs.NotFramework);
        foreach (var (name, value) in reply.Context.Response.Headers)
        {
            text.Append(name).Append(value);
        }

        foreach (var (key, value) in reply.Context.Items)
        {
            text.Append(key).Append(value);
        }

        return text.Append(Described(ChainStash.Read(reply.Context)?.Principal)).ToString();
    }

    private static string Described(AuthPrincipal? principal) => principal is null
        ? string.Empty
        : string.Join(
            '|', principal.Subject, principal.Scheme, principal.CredentialId,
            string.Join('|', principal.Scopes), string.Join('|', principal.Audiences),
            string.Join('|', principal.Claims.Select(c => c.Key + string.Join(',', c.Value))));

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

    private static PatLookups Lookups(string outcome) => outcome switch
    {
        "accepted" => PatLookups.Accepting(),
        "unknown" => PatLookups.Unknown(),
        "throwing" => PatLookups.Throwing(t => new InvalidOperationException("lookup of " + t)),
        _ => PatLookups.Faulting(t => new ArgumentException("lookup of " + t, new Exception(t))),
    };

    [Theory(DisplayName = "[SEC][UC-033] [APIL-159 AC3] with the query carrier on, a sentinel token and its query "
        + "string are in no principal, response, library logger line or HttpContext.Items entry, on REST and on MCP")]
    [InlineData("accepted")]
    [InlineData("unknown")]
    [InlineData("throwing")]
    [InlineData("faulting")]
    public async Task A_query_token_leaves_no_trace(string outcome)
    {
        var logs = new PatQueryLogCapture();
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
        var logs = new PatQueryLogCapture();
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
        var logs = new PatQueryLogCapture();
        var host = Start(PatLookups.Accepting(), logs);
        var factory = host.Services.GetRequiredService<ILoggerFactory>();

        factory.CreateLogger<PatAuthenticationProvider>().LogTrace("seen {Value}", Sentinel);
        factory.CreateLogger("Microsoft.AspNetCore.Probe").LogTrace("unseen {Value}", Marker);

        Assert.Contains(Sentinel, logs.NotFramework, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, logs.NotFramework, StringComparison.Ordinal);
    }
}
