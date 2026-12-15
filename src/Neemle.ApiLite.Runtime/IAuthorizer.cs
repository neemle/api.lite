namespace Neemle.ApiLite;

public interface IAuthorizer
{
    System.Threading.Tasks.Task<bool> HasPermissionAsync(string userId, string permission);
}
