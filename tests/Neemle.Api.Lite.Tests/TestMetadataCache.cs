using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;

namespace Neemle.Api.Lite.Tests;

internal static class TestMetadataCache
{
    private static readonly ConcurrentDictionary<string, PortableExecutableReference> Cache = new();

    public static PortableExecutableReference FromFile(string path) =>
        Cache.GetOrAdd(path, static p => MetadataReference.CreateFromFile(p));
}
