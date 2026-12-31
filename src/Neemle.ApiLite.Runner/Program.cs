using System.Runtime.CompilerServices;

namespace Neemle.ApiLite.Runner;

public static class Program
{
    public const string ProbeEnvironment = "APILITE_RUNNER_PROBE";

    public static int Main(string[] args)
    {
        var probes = Bootstrap.ProbeDirectories(args, Environment.GetEnvironmentVariable(ProbeEnvironment));
        Bootstrap.Install(probes);
        try
        {
            return Run(args);
        }
        catch (Exception error) when (Bootstrap.IsUnresolved(error, out var assembly))
        {
            Console.WriteLine(Bootstrap.Unresolved(assembly, probes));
            return 1;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Run(string[] args)
    {
        if (args.Contains("--self-test")) return SelfTest.Run();
        return Runner.Execute(args, Runner.DefaultGenerators(), Console.Out);
    }
}
