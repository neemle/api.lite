namespace Neemle.ApiLite;

public interface IAuthorizer
{
    // TRANSITIONAL (APIL-143 T6b, removed by APIL-184): the two-argument member is the target contract and the
    // three-argument member below becomes a default that calls it. An implementation provides one of the two; one that
    // provides neither fails here, naming this interface.
    System.Threading.Tasks.Task<bool> HasPermissionAsync(string userId, string permission) =>
        throw new System.NotSupportedException(
            $"{typeof(IAuthorizer).FullName}: the implementation provides neither HasPermissionAsync(userId, permission) "
            + "nor HasPermissionAsync(userId, permission, tenantId).");

    System.Threading.Tasks.Task<bool> HasPermissionAsync(string userId, string permission, System.Guid? tenantId) =>
        throw new System.NotSupportedException("M1 mutant: three-to-two delegation removed");
}
