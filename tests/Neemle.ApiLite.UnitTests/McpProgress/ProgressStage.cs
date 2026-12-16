using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite.Tests;

internal sealed class ProgressStage(Action<HttpContext> observe, Func<HttpContext, Task>? answer = null)
    : IAdmissionStage
{
    public async ValueTask<bool> AdmitAsync(HttpContext ctx)
    {
        observe(ctx);
        if (answer is null) return true;
        await answer(ctx);
        return false;
    }
}
