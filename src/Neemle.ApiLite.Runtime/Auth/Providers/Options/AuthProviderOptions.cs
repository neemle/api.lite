namespace Neemle.ApiLite;

public sealed class AuthProviderOptions
{
    internal bool IsResourceServer { get; private set; }

    public AuthProviderOptions AsResourceServer()
    {
        IsResourceServer = true;
        return this;
    }
}
