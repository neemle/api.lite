using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Neemle.ApiLite;

internal static class ResponseHeaderSet
{
    internal static IEndpointRouteBuilder Surface(IEndpointRouteBuilder app, IDictionary<string, string> configured)
    {
        var headers = Snapshot(configured);
        if (headers.Length == 0) return app;
        var group = app.MapGroup("");
        ((IEndpointConventionBuilder)group).Finally(endpoint => Carry(endpoint, headers));
        return group;
    }

    internal static KeyValuePair<string, string>[] Snapshot(IDictionary<string, string> configured)
    {
        var headers = configured.ToArray();
        foreach (var (name, value) in headers)
        {
            if (name.Length == 0 || !name.All(AuthHeaderText.IsTokenChar)) throw Refused(name, "is not a header name");
            if (IsReserved(name)) throw Refused(name, "belongs to the answer itself and cannot be configured");
            if (!IsFieldValue(value))
                throw Refused(
                    name,
                    "has a value that cannot be sent: it is empty, starts or ends with a space or tab, or holds "
                    + "something other than tab and visible ASCII");
        }

        return headers;
    }

    private static bool IsReserved(string name) => name.ToLowerInvariant()
        is "content-type" or "content-length" or "content-encoding" or "transfer-encoding" or "trailer" or "te"
            or "connection" or "keep-alive" or "upgrade" or "www-authenticate" or "retry-after";

    private static bool IsFieldValue(string? value) =>
        value is { Length: > 0 } && value.Trim(' ', '\t').Length == value.Length
        && value.All(c => c == '\t' || (c >= ' ' && c <= '~'));

    private static InvalidOperationException Refused(string name, string why) =>
        new($"Neemle.ApiLite: the response header '{McpWire.J(name)}' {why}.");

    private static void Carry(EndpointBuilder endpoint, KeyValuePair<string, string>[] headers)
    {
        var next = endpoint.RequestDelegate!;
        endpoint.RequestDelegate = context =>
        {
            context.Response.OnStarting(() =>
            {
                if (context.Response.StatusCode is >= 200 and < 300)
                    foreach (var (name, value) in headers) context.Response.Headers[name] = value;
                return Task.CompletedTask;
            });
            return next(context);
        };
    }
}
