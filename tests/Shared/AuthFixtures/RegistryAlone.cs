using System.Reflection;

namespace Neemle.ApiLite.Tests.AuthFixtures;

internal static class RegistryAlone
{
    internal static void Run(Action action) => Run((_, _) =>
    {
        action();
        return true;
    });

    internal static void With(ApiLiteModule module, Action action) => Run((modules, _) =>
    {
        modules.Add(module);
        action();
        return true;
    });

    internal static T Run<T>(Func<List<ApiLiteModule>, List<ApiLiteMcpHostRegistration>, T> action)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var registry = typeof(ApiLiteRegistry);
        var gate = (System.Threading.Lock)registry.GetField("Gate", flags)!.GetValue(null)!;
        var modules = (List<ApiLiteModule>)registry.GetField("modules", flags)!.GetValue(null)!;
        var hosts = (List<ApiLiteMcpHostRegistration>)registry.GetField("mcpHosts", flags)!.GetValue(null)!;
        lock (gate)
        {
            var saved = (Modules: modules.ToArray(), Hosts: hosts.ToArray());
            modules.Clear();
            hosts.Clear();
            try
            {
                return action(modules, hosts);
            }
            finally
            {
                modules.Clear();
                modules.AddRange(saved.Modules);
                hosts.Clear();
                hosts.AddRange(saved.Hosts);
            }
        }
    }
}
