// The coverage gate of a test stage (APIL-15, section 702.1): 100% of lines, branches and methods of every shipped
// assembly, measured by the stage's own test run (coverlet.collector writes Cobertura into the stage's results folder).
//
//   dotnet run --project scripts/CoverageGate -- report   <results-dir>   prints the table per assembly, exit 0 (the
//                                                                          baseline)
//   dotnet run --project scripts/CoverageGate -- enforce  <results-dir>   the same table, exit 1 below 100% or for an
//                                                                          absent assembly
//   dotnet run --project scripts/CoverageGate -- selftest                 plants gaps in Cobertura files it writes and
//                                                                          checks that enforce refuses each one and
//                                                                          accepts a complete one
//
// Only compiler-generated code is left out of the measurement (coverlet's defaults: Obsolete, GeneratedCode and
// CompilerGenerated attributes); any [ExcludeFromCodeCoverage] in src is a waiver of its own.
namespace CoverageGate;

internal static class Program
{
    internal static int Main(string[] args)
    {
        if (args.Length < 1) return Gate.Usage();
        return args[0] switch
        {
            "selftest" => GateSelfTest.Run(),
            "report" or "enforce" when args.Length == 2 => Gate.Run(args[0] == "enforce", args[1], Console.Out),
            _ => Gate.Usage(),
        };
    }
}
