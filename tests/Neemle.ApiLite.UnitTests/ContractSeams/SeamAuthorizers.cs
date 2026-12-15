namespace Neemle.ApiLite.Tests;

internal static class SeamAuthorizers
{
    internal const string User = "user-u";
    internal const string Permission = "permission-p";

    internal sealed class TwoOnly(bool granted) : IAuthorizer
    {
        public List<(string User, string Permission)> Calls { get; } = [];

        public Task<bool> HasPermissionAsync(string userId, string permission)
        {
            Calls.Add((userId, permission));
            return Task.FromResult(granted);
        }
    }

    // The same, by an explicit interface implementation.
    internal sealed class TwoOnlyExplicit(bool granted) : IAuthorizer
    {
        public List<(string User, string Permission)> Calls { get; } = [];

        Task<bool> IAuthorizer.HasPermissionAsync(string userId, string permission)
        {
            Calls.Add((userId, permission));
            return Task.FromResult(granted);
        }
    }
}
