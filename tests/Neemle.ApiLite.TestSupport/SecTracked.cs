namespace Neemle.ApiLite.Tests;

// A per-request dependency of a generated controller that remembers, weakly, every instance it made. It is public
// because the fixtures the [SEC] suites compile reference this assembly.
public sealed class SecTracked
{
    public static List<WeakReference> Instances { get; } = [];

    public SecTracked()
    {
        lock (Instances) Instances.Add(new WeakReference(this));
    }
}
