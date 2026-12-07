using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite.Tests;

// An admission stage that counts how often it is asked and answers a fixed verdict, writing nothing when it denies.
internal sealed class SecCountingAdmission(bool admits) : IAdmissionStage
{
    public int Asked { get; private set; }

    public ValueTask<bool> AdmitAsync(HttpContext ctx)
    {
        Asked++;
        return ValueTask.FromResult(admits);
    }
}
