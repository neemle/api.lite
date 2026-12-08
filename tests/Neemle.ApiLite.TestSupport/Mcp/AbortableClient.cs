namespace Neemle.ApiLite.Tests;

public sealed class AbortableClient(Uri baseAddress)
{
    public AbortableRequest Start(HttpRequestMessage request) => new(baseAddress, request);
}
