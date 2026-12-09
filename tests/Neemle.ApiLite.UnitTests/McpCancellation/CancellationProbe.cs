namespace Neemle.ApiLite.Tests;

// What a GENERATED [McpTool] action and a hand-written Dispatch of a generated host saw. The fixtures the generator
// compiles in these tests reach it by name (the test assembly is one of their references), so it is public. One test
// at a time uses it: Reset() starts every row from nothing.
public static class CancellationProbe
{
    // The classes that use the probe are one xunit collection, so they never run side by side.
    public const string CollectionName = "APIL-170 generated cancellation probe";

    public static TaskCompletionSource Entered { get; private set; } = Signal();

    public static TaskCompletionSource Observed { get; private set; } = Signal();

    public static bool CancelledOnEntry { get; set; }

    public static CancellationToken? Seen { get; set; }

    public static int ActionCalls { get; set; }

    public static int SixParameterCalls { get; set; }

    public static int SevenParameterCalls { get; set; }

    public static void Reset()
    {
        Entered = Signal();
        Observed = Signal();
        CancelledOnEntry = true;
        Seen = null;
        ActionCalls = 0;
        SixParameterCalls = 0;
        SevenParameterCalls = 0;
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
