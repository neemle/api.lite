using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Neemle.ApiLite.Tests;

internal static class PatLeakKit
{
    private const string McpBody = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}";

    internal static ChainHost Start(PatLookups lookups, PatLogCapture logs, PatOptions? options = null) =>
        ChainHost.Start(
            host =>
            {
                host.Auth.Rest.Use(PatKit.Provider(lookups, options));
                host.Auth.Mcp.Use(PatKit.Provider(lookups, options));
            },
            configureServices: services => services.AddLogging(logging =>
                logging.AddProvider(logs).SetMinimumLevel(LogLevel.Trace)));

    internal static async Task<ChainReply[]> Both(ChainHost host, Action<HttpContext> prepare) =>
    [
        await host.Send(ChainHost.ProtectedPath, prepare: prepare),
        await host.Send("/mcp", "POST", "application/json", McpBody, prepare),
    ];

    internal static PatLookups Lookups(string outcome) => outcome switch
    {
        "accepted" => PatLookups.Accepting(),
        "unknown" => PatLookups.Unknown(),
        "throwing" => PatLookups.Throwing(t => new InvalidOperationException("lookup of " + t)),
        _ => PatLookups.Faulting(t => new ArgumentException("lookup of " + t, new Exception(t))),
    };

    internal static string Observed(ChainReply reply, string logged)
    {
        var text = new StringBuilder(reply.Body).Append(reply.Challenge).Append(logged);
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

        foreach (var (name, value) in reply.Context.Response.Headers)
        {
            text.Append(name).Append(value);
        }

        return text.ToString();
    }
}
