using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class GateBuilds
{
    private static readonly ConcurrentDictionary<string, Lazy<GateBuild>> Cache = new(StringComparer.Ordinal);

    private static readonly string[] Declarations =
        ["ApiLiteModel", "ApiLiteGate", "ApiLiteFacts", "ApiLiteDenialAudit", "ApiLiteWriteAudit"];

    internal static GateBuild Rest(HostShape shape, string form = "") =>
        Cached("Rest", shape, form, Source(shape, form, false), false);

    internal static GateBuild Mcp(HostShape shape, string form = "") =>
        Cached("Mcp", shape, form, Source(shape, form, true), false);

    internal static GateBuild WithoutDeclarations(HostShape shape, bool mcp) =>
        Cached(mcp ? "Mcp" : "Rest", shape, "Stripped", Source(shape, "", mcp), true);

    internal static string Source(HostShape shape, string form, bool mcp) => (form, mcp) switch
    {
        ("bare", false) => BareSource.Rest(shape),
        ("bare", true) => BareSource.Mcp(shape),
        (_, false) => HostSource.Rest(shape, form == "keyed"),
        (_, true) => HostSource.Mcp(shape, form == "keyed"),
    };

    internal static GeneratorCompileHarness.Outcome Run(string name, string source, bool mcp)
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.Tests.dll", "Neemle.JsonLite.Runtime.dll" }
                .Select(file => Path.Combine(AppContext.BaseDirectory, file)));
        IIncrementalGenerator[] generators = mcp
            ? [new McpToolGenerator(), new RegistrationGenerator()]
            : [new ApiGenerator(), new OpenApiGenerator(), new RegistrationGenerator()];
        return GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(name, source, references, uniqueName: false), generators);
    }

    internal static GeneratorCompileHarness.Outcome RunAll(
        string name, string source, GeneratorCompileHarness.Uncompilable? doesNotCompile = null)
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.Tests.dll", "Neemle.JsonLite.Runtime.dll" }
                .Select(file => Path.Combine(AppContext.BaseDirectory, file)));
        return GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                name, source, references, uniqueName: false, doesNotCompile: doesNotCompile),
            new ApiGenerator(), new OpenApiGenerator(), new McpToolGenerator(), new RegistrationGenerator());
    }

    internal static IReadOnlyDictionary<string, string> Generated(GeneratorCompileHarness.Outcome run) =>
        run.Result.Results.SelectMany(r => r.GeneratedSources)
            .ToDictionary(s => s.HintName, s => s.SourceText.ToString(), StringComparer.Ordinal);

    internal static GateBuild Compile(string name, HostShape shape, string source, bool mcp, bool stripped = false)
    {
        var run = Run(name, source, mcp);
        EndpointRuntimeHarness.AssertNoErrors("generator " + name, run.Diagnostics);
        var assembly = Load(stripped ? Stripped(run) : run.Output);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        var registration = mcp ? ApiLiteRegistry.McpHosts.Single(h => h.Assembly == name) : null;
        return new GateBuild(shape, assembly, Generated(run), registration);
    }

    private static Assembly Load(Compilation compilation)
    {
        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        Assert.True(emit.Success, string.Join(" | ", emit.Diagnostics.Select(d => d.ToString())));
        return Assembly.Load(stream.ToArray());
    }

    private static Compilation Stripped(GeneratorCompileHarness.Outcome run)
    {
        var compilation = run.Output;
        foreach (var tree in compilation.SyntaxTrees.Where(t => t.FilePath.Length == 0))
            compilation = compilation.ReplaceSyntaxTree(
                tree, tree.WithRootAndOptions(Without(tree.GetRoot()), tree.Options));
        return compilation;
    }

    private static SyntaxNode Without(SyntaxNode root) =>
        root.RemoveNodes(
            root.DescendantNodes().OfType<AttributeListSyntax>().Where(IsDeclaration),
            SyntaxRemoveOptions.KeepNoTrivia)!;

    private static bool IsDeclaration(AttributeListSyntax list) =>
        list.Target?.Identifier.Text == "assembly"
        && list.Attributes.Any(a => Declarations.Any(d => a.Name.ToString().StartsWith(d, StringComparison.Ordinal)));

    private static GateBuild Cached(string surface, HostShape shape, string form, string source, bool stripped)
    {
        var name = "Gate" + shape.Key + surface + form;
        return Cache.GetOrAdd(name, _ => new Lazy<GateBuild>(
            () => Compile(name, shape, source, surface == "Mcp", stripped),
            LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }
}
