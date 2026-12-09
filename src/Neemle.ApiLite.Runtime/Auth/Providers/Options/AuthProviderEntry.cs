namespace Neemle.ApiLite;

public sealed class AuthProviderEntry
{
    internal AuthProviderEntry(IAuthenticationProvider provider, bool isResourceServer)
    {
        Provider = provider;
        IsResourceServer = isResourceServer;
    }

    public IAuthenticationProvider Provider { get; }

    public bool IsResourceServer { get; }
}
