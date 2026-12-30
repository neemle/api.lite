using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Runner;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 P2 (Runner, unit stage): the runner's bootstrap, its entry point and its options provider, called in this
// process through the Runner assembly this project references.
[Trait("Layer", "Unit")]
// Both swap the process-wide Console.Out, so the two classes run one after the other.
[Collection("ProcessConsole")]
public sealed class RunnerBootstrapTests
{
    private sealed class Folder : IDisposable
    {
        public string Path { get; }

        public Folder(string? under = null)
        {
            Path = System.IO.Path.Combine(
                under ?? System.IO.Path.GetTempPath(), "apilite-bootstrap-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string File(string name, string text)
        {
            var path = System.IO.Path.Combine(Path, name);
            System.IO.File.WriteAllText(path, text);
            return path;
        }

        public void Dispose() => Directory.Delete(Path, true);
    }

    private static string Probe(string directory) => Bootstrap.ProbeKey + "=" + directory;

    [Fact(DisplayName = "probe directories come from the arguments, an options file and the environment, once each")]
    public void Probe_directories_are_collected_once()
    {
        using var folder = new Folder();
        var file = folder.File(
            "options.txt", $"Other=1\n{Probe(folder.Path + "/a")}\n{Probe(" " + folder.Path + "/b ")}\n");
        var dot = Path.GetFullPath("relative");

        var found = Bootstrap.ProbeDirectories(
            [Probe(folder.Path + "/c"), "@" + file, "@" + folder.Path + "/absent.txt", Probe(folder.Path + "/a"),
             "plain", Probe("relative")],
            string.Join(Path.PathSeparator, folder.Path + "/d", "", folder.Path + "/c", " "));

        Assert.Equal(
            new[] { folder.Path + "/c", folder.Path + "/a", folder.Path + "/b", dot, folder.Path + "/d" }, found);
        Assert.Empty(Bootstrap.ProbeDirectories([], null));
        Assert.Empty(Bootstrap.ProbeDirectories(["--self-test", "@nothing"], ""));
        Assert.Equal("ApiLiteRunnerProbe", Bootstrap.ProbeKey);
    }

    [Fact(DisplayName = "an empty probe value names no directory and does not stop the runner")]
    public void An_empty_probe_value_is_skipped()
    {
        var found = Bootstrap.ProbeDirectories([Bootstrap.ProbeKey + "=", Bootstrap.ProbeKey + "=   "], null);

        Assert.Empty(found);
    }

    [Fact(DisplayName = "an assembly nothing else resolves is loaded from the first probe directory that holds it")]
    public void An_unresolved_assembly_is_loaded_from_a_probe_directory()
    {
        // The probed assembly stays loaded for the life of the process, and other tests list the loaded assemblies'
        // files as references, so its folder is kept below the test output and never deleted here.
        var folder = new Folder(AppContext.BaseDirectory);
        using var other = new Folder();
        var name = "ProbedFake" + Guid.NewGuid().ToString("N");
        var compilation = GeneratorCompileHarness.Compiles(CSharpCompilation.Create(
            name, [CSharpSyntaxTree.ParseText("public class Probed { }")],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)));
        Assert.True(compilation.Emit(System.IO.Path.Combine(folder.Path, name + ".dll")).Success);

        Bootstrap.Install([other.Path, folder.Path]);
        var loaded = AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName(name));
        var absent = "Absent" + Guid.NewGuid().ToString("N");

