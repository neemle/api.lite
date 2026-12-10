namespace Neemle.ApiLite;

public sealed class AuthSurfaceProviders
{
    private readonly AuthSurface surface;
    private readonly List<AuthProviderEntry> entries = [];

    internal AuthSurfaceProviders(AuthSurface surface) => this.surface = surface;

    public AuthSurfaceState State { get; private set; }

    public IReadOnlyList<IAuthenticationProvider> Providers => [.. entries.Select(e => e.Provider)];

    public IReadOnlyList<AuthProviderEntry> Entries => [.. entries];

    internal bool HasProviders => entries.Count > 0;

    public AuthSurfaceProviders Use(IAuthenticationProvider provider) => Add(provider, new AuthProviderOptions());

    public AuthSurfaceProviders Use(IAuthenticationProvider provider, Action<AuthProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var options = new AuthProviderOptions();
        configure(options);
        return Add(provider, options);
    }

    // The host's registered IAuthenticator, wrapped as the provider "bearer" on this surface only (UC-034). It joins the
    // surface's walk like any provider: no user, a blank user and a throw are Failed.
    public AuthSurfaceProviders UseRegisteredAuthenticator() => Add(new LegacyBearerProvider(), new AuthProviderOptions());

    public AuthSurfaceProviders None()
    {
        if (entries.Count > 0)
        {
            throw new InvalidOperationException($"Auth.{surface} already has a provider; None() cannot follow Use.");
        }

        State = AuthSurfaceState.ExplicitlyNone;
        return this;
    }

    internal AuthSurfaceProviders Add(IAuthenticationProvider provider, AuthProviderOptions options)
    {
        ArgumentNullException.ThrowIfNull(provider);
        EnsureOpen();
        entries.Add(new AuthProviderEntry(provider, options.IsResourceServer));
        State = AuthSurfaceState.Configured;
        return this;
    }

    // The legacy entry of a host with no Auth configuration: it is shown in the registry and does not configure the
    // surface, so the state stays NeverConfigured.
    internal void AddLegacy()
    {
        if (entries.Count == 0) entries.Add(new AuthProviderEntry(new LegacyBearerProvider(), false));
    }

    internal void EnsureOpen()
    {
        if (State == AuthSurfaceState.ExplicitlyNone)
        {
            throw new InvalidOperationException($"Auth.{surface} was set to None(); it takes no provider.");
        }
    }
}
