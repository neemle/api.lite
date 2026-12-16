namespace Neemle.ApiLite.Tests;

internal sealed record GateReply(string Kind, bool Ran, string Facts, string Raw)
{
    internal bool Allowed => Kind == "ok";
}
