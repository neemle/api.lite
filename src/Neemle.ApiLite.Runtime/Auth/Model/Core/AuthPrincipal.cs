using System.Collections.ObjectModel;

namespace Neemle.ApiLite;

public sealed class AuthPrincipal
{
    private static readonly IReadOnlyList<string> NoValues = Array.AsReadOnly(Array.Empty<string>());

    public AuthPrincipal(string subject, string scheme, CredentialKind credentialKind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);
        if (!Enum.IsDefined(credentialKind))
        {
            throw new ArgumentOutOfRangeException(nameof(credentialKind));
        }

        Subject = subject;
        Scheme = scheme;
        CredentialKind = credentialKind;
    }

    public string Subject { get; }

    public string Scheme { get; }

    public CredentialKind CredentialKind { get; }

    public string? CredentialId
    {
        get;
        init
        {
            if (value is not null)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(value, nameof(CredentialId));
            }

            field = value;
        }
    }

    public IReadOnlyList<string> Scopes { get; init => field = Copy(value, nameof(Scopes)); } = NoValues;

    public IReadOnlyList<string> Audiences { get; init => field = Copy(value, nameof(Audiences)); } = NoValues;

    public IReadOnlyDictionary<string, IReadOnlyList<string>> Claims
    {
        get;
        init => field = CopyClaims(value);
    } = new ReadOnlyDictionary<string, IReadOnlyList<string>>(new Dictionary<string, IReadOnlyList<string>>());

    internal static IReadOnlyList<string> Copy(IReadOnlyList<string>? source, string name)
    {
        ArgumentNullException.ThrowIfNull(source, name);
        var copy = source.ToArray();
        if (copy.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("An entry is null or blank.", name);
        }

        return Array.AsReadOnly(copy);
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> CopyClaims(
        IReadOnlyDictionary<string, IReadOnlyList<string>>? source)
    {
        ArgumentNullException.ThrowIfNull(source, nameof(Claims));
        var copy = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (key, values) in source)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key, nameof(Claims));
            copy[key] = Copy(values, nameof(Claims));
        }

        return new ReadOnlyDictionary<string, IReadOnlyList<string>>(copy);
    }
}
