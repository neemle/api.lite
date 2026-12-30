using System.Reflection;
using System.Runtime.Loader;

namespace Neemle.ApiLite.Runner;

// The load context of one analyzer directory: a dependency is taken from the directory itself first, then from the
// analyzer path that carries it, and last as the runner resolves its own.
internal sealed class PeerLoadContext(string directory, PeerAssemblyLoader loader) : AssemblyLoadContext
{
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        var name = assemblyName.Name!;
        if (PeerAssemblyLoader.IsHost(name)) return null;
        var own = Path.Combine(directory, name + ".dll");
        if (File.Exists(own)) return LoadFromAssemblyPath(own);
        return loader.Location(name) is { } other ? loader.LoadFromPath(other) : null;
    }
}
