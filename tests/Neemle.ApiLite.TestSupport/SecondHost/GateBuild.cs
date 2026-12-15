using System.Reflection;

namespace Neemle.ApiLite.Tests;

internal sealed record GateBuild(
    HostShape Shape, Assembly Assembly, IReadOnlyDictionary<string, string> Generated,
    ApiLiteMcpHostRegistration? Registration)
{
    internal Type Type(string name) =>
        Assembly.GetType(name) ?? throw new InvalidOperationException("the host assembly has no type " + name);

    internal string Text => string.Concat(Generated.OrderBy(file => file.Key, StringComparer.Ordinal)
        .Select(file => "--- " + file.Key + "\n" + file.Value));
}
