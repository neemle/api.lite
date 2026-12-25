namespace Neemle.ApiLite;

internal static class RestSecurityJson
{
    internal static string SchemesMember(IReadOnlyList<IAuthenticationProvider> providers)
    {
        if (providers.Count == 0) return "";
        var schemes = providers.Select(p => (p.Name, (string?)Scheme(p.Descriptor.SecurityScheme)));
        return "\"securitySchemes\":" + Object([.. schemes]) + ",";
    }

    internal static string Alternatives(
        IReadOnlyList<IAuthenticationProvider> providers, IReadOnlyList<string> scopes) =>
        Requirements(providers.Select(p => (p.Name, Listed(p.Descriptor.Kind, scopes))));

    internal static string Requirements(IEnumerable<(string Name, string Scopes)> alternatives) =>
        "[" + string.Join(",", alternatives.Select(a => Object([(a.Name, a.Scopes)]))) + "]";

    private static string Listed(AuthSchemeKind kind, IReadOnlyList<string> scopes) =>
        kind is AuthSchemeKind.OAuth2 or AuthSchemeKind.OpenIdConnect
            ? "[" + string.Join(",", scopes.Select(Text)) + "]"
            : "[]";

    internal static string Scheme(OpenApiSecuritySchemeObject scheme) => scheme.Kind switch
    {
        AuthSchemeKind.Http => Http(scheme),
        AuthSchemeKind.ApiKey => ApiKey(scheme),
        AuthSchemeKind.OAuth2 => OAuth2(scheme),
        _ => Object([("type", Text("openIdConnect")), ("openIdConnectUrl", Optional(scheme.OpenIdConnectUrl))]),
    };

    private static string Http(OpenApiSecuritySchemeObject scheme) => Object(
    [
        ("type", Text("http")),
        ("scheme", Optional(scheme.Scheme)),
        ("bearerFormat", Optional(scheme.BearerFormat)),
    ]);

    private static string ApiKey(OpenApiSecuritySchemeObject scheme) => Object(
    [
        ("type", Text("apiKey")),
        ("name", Optional(scheme.ParameterName)),
        ("in", Text(Camel(scheme.Location.ToString()!))),
    ]);

    private static string OAuth2(OpenApiSecuritySchemeObject scheme)
    {
        var flows = scheme.Flows.Select(f => (Camel(f.Kind.ToString()), (string?)Flow(f)));
        return Object([("type", Text("oauth2")), ("flows", Object([.. flows]))]);
    }

    private static string Flow(OAuthFlow flow)
    {
        var scopes = flow.Scopes.Select(s => (s.Key, (string?)Text(s.Value)));
        return Object(
        [
            ("authorizationUrl", Optional(flow.AuthorizationUrl)),
            ("tokenUrl", Optional(flow.TokenUrl)),
            ("refreshUrl", Optional(flow.RefreshUrl)),
            ("scopes", Object([.. scopes])),
        ]);
    }

    private static string Object(IReadOnlyList<(string Name, string? Value)> members)
    {
        var written = members.Where(m => m.Value is not null).Select(m => Text(m.Name) + ":" + m.Value);
        return "{" + string.Join(",", written) + "}";
    }

    private static string? Optional(string? value) => value is null ? null : Text(value);

    private static string Text(string value) => "\"" + McpWire.J(value) + "\"";

    private static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];
}
