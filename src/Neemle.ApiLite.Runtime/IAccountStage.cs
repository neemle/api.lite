using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

public interface IAccountStage
{
    ValueTask<bool> AdmitAsync(HttpContext ctx);
}

public sealed class OpenAccountStage : IAccountStage
{
    public ValueTask<bool> AdmitAsync(HttpContext ctx) => ValueTask.FromResult(true);
}
