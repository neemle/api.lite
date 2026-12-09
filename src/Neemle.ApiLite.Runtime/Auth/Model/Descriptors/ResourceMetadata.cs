namespace Neemle.ApiLite;

public sealed class ResourceMetadata
{
    private static readonly IReadOnlyList<string> NoValues = Array.AsReadOnly(Array.Empty<string>());

    public IReadOnlyList<string> AuthorizationServers
    {
        get;
        init => field = Copy(value, AuthDescriptorText.IssuerUrl, nameof(AuthorizationServers));
    } = NoValues;

    public IReadOnlyList<string> ScopesSupported
    {
        get;
        init => field = Copy(value, AuthDescriptorText.ScopeName, nameof(ScopesSupported));
    } = NoValues;

    private static IReadOnlyList<string> Copy(
        IReadOnlyList<string>? source, Func<string?, string, string> checkedEntry, string name)
    {
        ArgumentNullException.ThrowIfNull(source, name);
        return Array.AsReadOnly(source.Select(v => checkedEntry(v, name)).ToArray());
    }
}
