using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Neemle.ApiLite.Runner;

public static class Runner
{
    public static IReadOnlyList<ISourceGenerator> DefaultGenerators() => new ISourceGenerator[]
    {
        new Neemle.ApiLite.Generator.ApiGenerator().AsSourceGenerator(),
        new Neemle.ApiLite.Generator.McpToolGenerator().AsSourceGenerator(),
        new Neemle.ApiLite.Generator.OpenApiGenerator().AsSourceGenerator(),
        new Neemle.ApiLite.Generator.ValidationGenerator().AsSourceGenerator(),
        new Neemle.ApiLite.Generator.RegistrationGenerator().AsSourceGenerator(),
        new Neemle.ApiLite.Generator.JsonCodecGenerator().AsSourceGenerator(),
        new Neemle.ApiLite.Generator.SeenMembersGenerator().AsSourceGenerator(),
        new Neemle.ApiLite.Generator.ProtocolGenerator().AsSourceGenerator(),
    };

    public static int Execute(string[] args, IReadOnlyList<ISourceGenerator> generators, TextWriter output)
    {
        if (args.Length < 3)
        {
            output.WriteLine("ApiLiteRunner : error PRECOMPILE000: usage: Neemle.ApiLite.Runner <outDir> "
                + "<sources.txt> <refs.txt> [Key=Value ...]");
            return 2;
        }

        var arguments = RunnerArguments.Read(args);
        var parse = CompileSettings.Parse(arguments.Options);
        if (CompileInputs.Trees(args[1], parse, output) is not { } trees) return 1;
        if (CompileInputs.References(args[2], output) is not { } references) return 1;
        var compilation = CSharpCompilation.Create(
            CompileSettings.AssemblyName(arguments.Options), trees, references,
            CompileSettings.Compilation(arguments.Options));

        var api = new ApiPass(arguments.OutDir, generators, parse, arguments.BuildProperties);
        var peers = PeerDriver.Open(arguments.PeerList, parse, output);
        var run = peers is null ? api.Run(compilation) : PeerStability.Run(peers, compilation, api, output);
        return RunReport.Finish(run, compilation, arguments.OutDir, output);
    }
}
