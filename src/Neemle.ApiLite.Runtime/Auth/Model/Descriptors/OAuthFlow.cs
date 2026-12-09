using System.Collections.ObjectModel;

namespace Neemle.ApiLite;

public sealed class OAuthFlow
{
    public OAuthFlow(
        OAuthFlowKind kind, string? authorizationUrl, string? tokenUrl, IReadOnlyDictionary<string, string> scopes)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        var authorizes = kind is OAuthFlowKind.AuthorizationCode or OAuthFlowKind.Implicit;
        Kind = kind;
        AuthorizationUrl = FlowUrl(authorizes, authorizationUrl, nameof(authorizationUrl));
        TokenUrl = FlowUrl(kind != OAuthFlowKind.Implicit, tokenUrl, nameof(tokenUrl));
        Scopes = CopyScopes(scopes);
    }

    public OAuthFlowKind Kind { get; }

    public string? AuthorizationUrl { get; }

    public string? TokenUrl { get; }

    public string? RefreshUrl
    {
        get;
        init => field = value is null ? null : AuthDescriptorText.Url(value, nameof(RefreshUrl));
    }

    public IReadOnlyDictionary<string, string> Scopes { get; }

    private static string? FlowUrl(bool required, string? value, string name)
    {
        if (required)
        {
            return AuthDescriptorText.Url(value, name);
        }

        if (value is not null)
        {
            throw new ArgumentException("This kind of flow does not take this URL.", name);
        }

        return null;
    }

    private static IReadOnlyDictionary<string, string> CopyScopes(IReadOnlyDictionary<string, string>? scopes)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        var copy = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (scope, description) in scopes)
        {
            ArgumentNullException.ThrowIfNull(description, nameof(scopes));
            copy[AuthDescriptorText.ScopeName(scope, nameof(scopes))] = description;
        }

        return new ReadOnlyDictionary<string, string>(copy);
    }
}
