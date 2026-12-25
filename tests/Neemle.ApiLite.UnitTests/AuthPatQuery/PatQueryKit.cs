using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Neemle.ApiLite.Tests;

internal static class PatQueryKit
{
    internal const string Token = "tok-query-1";
    internal const string HeaderToken = "tok-header-1";

    internal static PatOptions On(string? header = null, string? prefix = null) =>
        new() { AllowQueryToken = true, HeaderName = header, Prefix = prefix };

    internal static DefaultHttpContext Query(string query)
    {
        var context = PatKit.Context();
        context.Request.QueryString = new QueryString(query);
        return context;
    }

    internal static DefaultHttpContext And(this DefaultHttpContext context, string header, params string[] values)
    {
        context.Request.Headers[header] = new StringValues(values);
        return context;
    }

    internal static async Task<(AuthResult Result, PatLookups Lookups)> Offer(HttpContext context, PatOptions options)
    {
        var lookups = PatLookups.Accepting();
        return (await PatKit.Present(PatKit.Provider(lookups, options), context), lookups);
    }
}
