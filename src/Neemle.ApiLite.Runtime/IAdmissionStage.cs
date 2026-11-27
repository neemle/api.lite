using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

public interface IAdmissionStage
{
    ValueTask<bool> AdmitAsync(HttpContext ctx);
}

public sealed class OpenAdmissionStage : IAdmissionStage
{
    public ValueTask<bool> AdmitAsync(HttpContext ctx) => ValueTask.FromResult(true);
}
