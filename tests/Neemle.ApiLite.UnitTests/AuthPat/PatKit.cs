using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

namespace Neemle.ApiLite.Tests;

internal static class PatKit
{
    internal const string Subject = "pat-user-1";
    internal const string Sentinel = "sentinel-pat-9f3c71d2b5e8";

    internal static PatAuthenticationProvider Provider(PatLookups lookups, PatOptions? options = null) =>
        new(lookups.Ask, options);

    internal static DefaultHttpContext Context(TimeProvider? time = null)
    {
        var services = new ServiceCollection().AddSingleton(time ?? TimeProvider.System).BuildServiceProvider();
        return new DefaultHttpContext { RequestServices = services };
    }

    internal static DefaultHttpContext Header(string name, params string[] values)
    {
        var context = Context();
        context.Request.Headers[name] = new StringValues(values);
        return context;
    }

    internal static DefaultHttpContext Bearer(string token) => Header("Authorization", "Bearer " + token);

    internal static Task<AuthResult> Present(PatAuthenticationProvider provider, HttpContext context) =>
        provider.AuthenticateAsync(context, CancellationToken.None);

    internal static async Task<AuthResult> Bearing(PatLookups lookups, string token, PatOptions? options = null) =>
        await Present(Provider(lookups, options), Bearer(token));

    internal static Action<HttpContext> Authorize(string token) =>
        context => context.Request.Headers.Authorization = "Bearer " + token;
}
