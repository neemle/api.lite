namespace Neemle.ApiLite;

public interface IAuthenticator { string? Authenticate(Microsoft.AspNetCore.Http.HttpContext ctx); }
