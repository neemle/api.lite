using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite.Tests;

internal sealed class StubStage(Func<ValueTask<bool>> decide) : IAdmissionStage
{
    internal int Asked { get; private set; }

    internal static StubStage Throwing(Exception failure) => new(() => throw failure);

    public ValueTask<bool> AdmitAsync(HttpContext ctx)
    {
        Asked++;
        return decide();
    }
}
