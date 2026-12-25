using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;

namespace Neemle.ApiLite.Tests;

internal static class PatKit
{
    internal const string Subject = "pat-user-1";
    internal const string Sentinel = "sentinel-pat-9f3c71d2b5e8";

    internal static PatAuthenticationProvider Provider(PatLookups lookups, PatOptions? options = null) =>
        new(lookups.Ask, options);

    internal static PatAuthenticationProvider Pat(PatOptions? options = null) =>
        Provider(PatLookups.Accepting(), options);

    internal static string Declared(PatAuthenticationProvider provider)
    {
        var document = Document(Rest(provider), Operation("/a", Marker));
        Assert.Empty(OpenApiValidator.Validate(document).Errors);
        return Schemes(document);
    }

    internal static DefaultHttpContext Context(TimeProvider? time = null)
    {
        var services = new ServiceCollection().AddSingleton(time ?? TimeProvider.System).BuildServiceProvider();
        return new DefaultHttpContext { RequestServices = services };
    }

    internal static DefaultHttpContext And(this DefaultHttpContext context, string header, params string[] values)
    {
        context.Request.Headers[header] = new StringValues(values);
        return context;
    }

    internal static DefaultHttpContext Header(string name, params string[] values) => Context().And(name, values);

    internal static DefaultHttpContext Bearer(string token) => Header("Authorization", "Bearer " + token);

    internal static Task<AuthResult> Present(PatAuthenticationProvider provider, HttpContext context) =>
        provider.AuthenticateAsync(context, CancellationToken.None);

    internal static async Task<AuthResult> Bearing(PatLookups lookups, string token, PatOptions? options = null) =>
        await Present(Provider(lookups, options), Bearer(token));

    internal static Action<HttpContext> Authorize(string token) =>
        context => context.Request.Headers.Authorization = "Bearer " + token;
}
