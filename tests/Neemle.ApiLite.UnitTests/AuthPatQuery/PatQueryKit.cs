using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class PatQueryKit
{
    internal const string Token = "tok-query-1";
    internal const string HeaderToken = "tok-header-1";
    internal const string Plain = "?access_token=" + Token;

    internal static PatOptions On(string? header = null, string? prefix = null) =>
        new() { AllowQueryToken = true, HeaderName = header, Prefix = prefix };

    internal static DefaultHttpContext Query(string query)
    {
        var context = PatKit.Context();
        context.Request.QueryString = new QueryString(query);
        return context;
    }

    internal static async Task<(AuthResult Result, PatLookups Lookups)> Offer(HttpContext context, PatOptions options)
    {
        var lookups = PatLookups.Accepting();
        return (await PatKit.Present(PatKit.Provider(lookups, options), context), lookups);
    }

    internal static void Accepted((AuthResult Result, PatLookups Lookups) offer, string token)
    {
        Assert.Equal(AuthResultKind.Authenticated, offer.Result.Kind);
        Assert.Equal([token], offer.Lookups.Tokens);
    }

    internal static void Unread((AuthResult Result, PatLookups Lookups) offer, AuthResultKind kind)
    {
        Assert.Equal(kind, offer.Result.Kind);
        Assert.Equal(0, offer.Lookups.Calls);
    }
}
