using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.PatKit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class PatNoLeakTests
{
    private const string McpBody = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}";

    private static ChainHost Start(PatLookups lookups, PatLogCapture logs) => ChainHost.Start(
        options =>
        {
            options.Auth.Rest.Use(PatKit.Provider(lookups));
            options.Auth.Mcp.Use(PatKit.Provider(lookups));
        },
        configureServices: services => services.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(logs));

    private static string Observed(ChainReply reply, PatLogCapture logs)
    {
        var text = new StringBuilder(reply.Body).Append(reply.Challenge).Append(logs.All);
        foreach (var (key, value) in reply.Context.Items)
        {
            text.Append(key).Append(value);
        }

        var principal = ChainStash.Read(reply.Context)?.Principal;
        if (principal is not null)
        {
            text.Append(principal.Subject).Append(principal.Scheme).Append(principal.CredentialId);
            text.AppendJoin('|', principal.Scopes).AppendJoin('|', principal.Audiences);
            text.AppendJoin('|', principal.Claims.Select(c => c.Key + string.Join(',', c.Value)));
        }

        return text.ToString();
    }

    private static async Task<ChainReply[]> Both(ChainHost host, string token) =>
    [
        await host.Send(ChainHost.ProtectedPath, prepare: Authorize(token)),
        await host.Send("/mcp", "POST", "application/json", McpBody, Authorize(token)),
    ];

    [Theory(DisplayName = "[SEC][UC-033] [APIL-135 AC2] a sentinel token never appears in the principal, the "
        + "response, the logger output or HttpContext.Items, accepted or refused, on REST and on MCP")]
    [InlineData("accepted")]
    [InlineData("unknown")]
    [InlineData("throwing")]
    [InlineData("faulting")]
    public async Task A_sentinel_token_leaves_no_trace(string outcome)
    {
        var logs = new PatLogCapture();
        var lookups = outcome switch
        {
            "accepted" => PatLookups.Accepting(),
            "unknown" => PatLookups.Unknown(),
            "throwing" => PatLookups.Throwing(t => new InvalidOperationException("lookup of " + t)),
            _ => PatLookups.Faulting(t => new ArgumentException("lookup of " + t, new Exception(t))),
        };

        var replies = await Both(Start(lookups, logs), Sentinel);

        Assert.All(replies, reply => Assert.DoesNotContain(Sentinel, Observed(reply, logs), StringComparison.Ordinal));
        Assert.Equal(2, lookups.Calls);
        Assert.Equal([Sentinel, Sentinel], lookups.Tokens);
    }

    [Fact(DisplayName = "[SEC][UC-033] [APIL-135 AC2] a sentinel the bounds refuse (a bad character, too long) is "
        + "never looked up and leaves no trace")]
    public async Task A_refused_sentinel_leaves_no_trace()
    {
        var logs = new PatLogCapture();
        var lookups = PatLookups.Accepting();
        var host = Start(lookups, logs);

        var replies = (await Both(host, Sentinel + " é")).Concat(await Both(host, Sentinel + new string('a', 300)));

        Assert.All(replies, reply => Assert.Equal(401, reply.Status));
        Assert.All(replies, reply => Assert.DoesNotContain(Sentinel, Observed(reply, logs), StringComparison.Ordinal));
        Assert.Equal(0, lookups.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-033] [APIL-135 AC2] no outcome of the provider prints the sentinel: the result's "
        + "ToString, and no exception leaves the provider")]
    public async Task No_result_prints_the_token()
    {
        var outcomes = new[]
        {
            await Bearing(PatLookups.Accepting(), Sentinel),
            await Bearing(PatLookups.Unknown(), Sentinel),
            await Bearing(PatLookups.Throwing(t => new Exception(t)), Sentinel),
            await Bearing(PatLookups.Accepting(), Sentinel + " "),
        };

        Assert.All(outcomes, result => Assert.DoesNotContain(Sentinel, result.ToString(), StringComparison.Ordinal));
        Assert.Equal(
            [AuthResultKind.Authenticated, AuthResultKind.Failed, AuthResultKind.Failed, AuthResultKind.Failed],
            outcomes.Select(result => result.Kind));
    }
}
