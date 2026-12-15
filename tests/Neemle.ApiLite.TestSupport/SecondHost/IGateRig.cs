namespace Neemle.ApiLite.Tests;

internal interface IGateRig
{
    string Surface { get; }

    HostShape Shape { get; }

    List<string> Calls { get; }

    List<string> Audit { get; }

    void Set(string property, object? value);

    GateReply Call(string op, string? id = null, string? item = null, bool anonymous = false);
}
