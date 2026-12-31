namespace PackCheck;

// The peer-read arms of the matrix (APIL-40), in the order they run.
internal static class PeerReadArms
{
    internal static void Run(ConsumerContext ctx)
    {
        PeerReadValues.Values(ctx);
        PeerReadValues.Disagreeing(ctx);
        PeerReadValues.Newer(ctx);
        PeerReadInputs.Inputs(ctx);
        PeerReadSettings.Settings(ctx);
        PeerReadSettings.Determinism(ctx);
        PeerReadBincore.Hides(ctx);
        PeerReadUnchanged.Frameworks(ctx);
        PeerReadUnchanged.Demos(ctx);
        PeerReadUnchanged.UnusedTypes(ctx);
        PeerReadFailures.Failing(ctx);
        PeerReadFailures.StjAot(ctx);
        PeerReadFailures.Off(ctx);
    }
}
