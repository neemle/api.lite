// APIL-191 (T6b): the four shapes of an IAuthorizer implementation the transition allows. TRANSITIONAL: APIL-184
// deletes this file with the rest of the ContractSeams authorizer rows (the two default members are removed there).
namespace Neemle.ApiLite.Tests;

internal static class SeamAuthorizers
{
    internal const string User = "user-u";
    internal const string Permission = "permission-p";

    // Provides only the two-argument member, by a public method (the implicit implementation of a default member).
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

    // Provides only the three-argument member: every fake that exists today.
    internal sealed class ThreeOnly(bool granted) : IAuthorizer
    {
        public List<(string User, string Permission, Guid? Tenant)> Calls { get; } = [];

        public Task<bool> HasPermissionAsync(string userId, string permission, Guid? tenantId)
        {
            Calls.Add((userId, permission, tenantId));
            return Task.FromResult(granted);
        }
    }

    // Provides both, answering differently so a row tells which one ran.
    internal sealed class Both(bool threeAnswer) : IAuthorizer
    {
        public List<(string User, string Permission)> TwoCalls { get; } = [];

        public List<(string User, string Permission, Guid? Tenant)> ThreeCalls { get; } = [];

        public Task<bool> HasPermissionAsync(string userId, string permission)
        {
            TwoCalls.Add((userId, permission));
            return Task.FromResult(!threeAnswer);
        }

        public Task<bool> HasPermissionAsync(string userId, string permission, Guid? tenantId)
        {
            ThreeCalls.Add((userId, permission, tenantId));
            return Task.FromResult(threeAnswer);
        }
    }

    // Provides neither member.
    internal sealed class Neither : IAuthorizer;
}
