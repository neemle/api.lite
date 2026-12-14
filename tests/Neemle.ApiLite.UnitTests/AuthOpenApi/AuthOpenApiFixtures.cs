using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

internal static class AuthOpenApiFixtures
{
    internal const string Alias = "[{\"bearer\":[]}]";
    internal const string Marker = "[{\"@apilite.rest\":[]}]";

    internal static AuthOpenApiProvider Bearer(string name) => new(name, OpenApiSecuritySchemeObject.Http("bearer"));

    internal static AuthOpenApiProvider Key(string name) =>
        new(name, OpenApiSecuritySchemeObject.ApiKey(AuthParameterLocation.Header, "X-Key"));

    internal static AuthOpenApiProvider Code(string name) => new(name, OpenApiSecuritySchemeObject.OAuth2(
    [
        new OAuthFlow(
            OAuthFlowKind.ClientCredentials, null, "http://keycloak:8080/token",
            new Dictionary<string, string> { ["things:read"] = "Read things" }),
    ]));

    internal static string Operation(string path, string? security, string verb = "get", string extra = "") =>
        "\"" + path + "\":{\"" + verb + "\":{" + extra + (security is null ? "" : "\"security\":" + security + ",")
        + "\"responses\":{\"200\":{\"description\":\"OK\"}}}}";

    internal static ApiLiteModule Paths(string paths, params ApiLiteRequirement[] needs) =>
        new("AuthOpenApi", _ => { }, paths, "", needs);

    internal static ApiLiteOptions Rest(params IAuthenticationProvider[] providers)
    {
        var options = new ApiLiteOptions();
        foreach (var provider in providers) options.Auth.Rest.Use(provider);
        return options;
    }

    internal static string Document(ApiLiteOptions options, string paths) =>
        ApiLiteExtensions.OpenApiDocument(options, [Paths(paths)]);

    internal static string Schemes(string document)
    {
        using var parsed = JsonDocument.Parse(document);
        return parsed.RootElement.GetProperty("components").GetProperty("securitySchemes").GetRawText();
    }

    internal static async Task<string> Served(Routes routes)
    {
        var endpoint = routes.DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == "/openapi.json");
        var context = new DefaultHttpContext { RequestServices = routes.ServiceProvider };
        context.Response.Body = new MemoryStream();
        await endpoint.RequestDelegate!(context);
        return Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());
    }
}
