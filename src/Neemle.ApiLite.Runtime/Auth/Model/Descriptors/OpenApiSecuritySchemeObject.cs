namespace Neemle.ApiLite;

public sealed class OpenApiSecuritySchemeObject
{
    private OpenApiSecuritySchemeObject(AuthSchemeKind kind)
    {
        Kind = kind;
    }

    public AuthSchemeKind Kind { get; }

    public string? Scheme { get; private init; }

    public string? BearerFormat { get; private init; }

    public AuthParameterLocation? Location { get; private init; }

    public string? ParameterName { get; private init; }

    public IReadOnlyList<OAuthFlow> Flows { get; private init; } = Array.AsReadOnly(Array.Empty<OAuthFlow>());

    public string? OpenIdConnectUrl { get; private init; }

    public static OpenApiSecuritySchemeObject Http(string scheme, string? bearerFormat = null)
    {
        if (bearerFormat is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(bearerFormat);
        }

        return new OpenApiSecuritySchemeObject(AuthSchemeKind.Http)
        {
            Scheme = AuthHeaderText.Token(scheme, nameof(scheme)),
            BearerFormat = bearerFormat,
        };
    }

    public static OpenApiSecuritySchemeObject ApiKey(AuthParameterLocation location, string parameterName)
    {
        if (!Enum.IsDefined(location))
        {
            throw new ArgumentOutOfRangeException(nameof(location));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(parameterName);
        return new OpenApiSecuritySchemeObject(AuthSchemeKind.ApiKey)
        {
            Location = location,
            ParameterName = location == AuthParameterLocation.Query
                ? parameterName
                : AuthHeaderText.Token(parameterName, nameof(parameterName)),
        };
    }

    public static OpenApiSecuritySchemeObject OAuth2(IReadOnlyList<OAuthFlow> flows)
    {
        ArgumentNullException.ThrowIfNull(flows);
        var copy = flows.ToArray();
        if (copy.Length == 0 || copy.Any(f => f is null) || copy.DistinctBy(f => f.Kind).Count() != copy.Length)
        {
            throw new ArgumentException("At least one flow is needed, and at most one of each kind.", nameof(flows));
        }

        return new OpenApiSecuritySchemeObject(AuthSchemeKind.OAuth2) { Flows = Array.AsReadOnly(copy) };
    }

    public static OpenApiSecuritySchemeObject OpenIdConnect(string url) =>
        new(AuthSchemeKind.OpenIdConnect) { OpenIdConnectUrl = AuthDescriptorText.Url(url, nameof(url)) };
}
