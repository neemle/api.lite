namespace Neemle.ApiLite;

public sealed class ApiLiteAuthOptions
{
    public ApiLiteAuthOptions()
    {
        Rest = new AuthSurfaceProviders(AuthSurface.Rest);
        Mcp = new AuthSurfaceProviders(AuthSurface.Mcp);
    }

    public AuthSurfaceProviders Rest { get; }

    public AuthSurfaceProviders Mcp { get; }

    public ApiLiteAuthOptions Use(IAuthenticationProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        Rest.EnsureOpen();
        Mcp.EnsureOpen();
        Rest.Use(provider);
        Mcp.Use(provider);
        return this;
    }

    internal AuthSurfaceProviders On(AuthSurface surface) => surface == AuthSurface.Rest ? Rest : Mcp;
}
