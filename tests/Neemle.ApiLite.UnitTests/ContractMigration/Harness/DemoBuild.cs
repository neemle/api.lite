using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// The demo of this repository (demo/Items.cs, demo/Fields.cs, demo/Auth.cs) compiled in the unit harness the way its
// project compiles it: the sources are read from the tree, the implicit usings of the web SDK are spelled out, and
// every generator the package ships runs over them. The goldens of DemoFormTests are taken from this build.
internal static class DemoBuild
{
    private const string AssemblyName = "ApiLiteDemo";

    private static readonly string[] Files = ["demo/Items.cs", "demo/Fields.cs", "demo/Auth.cs"];

    private const string ImplicitUsings = """
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using System.Net.Http;
        global using System.Net.Http.Json;
        global using System.Threading;
        global using System.Threading.Tasks;
        global using Microsoft.AspNetCore.Builder;
        global using Microsoft.AspNetCore.Hosting;
        global using Microsoft.AspNetCore.Http;
        global using Microsoft.AspNetCore.Routing;
        global using Microsoft.Extensions.Configuration;
        global using Microsoft.Extensions.DependencyInjection;
        global using Microsoft.Extensions.Hosting;
        global using Microsoft.Extensions.Logging;
        """;

    internal sealed record Built(
        IReadOnlyDictionary<string, string> Generated, ImmutableArray<Diagnostic> Diagnostics, Assembly Assembly,
        ApiLiteMcpHostRegistration Registration);

    // The demo assembly keeps its real name, because the generated classes are named after it; it is therefore
    // compiled and loaded once for the process.
    private static readonly Lazy<Built> Once = new(Compile, LazyThreadSafetyMode.ExecutionAndPublication);

    internal static Built Demo => Once.Value;

    // The text of one demo source as the tree holds it.
    internal static string Source(string file) => File.ReadAllText(LibraryTree.Path(file.Split('/')));

    internal static string Hash(string text) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    private static Built Compile()
    {
        var run = Generate(Files.Select(f => (f, Source(f))));
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var assembly = GeneratedFixture.Load(run);
        var registration = Assert.Single(ApiLiteRegistry.McpHosts, h => h.Assembly == AssemblyName);
        return new Built(Generated(run), run.Diagnostics, assembly, registration);
    }

    // The generators over the given demo sources: a compile that is never loaded, for the rows that change a source.
    internal static GeneratorCompileHarness.Outcome Generate(
        IEnumerable<(string Path, string Text)> sources, GeneratorCompileHarness.Uncompilable? doesNotCompile = null)
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.JsonLite.Runtime.dll" }
                .Select(f => System.IO.Path.Combine(AppContext.BaseDirectory, f)));
        var trees = sources.Select(s => GeneratorCompileHarness.Parse(s.Text, null, s.Path))
            .Append(GeneratorCompileHarness.Parse(ImplicitUsings, null, "ImplicitUsings.g.cs"));
        return GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(AssemblyName, trees, references, doesNotCompile: doesNotCompile),
            new ApiGenerator(), new JsonCodecGenerator(), new McpToolGenerator(), new OpenApiGenerator(),
            new RegistrationGenerator(), new ValidationGenerator(), new SeenMembersGenerator());
    }

    internal static IReadOnlyDictionary<string, string> Generated(GeneratorCompileHarness.Outcome run) =>
        run.Result.Results.SelectMany(r => r.GeneratedSources)
            .ToDictionary(s => s.HintName, s => s.SourceText.ToString(), StringComparer.Ordinal);

    // tools/list as /mcp serves it to an anonymous caller.
    internal static string ToolsList(Built built)
    {
        var provider = new ServiceCollection().BuildServiceProvider();
        using var request = JsonDocument.Parse("""{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""");
        return built.Registration.Create(provider)
            .AnswerAsync(
                "tools/list", request.RootElement.Clone(), "1", new McpCaller(null), provider, new ApiLiteOptions())
            .GetAwaiter().GetResult();
    }
}
