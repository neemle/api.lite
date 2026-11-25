namespace Neemle.Api.Lite;

public interface IAuthorizer { System.Threading.Tasks.Task<bool> HasPermissionAsync(string userId, string permission, System.Guid? workspaceId); }
