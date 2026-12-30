using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using Neemle.ApiLite.Tests.AuthFixtures;

namespace Neemle.ApiLite.Tests;

internal static class ModelMcpRun
{
    internal const string Head = """
        namespace Mm
        {
            public sealed record Thing(Guid Id, string Name);

            public static class ThingView
            {
                public static string Render(Thing thing) => thing.Name;
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            public sealed class MmJson() : System.Text.Json.Serialization.JsonSerializerContext(null)
            {
                public static MmJson Default { get; } = new();

                protected override System.Text.Json.JsonSerializerOptions? GeneratedSerializerOptions => null;

                public override System.Text.Json.Serialization.Metadata.JsonTypeInfo? GetTypeInfo(Type type) => null;

                public System.Text.Json.Serialization.Metadata.JsonTypeInfo<Thing> Thing =>
                    (System.Text.Json.Serialization.Metadata.JsonTypeInfo<Thing>)
                        System.Text.Json.JsonSerializerOptions.Default.GetTypeInfo(typeof(Thing));
            }

            public static class Act
            {
                public static int Ran;

                public static Task<Outcome<Thing>> Run()
                {
                    Ran++;
                    return Task.FromResult(Outcome<Thing>.Ok(new Thing(Guid.Empty, "ran")));
                }
            }

            [McpToolHost]
            public partial class MmHost : McpHost;

        """;

    internal const string Tool = "View = typeof(ThingView), Serialized = typeof(MmJson)";

    internal static string Tools(string classes) =>
        Head + "\n" + classes + "\n}\n";

    internal const string Host = "public partial class MmHost : McpHost;";

    internal static string Free(string classes, string host = Host) =>
        ModelRestHosts.Usings + Tools(classes).Replace(Host, host, StringComparison.Ordinal);

    internal static string Source(string tools, string declarations, string types) =>
        ModelRestHosts.Usings + declarations + "\n" + types + "\n" + Tools(tools);

    internal sealed record Built(
        Assembly Assembly, ApiLiteMcpHostRegistration Registration, string Tools, string RegistrationText,
        Diagnostic[] Diagnostics);

    internal static Built Compile(string source, bool loaded = false, params IIncrementalGenerator[] also) =>
        Compile(source, loaded, "Mm" + Guid.NewGuid().ToString("N"), also);

    // The same, not loaded, over a source that is meant not to compile.
    internal static Built Compile(string source, GeneratorCompileHarness.Uncompilable doesNotCompile) =>
        Ran(FixtureOf("Mm" + Guid.NewGuid().ToString("N"), source, doesNotCompile), false, []);

    // The same, loaded, under build properties of the consuming project.
    internal static Built Compile(string source, BuildProperties properties, params IIncrementalGenerator[] also) =>
        Compile(source, true, "Mm" + Guid.NewGuid().ToString("N"), also, properties);

    private static Built Compile(
        string source, bool loaded, string name, IIncrementalGenerator[] also, BuildProperties? properties = null) =>
        Ran(FixtureOf(name, source, null), loaded, also, properties);

    private static CSharpCompilation FixtureOf(
        string name, string source, GeneratorCompileHarness.Uncompilable? doesNotCompile)
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.UnitTests.dll" }
                .Select(f => Path.Combine(AppContext.BaseDirectory, f)));
        return GeneratorCompileHarness.Compile(name, source, references, doesNotCompile, uniqueName: false);
    }

    private static Built Ran(
        CSharpCompilation fixture, bool loaded, IIncrementalGenerator[] also, BuildProperties? properties = null)
    {
        IIncrementalGenerator[] generators = [new McpToolGenerator(), new RegistrationGenerator(), .. also];
        var run = GeneratorCompileHarness.Run(fixture, properties ?? BuildProperties.None, generators);
        var tools = run.Text("ApiLite.McpTools.g.cs");
        var registrationText = run.Text(RegistrationGenerator.McpHint);
        if (!loaded) return new Built(null!, null!, tools, registrationText, [.. run.Diagnostics]);

        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var assembly = GeneratedFixture.Load(run);
        var registration = Assert.Single(ApiLiteRegistry.McpHosts, h => h.Assembly == assembly.GetName().Name);
        return new Built(assembly, registration, tools, registrationText, [.. run.Diagnostics]);
    }

    internal static string[] Ids(Built built) =>
        [.. built.Diagnostics.Select(d => d.Id).Where(i => i.StartsWith("APILITE", StringComparison.Ordinal))
            .Distinct().Order(StringComparer.Ordinal)];

    internal static Diagnostic Only(Built built, string id) => Assert.Single(built.Diagnostics, d => d.Id == id);

    internal static string Message(Built built, string id) =>
        Only(built, id).GetMessage(System.Globalization.CultureInfo.InvariantCulture);

    internal static string Wrapper(Built built, string tool) =>
        McpSecurityHarness.Wrapper(built.Tools, McpToolGenerator.MethodName(tool));

    internal sealed class Session
    {
        private readonly ServiceProvider _provider;
        private readonly Built _built;

        internal Session(Built built, bool authorizer = true)
        {
            _built = built;
            var services = new ServiceCollection();
            if (built.Assembly.GetType("MmAccess") is { } access) services.AddSingleton(access);
            // The declared denial audit: a call refused for want of a user is handed to it (APIL-137).
            if (built.Assembly.GetType("MmAudit") is { } audit) services.AddSingleton(audit);
            if (authorizer && built.Assembly.GetType("MmAuthorizer") is { } authorizerType)
                services.AddSingleton(typeof(IAuthorizer), authorizerType);
            _provider = services.BuildServiceProvider();
        }

        internal List<string> Calls => (List<string>)Access.GetType().GetProperty("Calls")!.GetValue(Access)!;

        internal object Access => _provider.GetRequiredService(_built.Assembly.GetType("MmAccess")!);

        internal List<string> Asked => (List<string>)_built.Assembly.GetType("MmAuthorizer")!
            .GetField("Asked")!.GetValue(null)!;

        internal HashSet<string> Denied => (HashSet<string>)Access.GetType().GetProperty("Denied")!.GetValue(Access)!;

        internal void Set(string property, object? value) =>
            Access.GetType().GetProperty(property)!.SetValue(Access, value);

        internal int Ran
        {
            get => _built.Assembly.RunCount("Mm.Act", "Ran");
            set => _built.Assembly.GetType("Mm.Act")!.GetField("Ran")!.SetValue(null, value);
        }

        internal McpSecurityHarness.Answer Call(string tool, string arguments, bool anonymous = false)
        {
            var caller = anonymous ? null : Guid.NewGuid().ToString();
            using var request = JsonDocument.Parse(McpCallBody.Of(tool, arguments));
            var wire = _built.Registration.Create(_provider)
                .AnswerAsync(
                    "tools/call", request.RootElement.Clone(), "2", new McpCaller(caller), _provider,
                    new ApiLiteOptions())
                .GetAwaiter().GetResult();
            return McpSecurityHarness.Read(wire);
        }
    }

}
