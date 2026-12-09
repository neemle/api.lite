namespace Neemle.ApiLite;

public sealed class AuthSurfaceProviders
{
    private readonly AuthSurface surface;
    private readonly List<IAuthenticationProvider> providers = [];

    internal AuthSurfaceProviders(AuthSurface surface) => this.surface = surface;

    public AuthSurfaceState State { get; private set; }

    public IReadOnlyList<IAuthenticationProvider> Providers => [.. providers];

    internal bool HasProviders => providers.Count > 0;

    public AuthSurfaceProviders Use(IAuthenticationProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        EnsureOpen();
        providers.Add(provider);
        State = AuthSurfaceState.Configured;
        return this;
    }

    public AuthSurfaceProviders None()
    {
        if (providers.Count > 0)
        {
            throw new InvalidOperationException($"Auth.{surface} already has a provider; None() cannot follow Use.");
        }

        State = AuthSurfaceState.ExplicitlyNone;
        return this;
    }

    internal void EnsureOpen()
    {
        if (State == AuthSurfaceState.ExplicitlyNone)
        {
            throw new InvalidOperationException($"Auth.{surface} was set to None(); it takes no provider.");
        }
    }
}
