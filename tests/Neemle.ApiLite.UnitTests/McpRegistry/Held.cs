namespace Neemle.ApiLite.Tests;

// The two gates of the yield-point tests: AtSeam is set by the held writer, Release by the test.
internal sealed class Held : IDisposable
{
    internal ManualResetEventSlim AtSeam { get; } = new(false);

    internal ManualResetEventSlim Release { get; } = new(false);

    public void Dispose()
    {
        AtSeam.Dispose();
        Release.Dispose();
    }
}
