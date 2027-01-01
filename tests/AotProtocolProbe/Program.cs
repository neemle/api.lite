using System.Runtime.CompilerServices;
using AotProtocolProbe;

foreach (var (name, run) in Probes.All)
{
    await run();
    Console.WriteLine($"probe {name}: ok");
}

namespace AotProtocolProbe
{
    internal static class Probes
    {
        internal static List<(string Name, Func<Task> Run)> All { get; } = [];

        internal static void Add(Func<Task> run, [CallerFilePath] string file = "") =>
            All.Add((Path.GetFileNameWithoutExtension(file), run));
    }
}
