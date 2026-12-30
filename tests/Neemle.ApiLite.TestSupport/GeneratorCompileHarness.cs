using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class GeneratorCompileHarness
{
    private static readonly string[] PlatformPaths =
    [
        .. (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator)
            .Where(p => p.Length > 0)
    ];

    private static readonly string[] ShippedAssemblyFiles =
        ["Neemle.ApiLite.Runtime.dll", "Neemle.JsonLite.Runtime.dll", "Neemle.ApiLite.Tests.dll"];

    public sealed record Outcome(Compilation Output, ImmutableArray<Diagnostic> Diagnostics, GeneratorDriverRunResult Result)
    {
        public string Text(string fileSuffix) => string.Concat(Output.SyntaxTrees
            .Where(t => t.FilePath.EndsWith(fileSuffix, StringComparison.Ordinal))
            .Select(t => t.ToString()));
    }

    // A fixture meant not to compile: why, and the errors it is meant to have. Each entry is looked for in
    // "CSxxxx message", so an error that no entry names still fails.
    public sealed record Uncompilable(string Why, params string[] Errors);

    private static readonly ConditionalWeakTable<Compilation, Compilation> Checked = [];

    // Every fixture compiles as given. Two things only may be absent from it, both written by a generator: a member
    // whose name begins with Generated, and the body System.Text.Json's generator gives a JsonSerializerContext, which
    // no input compilation here has had run over it. A compilation is checked once, where it is first seen.
    public static void MustCompile(Compilation fixture, Uncompilable? meant = null)
    {
        if (Checked.TryGetValue(fixture, out _)) return;
        var errors = fixture.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.Id + " " + d.GetMessage())
            .Where(error => !error.Contains("'Generated", StringComparison.Ordinal)
                && !LeftToStj(error)
                && meant?.Errors.Any(named => error.Contains(named, StringComparison.Ordinal)) != true)
            .ToArray();
        Assert.True(errors.Length == 0, "the fixture does not compile: " + string.Join(" | ", errors));
        Checked.AddOrUpdate(fixture, fixture);
    }

    private static bool LeftToStj(string error) =>
        (error.StartsWith("CS0534", StringComparison.Ordinal) || error.StartsWith("CS7036", StringComparison.Ordinal))
        && error.Contains("JsonSerializerContext.", StringComparison.Ordinal);

    // The same check, in line, for a compilation a test makes or edits itself.
    public static T Compiles<T>(T fixture, Uncompilable? meant = null) where T : Compilation
    {
        MustCompile(fixture, meant);
        return fixture;
    }

    public static MetadataReference[] PlatformReferences(Func<string, bool>? exclude = null) =>
    [
        .. PlatformPaths
            .Where(p => exclude is null || !exclude(p))
            .Select(p => (MetadataReference)TestMetadataCache.FromFile(p))
    ];

    public static MetadataReference[] FrameworkReferences(bool systemTextJson = true, bool dependencyInjection = false)
    {
        var chosen = PlatformPaths
            .Where(p =>
            {
                var name = Path.GetFileName(p);
                if (!systemTextJson && name.StartsWith("System.Text.Json", StringComparison.Ordinal)) return false;
                return name.StartsWith("System.", StringComparison.Ordinal)
                    || (dependencyInjection
                        && name.StartsWith("Microsoft.Extensions.DependencyInjection", StringComparison.Ordinal))
                    || name is "netstandard.dll" or "mscorlib.dll";
            })
            .Select(p => (MetadataReference)TestMetadataCache.FromFile(p))
            .ToArray();

        Assert.True(chosen.Length > 0,
            "no framework references were resolved, so the fixture would not compile and every verdict below "
            + "would be vacuous");
        return chosen;
    }

    public static MetadataReference[] ShippedReferences()
    {
        var references = FrameworkReferences().ToList();

        foreach (var name in ShippedAssemblyFiles)
        {
            var path = Path.Combine(AppContext.BaseDirectory, name);
            Assert.True(File.Exists(path),
                $"{name} is not beside the test assembly, so this fixture would compile against a stub instead of "
                + "the shipped code and every verdict here would be about the stub");
            references.Add(TestMetadataCache.FromFile(path));
        }

        return [.. references];
    }

    // The shipped references and ASP.NET, for a fixture whose actions answer IResult.
    public static MetadataReference[] WebReferences() =>
    [
        .. ShippedReferences(),
        .. PlatformReferences(
            path => !Path.GetFileName(path).StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal))
    ];

    public static MetadataReference[] PlatformReferencesWith(IEnumerable<string> required, string? except = null)
    {
        var requiredPaths = required.ToArray();
        var paths = PlatformPaths.Concat(requiredPaths)
            .Where(p => p.Length > 0)
            .Where(p => p != except)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray();

        foreach (var path in requiredPaths.Where(p => p != except)) Assert.Contains(path, paths);
        return [.. paths.Select(p => (MetadataReference)TestMetadataCache.FromFile(p))];
    }

    public static MetadataReference[] LoadedAssemblyReferences() =>
    [
        .. AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
            .Select(a => (MetadataReference)TestMetadataCache.FromFile(a.Location))
    ];

    // The bytes of a compilation that must emit; a failure names why and the diagnostics.
    public static byte[] Image(Compilation library, string why = "")
    {
        using var stream = new MemoryStream();
        var emit = library.Emit(stream);
        Assert.True(emit.Success, why + string.Join(" | ", emit.Diagnostics.Select(d => d.ToString())));
        return stream.ToArray();
    }

    public static MetadataReference ImageReference(CSharpCompilation library) => ImageReference(library, "");

    public static MetadataReference ImageReference(Compilation library, string why = "") =>
        MetadataReference.CreateFromImage(Image(library, why));

    public static string Flat(string generated) => System.Text.RegularExpressions.Regex.Replace(generated, @"\s+", " ");

    // The text with all its white space removed.
    public static string Unspaced(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\s+", "");

    public static SyntaxTree Parse(string source, CSharpParseOptions? options = null, string path = "") =>
        CSharpSyntaxTree.ParseText(source, options ?? new CSharpParseOptions(LanguageVersion.Latest), path);

    public static CSharpCompilation Compile(
        string assemblyName,
        IEnumerable<SyntaxTree> trees,
        IEnumerable<MetadataReference> references,
        bool nullable = true,
        Uncompilable? doesNotCompile = null)
    {
        var compilation = CSharpCompilation.Create(
            assemblyName,
            trees,
            references,
            nullable
                ? new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)
                : new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        MustCompile(compilation, doesNotCompile);
        return compilation;
    }

    public static CSharpCompilation Compile(
        string assemblyName,
        string source,
        IEnumerable<MetadataReference> references,
        bool nullable = true,
        bool uniqueName = true,
        CSharpParseOptions? parseOptions = null) =>
        Compile(Named(assemblyName, uniqueName), [Parse(source, parseOptions)], references, nullable);

    // The same for a source that is meant not to compile, or may be: the errors it is meant to have are named.
    public static CSharpCompilation Compile(
        string assemblyName,
        string source,
        IEnumerable<MetadataReference> references,
        Uncompilable? doesNotCompile,
        bool uniqueName = true) =>
        Compile(
            Named(assemblyName, uniqueName), [Parse(source)], references, doesNotCompile: doesNotCompile);

    private static string Named(string assemblyName, bool unique) =>
        unique ? assemblyName + "_" + Guid.NewGuid().ToString("N") : assemblyName;

    public static Outcome Run(CSharpCompilation compilation, params IIncrementalGenerator[] generators) =>
        Run(compilation, null, BuildProperties.None, generators);

    public static Outcome Run(
        CSharpCompilation compilation, CSharpParseOptions? parseOptions, params IIncrementalGenerator[] generators) =>
        Run(compilation, parseOptions, BuildProperties.None, generators);

    public static Outcome Run(
        CSharpCompilation compilation, BuildProperties properties, params IIncrementalGenerator[] generators) =>
        Run(compilation, null, properties, generators);

    public static Outcome Run(
        CSharpCompilation compilation, CSharpParseOptions? parseOptions, BuildProperties properties,
        params IIncrementalGenerator[] generators)
    {
        MustCompile(compilation);
        var driver = NewDriver(parseOptions, properties, generators)
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        var result = driver.GetRunResult();
        McpEmissionScan.Check(result);
        return new Outcome(output, diagnostics, result);
    }

    public static GeneratorDriver NewDriver(params IIncrementalGenerator[] generators) =>
        NewDriver(null, BuildProperties.None, generators);

    public static GeneratorDriver NewDriver(BuildProperties properties, params IIncrementalGenerator[] generators) =>
        NewDriver(null, properties, generators);

    public static GeneratorDriver NewDriver(
        CSharpParseOptions? parseOptions, BuildProperties properties, params IIncrementalGenerator[] generators) =>
        CSharpGeneratorDriver.Create(
            generators.Select(g => g.AsSourceGenerator()),
            parseOptions: parseOptions,
            optionsProvider: properties);

    public static Assembly EmitAndLoad(Outcome outcome)
    {
        using var stream = new MemoryStream();
        var emit = outcome.Output.Emit(stream);
        Assert.True(emit.Success, string.Join(" | ", emit.Diagnostics.Select(d => d.ToString())));
        return Assembly.Load(stream.ToArray());
    }

    public static (Diagnostic[] Diagnostics, string Generated) Generate(
        CSharpCompilation compilation, string generatedFileSuffix, IIncrementalGenerator generator)
    {
        var run = Run(compilation, generator);
        return ([.. run.Diagnostics], run.Text(generatedFileSuffix));
    }
}
