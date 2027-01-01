using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Neemle.ApiLite.Runner;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 P2 (Runner, unit stage): Runner.Execute called in this process, through the Runner assembly this project
// references, with generators of this file that report what the runner handed them.
[Trait("Layer", "Unit")]
public sealed class RunnerExecuteTests
{
    // Writes what it can see of the compilation, the parse options and the build properties it is asked for.
    private sealed class ProbeGenerator(params string[] keys) : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterSourceOutput(
                context.CompilationProvider.Combine(context.AnalyzerConfigOptionsProvider), (spc, pair) =>
            {
                var (compilation, options) = pair;
                var tree = (CSharpSyntaxTree)compilation.SyntaxTrees.First();
                var parse = (CSharpParseOptions)tree.Options;
                var csharp = (CSharpCompilationOptions)compilation.Options;
                var text = new StringBuilder();
                text.Append("// lang=").Append(parse.SpecifiedLanguageVersion).AppendLine();
                text.Append("// doc=").Append(parse.DocumentationMode).AppendLine();
                text.Append("// symbols=").Append(string.Join(",", parse.PreprocessorSymbolNames.OrderBy(x => x)))
                    .AppendLine();
                text.Append("// kind=").Append(csharp.OutputKind).AppendLine();
                text.Append("// nullable=").Append(csharp.NullableContextOptions).AppendLine();
                text.Append("// unsafe=").Append(csharp.AllowUnsafe).AppendLine();
                text.Append("// name=").Append(compilation.AssemblyName).AppendLine();
                foreach (var key in keys)
                {
                    options.GlobalOptions.TryGetValue("build_property." + key, out var value);
                    text.Append("// ").Append(key).Append('=').Append(value ?? "<none>").AppendLine();
                }
                spc.AddSource("Probe.g.cs", text.ToString());
            });
    }

    private sealed class DiagnosticsGenerator : IIncrementalGenerator
    {
        private static DiagnosticDescriptor Descriptor(string id, DiagnosticSeverity severity) =>
            new(id, id, "message of " + id, "Probe", severity, true);

        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterSourceOutput(context.CompilationProvider, (spc, compilation) =>
            {
                var tree = compilation.SyntaxTrees.First();
                var start = tree.GetText().ToString().IndexOf("public", StringComparison.Ordinal);
                var at = Location.Create(tree, new TextSpan(start, 6));
                spc.ReportDiagnostic(Diagnostic.Create(Descriptor("DIAGW", DiagnosticSeverity.Warning), at));
                spc.ReportDiagnostic(Diagnostic.Create(Descriptor("DIAGN", DiagnosticSeverity.Warning), Location.None));
                spc.ReportDiagnostic(Diagnostic.Create(Descriptor("DIAGI", DiagnosticSeverity.Info), at));
                spc.ReportDiagnostic(Diagnostic.Create(Descriptor("DIAGH", DiagnosticSeverity.Hidden), at));
                if (tree.GetText().ToString().Contains("fail", StringComparison.Ordinal))
                    spc.ReportDiagnostic(Diagnostic.Create(Descriptor("DIAGE", DiagnosticSeverity.Error), at));
                spc.AddSource("D.g.cs", "// d\n");
            });
    }

    private sealed class FixedGenerator(string hint, Func<SourceText> text) : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterSourceOutput(context.CompilationProvider, (spc, _) => spc.AddSource(hint, text()));
    }

    private sealed class Work : IDisposable
    {
        private readonly string root =
            Path.Combine(Path.GetTempPath(), "apilite-runner-" + Guid.NewGuid().ToString("N"));

        public Work() => Directory.CreateDirectory(root);

        public string Out => Path.Combine(root, "out");

        public string At(string name) => Path.Combine(root, name);

        public string Write(string name, string text)
        {
            var path = At(name);
            File.WriteAllText(path, text);
            return path;
        }

        // A sources list and a references list that hold the platform, for one source text.
        public (string Sources, string Refs) Inputs(string source)
        {
            var file = Write("S.cs", source);
            var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
            return (Write("sources.txt", file + "\n\n"), Write("refs.txt", string.Join("\n", platform) + "\n\n"));
        }

        public void Dispose() => Directory.Delete(root, true);
    }

    private static (int Exit, string Text) Execute(
        Work work, string source, IIncrementalGenerator generator, params string[] options)
    {
        var (sources, refs) = work.Inputs(source);
        return Execute([work.Out, sources, refs, .. options], generator);
    }

    private static (int Exit, string Text) Execute(string[] args, IIncrementalGenerator generator)
    {
        var writer = new StringWriter();
        var exit = Neemle.ApiLite.Runner.Runner.Execute(args, [generator.AsSourceGenerator()], writer);
        return (exit, writer.ToString());
    }

    private static string Probe(Work work) => File.ReadAllText(
        Path.Combine(work.Out, typeof(ProbeGenerator).FullName!, "Probe.g.cs"));

    [Fact(DisplayName = "fewer than three arguments are a usage error with exit 2 and nothing is written")]
    public void Fewer_than_three_arguments_are_a_usage_error()
    {
        foreach (var args in new string[][] { [], ["out"], ["out", "sources.txt"] })
        {
            var (exit, text) = Execute(args, new ProbeGenerator());

            Assert.Equal(2, exit);
            Assert.StartsWith("ApiLiteRunner : error PRECOMPILE000: usage: Neemle.ApiLite.Runner <outDir>", text);
        }
    }

    [Fact(DisplayName = "a compile item or a reference that does not exist stops the run with its own code")]
    public void A_missing_input_stops_the_run()
    {
        using var work = new Work();
        var (sources, refs) = work.Inputs("public class A { }\n");
        var missing = work.At("Missing.cs");
        var noSources = work.Write("no-sources.txt", missing + "\n");
        var noRefs = work.Write("no-refs.txt", work.At("missing.dll") + "\n");

        var source = Execute([work.Out, noSources, refs], new ProbeGenerator());
        var reference = Execute([work.Out, sources, noRefs], new ProbeGenerator());

        Assert.Equal(1, source.Exit);
        Assert.Equal(
            $"ApiLiteRunner : error PRECOMPILE003: the compile item '{missing}' does not exist.\n",
            Normal(source.Text));
        Assert.Equal(1, reference.Exit);
        Assert.Contains(
            "error PRECOMPILE004: the reference '" + work.At("missing.dll") + "' does not exist.", reference.Text);
    }

    private static string Normal(string text) => text.Replace("\r\n", "\n");

    [Fact(DisplayName = "a source that does not parse stops the run, naming the item and the first syntax error")]
    public void A_syntax_error_stops_the_run()
    {
        using var work = new Work();

        var (exit, text) = Execute(work, "public class B { void M( { }\n", new ProbeGenerator());

        Assert.Equal(1, exit);
        Assert.Contains("error PRECOMPILE005: the compile item '" + work.At("S.cs") + "' does not parse (", text);
        Assert.False(Directory.Exists(work.Out));
    }

    [Fact(DisplayName = "a blank list line is skipped, a repeated reference is read once")]
    public void Blank_lines_and_repeated_references_are_harmless()
    {
        using var work = new Work();
        var (sources, refs) = work.Inputs("public class A { }\n");
        var repeated = work.Write("repeated-refs.txt", File.ReadAllText(refs) + File.ReadAllText(refs));

        var (exit, text) = Execute([work.Out, sources, repeated], new ProbeGenerator());

        Assert.Equal(0, exit);
        Assert.Equal($"ApiLiteRunner : 1 generated file(s) in {work.Out}\n", Normal(text));
    }

    [Fact(DisplayName = "the language version, defines, documentation mode and output kind come from the options")]
    public void The_parse_and_compilation_options_are_read()
    {
        using var work = new Work();

        var plain = Execute(work, "public class A { }\n", new ProbeGenerator());
        var plainText = Probe(work);
        var set = Execute(
            work, "public class A { }\n", new ProbeGenerator(),
            "LangVersion=9", "DefineConstants=A;B C,D", "GenerateDocumentationFile=TRUE", "OutputType=Exe",
            "Nullable=ENABLE", "AllowUnsafeBlocks=true", "AssemblyName=Mine");
        var setText = Probe(work);

        Assert.Equal(0, plain.Exit);
        Assert.Equal(0, set.Exit);
        Assert.Equal(
            "// lang=Latest\n// doc=None\n// symbols=\n// kind=DynamicallyLinkedLibrary\n// nullable=Disable\n"
            + "// unsafe=False\n// name=ApiLitePreCompile\n", Normal(plainText));
        Assert.Equal(
            "// lang=CSharp9\n// doc=Diagnose\n// symbols=A,B,C,D\n// kind=ConsoleApplication\n// nullable=Enable\n"
            + "// unsafe=True\n// name=Mine\n", Normal(setText));
    }

    [Theory(DisplayName = "an output type, a nullable setting and a language version are read as written or defaulted")]
    [InlineData("OutputType=WinExe", "// kind=WindowsApplication")]
    [InlineData("OutputType=Library", "// kind=DynamicallyLinkedLibrary")]
    [InlineData("OutputType=Other", "// kind=DynamicallyLinkedLibrary")]
    [InlineData("Nullable=warnings", "// nullable=Warnings")]
    [InlineData("Nullable=Annotations", "// nullable=Annotations")]
    [InlineData("Nullable=other", "// nullable=Disable")]
    [InlineData("LangVersion=banana", "// lang=Latest")]
    [InlineData("LangVersion=", "// lang=Latest")]
    [InlineData("GenerateDocumentationFile=false", "// doc=None")]
    [InlineData("AllowUnsafeBlocks=no", "// unsafe=False")]
    [InlineData("AssemblyName=", "// name=ApiLitePreCompile")]
    public void An_option_is_read_as_written_or_defaulted(string option, string line)
    {
        using var work = new Work();

        var (exit, _) = Execute(work, "public class A { }\n", new ProbeGenerator(), option);

        Assert.Equal(0, exit);
        Assert.Contains(line + "\n", Normal(Probe(work)));
    }

    [Fact(DisplayName = "only ApiLite and JsonLite options reach the generators, never the stand-down or probe key")]
    public void Only_the_forwarded_options_reach_the_generators()
    {
        using var work = new Work();
        var file = work.Write("options.txt", "ApiLiteFromFile=file\n=nokey\nnoequals\nJsonLiteFromFile=json\n");
        var keys = new[]
        {
            "ApiLiteA", "JsonLiteB", "ApiLitePreCompile", "ApiLiteRunnerProbe", "Other", "apilitelower",
            "ApiLiteFromFile", "JsonLiteFromFile", "ApiLiteTwice",
        };

        var (exit, _) = Execute(
            work, "public class A { }\n", new ProbeGenerator(keys),
            "ApiLiteA=1", "JsonLiteB=2", "ApiLitePreCompile=true", "ApiLiteRunnerProbe=/x", "Other=3", "apilitelower=4",
            "@" + file, "@" + work.At("absent.txt"), "ApiLiteTwice=first", "ApiLiteTwice=second");

        Assert.Equal(0, exit);
        var probe = Normal(Probe(work));
        Assert.Contains("// ApiLiteA=1\n", probe);
        Assert.Contains("// JsonLiteB=2\n", probe);
        Assert.Contains("// ApiLitePreCompile=<none>\n", probe);
        Assert.Contains("// ApiLiteRunnerProbe=<none>\n", probe);
        Assert.Contains("// Other=<none>\n", probe);
        Assert.Contains("// apilitelower=<none>\n", probe);
        Assert.Contains("// ApiLiteFromFile=file\n", probe);
        Assert.Contains("// JsonLiteFromFile=json\n", probe);
        Assert.Contains("// ApiLiteTwice=second\n", probe);
    }

    [Fact(DisplayName = "a warning keeps the run going and an error stops it; info and hidden are not written")]
    public void Diagnostics_are_written_in_the_msbuild_form()
    {
        using var work = new Work();
        var source = "\n  public class A { }\n";

        var warned = Execute(work, source, new DiagnosticsGenerator());
        var failed = Execute(work, source + "// fail\n", new DiagnosticsGenerator());

        var file = work.At("S.cs");
        Assert.Equal(0, warned.Exit);
        Assert.Equal(
            $"{file}(2,3): warning DIAGW: message of DIAGW\nApiLiteRunner : warning DIAGN: message of DIAGN\n"
            + $"ApiLiteRunner : 1 generated file(s) in {work.Out}\n", Normal(warned.Text));
        Assert.Equal(1, failed.Exit);
        Assert.Contains($"{file}(2,3): error DIAGE: message of DIAGE\n", Normal(failed.Text));
        Assert.DoesNotContain("DIAGI", failed.Text);
        Assert.DoesNotContain("DIAGH", failed.Text);
        Assert.DoesNotContain("generated file(s)", failed.Text);
    }

    [Fact(DisplayName = "a changed file is rewritten, written with a BOM, and a text without an encoding is refused")]
    public void A_changed_file_is_rewritten()
    {
        using var work = new Work();
        var (sources, refs) = work.Inputs("public class A { }\n");
        var args = new[] { work.Out, sources, refs };
        var path = Path.Combine(work.Out, typeof(FixedGenerator).FullName!, "F.g.cs");

        Execute(args, new FixedGenerator("F.g.cs", () => SourceText.From("one", Encoding.UTF8)));
        var first = File.ReadAllBytes(path);
        Execute(args, new FixedGenerator("F.g.cs", () => SourceText.From("two", Encoding.UTF8)));
        var second = File.ReadAllBytes(path);
        var bare = Execute(args, new FixedGenerator("F.g.cs", () => SourceText.From("three")));

        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, first.Take(3).ToArray());
        Assert.Equal("one", Encoding.UTF8.GetString(first, 3, first.Length - 3));
        Assert.Equal("two", Encoding.UTF8.GetString(second, 3, second.Length - 3));
        Assert.Equal(1, bare.Exit);
        Assert.Contains("PRECOMPILE001", bare.Text);
        Assert.Equal(second, File.ReadAllBytes(path));
    }

    [Fact(DisplayName = "a stale file and the folders it leaves empty are removed, and an empty folder too")]
    public void Stale_files_and_empty_folders_are_removed()
    {
        using var work = new Work();
        var (sources, refs) = work.Inputs("public class A { }\n");
        var stale = Path.Combine(work.Out, "Stale", "Deep", "Old.g.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(stale)!);
        File.WriteAllText(stale, "old");
        Directory.CreateDirectory(Path.Combine(work.Out, "Empty"));

        var (exit, _) = Execute(
            [work.Out, sources, refs], new FixedGenerator("F.g.cs", () => SourceText.From("one", Encoding.UTF8)));

        Assert.Equal(0, exit);
        Assert.Equal(
            [Path.Combine(work.Out, typeof(FixedGenerator).FullName!, "F.g.cs")],
            Directory.GetFiles(work.Out, "*", SearchOption.AllDirectories));
        Assert.Equal(
            [Path.Combine(work.Out, typeof(FixedGenerator).FullName!)],
            Directory.GetDirectories(work.Out, "*", SearchOption.AllDirectories));
    }

    [Fact(DisplayName = "the default generators are the eight the package ships, in their order")]
    public void The_default_generators_are_the_shipped_eight()
    {
        var names = Neemle.ApiLite.Runner.Runner.DefaultGenerators().Select(g => g.GetGeneratorType().Name).ToArray();

        Assert.Equal(
            ["ApiGenerator", "McpToolGenerator", "OpenApiGenerator", "ValidationGenerator", "RegistrationGenerator",
             "JsonCodecGenerator", "SeenMembersGenerator", "ProtocolGenerator"],
            names);
    }
}
