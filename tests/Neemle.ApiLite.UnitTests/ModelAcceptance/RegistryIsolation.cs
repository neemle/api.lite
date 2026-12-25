using Neemle.ApiLite.Tests.AuthFixtures;

namespace Neemle.ApiLite.Tests;

internal static class RegistryIsolation
{
    internal static void Run(Action action) => RegistryAlone.Run((_, _) =>
    {
        action();
        return 0;
    });
}
