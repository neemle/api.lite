namespace Neemle.Api.Lite;

public interface IAuthenticator { string? Authenticate(Microsoft.AspNetCore.Http.HttpContext ctx); }
