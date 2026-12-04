// Checks the packed Neemle.ApiLite package and runs the throwaway-consumer matrix against it.
//   dotnet run --project scripts/PackCheck -- package <artifacts dir>   the package entries, the nuspec, the generator
//                                                                        assembly's contract (with its self-test), then
//                                                                        the consumer matrix
//   dotnet run --project scripts/PackCheck -- demo-guard                 the demo consumes the package, not a project
//   dotnet run --project scripts/PackCheck -- demo-guard-self-test       the demo guard refuses each planted bypass
// Exit code 0 when every check passed, 1 when one failed, 2 when the check could not run.
namespace PackCheck;

internal static class Program
{
    internal static int Main(string[] args)
    {
        var root = FindRoot();
        return args.FirstOrDefault() switch
        {
            "package" when args.Length == 2 => Package.Run(root, Path.GetFullPath(args[1])),
            "demo-guard" => DemoGuard.Report(DemoGuard.Check(Path.Combine(root, "demo"))),
            "demo-guard-self-test" => DemoGuard.SelfTest(),
            _ => Usage(),
        };
    }

    private static int Usage()
    {
        Console.Error.WriteLine("usage: PackCheck package <artifacts> | demo-guard | demo-guard-self-test");
        return 2;
    }

    private static string FindRoot()
    {
        for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Neemle.ApiLite.slnx"))) return d.FullName;
        throw new DirectoryNotFoundException("run PackCheck from inside the repository (no Neemle.ApiLite.slnx above the current directory)");
    }
}
