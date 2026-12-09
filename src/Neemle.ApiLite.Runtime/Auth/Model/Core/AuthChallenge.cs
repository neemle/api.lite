namespace Neemle.ApiLite;

public sealed class AuthChallenge
{
    public AuthChallenge(string scheme)
    {
        Scheme = AuthHeaderText.Token(scheme, nameof(scheme));
    }

    public string Scheme { get; }

    public string? Realm { get; init => field = AuthHeaderText.Parameter(value, nameof(Realm)); }

    public string? Error { get; init => field = AuthHeaderText.Parameter(value, nameof(Error)); }

    public string? ErrorDescription { get; init => field = AuthHeaderText.Parameter(value, nameof(ErrorDescription)); }

    public string? Scope { get; init => field = AuthHeaderText.Parameter(value, nameof(Scope)); }

    public string? ResourceMetadata { get; init => field = AuthHeaderText.Parameter(value, nameof(ResourceMetadata)); }

    public string Render()
    {
        var parameters = new (string Name, string? Value)[]
        {
            ("realm", Realm),
            ("error", Error),
            ("error_description", ErrorDescription),
            ("resource_metadata", ResourceMetadata),
            ("scope", Scope),
        };
        var written = parameters.Where(p => p.Value is not null).Select(p => $"{p.Name}=\"{p.Value}\"").ToArray();
        return written.Length == 0 ? Scheme : $"{Scheme} {string.Join(", ", written)}";
    }
}