        Assert.Equal(name, loaded.GetName().Name);
        Assert.Throws<FileNotFoundException>(
            () => AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName(absent)));
    }

    [Fact(DisplayName = "a file that cannot be found or loaded names its assembly, anything else names none")]
    public void An_unresolved_error_names_its_assembly()
    {
        Assert.True(Bootstrap.IsUnresolved(new FileNotFoundException("not found", "a.dll"), out var a));
        Assert.Equal("a.dll", a);
        Assert.True(Bootstrap.IsUnresolved(new FileNotFoundException("no name"), out var b));
        Assert.Equal("no name", b);
        Assert.True(Bootstrap.IsUnresolved(new FileLoadException("not loaded", "c.dll"), out var c));
        Assert.Equal("c.dll", c);
        Assert.True(Bootstrap.IsUnresolved(new FileLoadException("no name"), out var d));
        Assert.Equal("no name", d);
        Assert.False(Bootstrap.IsUnresolved(new InvalidOperationException("x"), out var e));
        Assert.Equal("", e);
    }

    [Fact(DisplayName = "the unresolved message names the assembly and the directories probed, or none")]
    public void The_unresolved_message_names_the_probes()
    {
        var none = Bootstrap.Unresolved("X, Version=1.0.0.0", []);
        var some = Bootstrap.Unresolved("X", ["/p", "/q"]);

        Assert.StartsWith(
            "ApiLiteRunner : error PRECOMPILE006: cannot load X, Version=1.0.0.0; probed no directory. ", none);
        Assert.StartsWith("ApiLiteRunner : error PRECOMPILE006: cannot load X; probed /p, /q. ", some);
        Assert.Contains("Neemle.JsonLite dependencies of Neemle.ApiLite restorable", some);
    }

    private static (int Exit, string Text) RunMain(params string[] args)
    {
        var original = Console.Out;
        var writer = new StringWriter();
        Console.SetOut(writer);
        try { return (Neemle.ApiLite.Runner.Program.Main(args), writer.ToString()); }
        finally { Console.SetOut(original); }
    }

    [Fact(DisplayName = "the entry point answers a usage error, an unresolved file and the self-test")]
    public void The_entry_point_runs_the_runner()
    {
        using var folder = new Folder();
        var missing = System.IO.Path.Combine(folder.Path, "missing-sources.txt");

        var usage = RunMain();
        var unresolved = RunMain(folder.Path, missing, folder.File("refs.txt", ""), Probe(folder.Path));
        var selfTest = RunMain("--self-test");

        Assert.Equal(2, usage.Exit);
        Assert.Contains("PRECOMPILE000", usage.Text);
        Assert.Equal(1, unresolved.Exit);
        Assert.Contains($"PRECOMPILE006: cannot load {missing}; probed {folder.Path}.", unresolved.Text);
        Assert.Equal(0, selfTest.Exit);
        Assert.Contains("Neemle.ApiLite.Runner self-test PASS", selfTest.Text);
        Assert.DoesNotContain("SELF-TEST FAIL", selfTest.Text);
        Assert.Equal("APILITE_RUNNER_PROBE", Neemle.ApiLite.Runner.Program.ProbeEnvironment);
    }

    private static Assembly RunnerAssembly() => typeof(Neemle.ApiLite.Runner.Runner).Assembly;

    private static object Provider(IReadOnlyDictionary<string, string> properties) =>
        Activator.CreateInstance(
            RunnerAssembly().GetType("Neemle.ApiLite.Runner.GlobalOptionsProvider")!, properties)!;

    [Fact(DisplayName = "the options provider answers a build property by name, and the same options for every input")]
    public void The_options_provider_answers_build_properties()
    {
        var provider = (Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptionsProvider)Provider(
            new Dictionary<string, string> { ["ApiLiteX"] = "1" });
        var tree = CSharpSyntaxTree.ParseText("class A { }");

        Assert.True(provider.GlobalOptions.TryGetValue("build_property.ApiLiteX", out var value));
        Assert.Equal("1", value);
        Assert.False(provider.GlobalOptions.TryGetValue("build_property.ApiLiteY", out value));
        Assert.Null(value);
        Assert.False(provider.GlobalOptions.TryGetValue("ApiLiteX", out value));
        Assert.Null(value);
        Assert.Same(provider.GlobalOptions, provider.GetOptions(tree));
        Assert.Same(provider.GlobalOptions, provider.GetOptions((AdditionalText)null!));
    }

    [Theory(DisplayName = "an ApiLite or JsonLite option is forwarded, but not the stand-down key or the probe key")]
    [InlineData("ApiLiteX", true)]
    [InlineData("JsonLiteY", true)]
    [InlineData("ApiLite", true)]
    [InlineData("ApiLitePreCompile", false)]
    [InlineData("ApiLitePRECOMPILE", false)]
    [InlineData("ApiLiteRunnerProbe", false)]
    [InlineData("ApiLiterunnerprobe", false)]
    [InlineData("apiliterunnerprobe", false)]
    [InlineData("apilitex", false)]
    [InlineData("Other", false)]
    [InlineData("", false)]
    public void Forwarding_follows_the_key(string key, bool forwarded)
    {
        var type = RunnerAssembly().GetType("Neemle.ApiLite.Runner.GlobalOptionsProvider")!;

        var result = type.GetMethod("Forwards", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [key]);

        Assert.Equal(forwarded, result);
    }
}
