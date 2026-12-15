using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class PlacementRun
{
    private const string Contracts = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace K;

        public static class Log { public static readonly List<string> Asked = []; }

        public sealed class Access
        {
            public Task<bool> Reach(Guid caller, Guid id) => Ask("reach", true);
            public Task<bool> Keep(Guid caller, Guid id) => Ask("keep", false);
            public Task<bool> Other(Guid caller, Guid id) => Ask("other", false);

            public Task<Guid?> TenantOf(Guid id)
            {
                Log.Asked.Add("parent");
                return Task.FromResult<Guid?>(id);
            }

            private static Task<bool> Ask(string question, bool answer)
            {
                Log.Asked.Add(question);
                return Task.FromResult(answer);
            }
        }

        [AttributeUsage(AttributeTargets.All, AllowMultiple = true)]
        public class KeepAttribute : Attribute { }

        [AttributeUsage(AttributeTargets.All)]
        public class OtherAttribute : Attribute { }

        public sealed class Authorizer : IAuthorizer
        {
            public Task<bool> HasPermissionAsync(string userId, string permission)
            {
                Log.Asked.Add("permission:" + permission);
                return Task.FromResult(false);
            }
        }

        public sealed record Thing(string Name);

        public static class View { public static string Render(Thing thing) => thing.Name; }

        [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
        public sealed class Json() : System.Text.Json.Serialization.JsonSerializerContext(null)
        {
            public static Json Default { get; } = new();

            protected override System.Text.Json.JsonSerializerOptions? GeneratedSerializerOptions => null;

            public override System.Text.Json.Serialization.Metadata.JsonTypeInfo? GetTypeInfo(Type type) => null;

            public System.Text.Json.Serialization.Metadata.JsonTypeInfo<Thing> Thing =>
                (System.Text.Json.Serialization.Metadata.JsonTypeInfo<Thing>)
                    System.Text.Json.JsonSerializerOptions.Default.GetTypeInfo(typeof(Thing));
        }
        """;

    internal const string Model = """
        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(K.Access), Reach = "Reach")]

        """;

    internal const string Gates = """
        [assembly: ApiLiteGate(typeof(K.KeepAttribute), Model = "tenantId", Method = "Keep")]
        [assembly: ApiLiteGate(typeof(K.OtherAttribute), Model = "tenantId", Method = "Other")]

        """;

    internal const string Usings = ModelRestHosts.Usings + "using K;\n";

    internal sealed record Unit(string Name, byte[] Image, string[] Errors, Unit[] References)
    {
        internal MetadataReference Reference => MetadataReference.CreateFromImage(Image);

        internal IEnumerable<Unit> Closure() => References.SelectMany(r => r.Closure()).Prepend(this);
    }

    private static readonly Lazy<Unit> Shared = new(() => Emit("K", Contracts, []));

    internal static Unit Kit => Shared.Value;

    internal static Unit Build(string name, string source, params Unit[] references) =>
        Emit(name, Usings + source, [Kit, .. references]);

    internal static Unit Library(string name, string source, params Unit[] references) =>
        Emit(name, Usings + source, [Kit, .. references], generate: false);

    private static Unit Emit(string name, string source, Unit[] references, bool generate = true)
    {
        var assembly = name + "_" + Guid.NewGuid().ToString("N");
        var platform = GeneratorCompileHarness.PlatformReferencesWith(
            [Path.Combine(AppContext.BaseDirectory, "Neemle.ApiLite.Runtime.dll")]);
        var closure = references.SelectMany(r => r.Closure()).DistinctBy(r => r.Name)
            .Select(r => r.Reference);
        var compilation = GeneratorCompileHarness.Compile(
            assembly, [GeneratorCompileHarness.Parse(source)], [.. platform, .. closure]);
        var (output, errors) = generate ? Generated(compilation) : (compilation, []);
        using var image = new MemoryStream();
        if (errors.Length == 0)
        {
            var emit = output.Emit(image);
            errors = Errors(emit.Diagnostics);
        }
        else
        {
            compilation.Emit(image);
        }

        return new Unit(assembly, image.ToArray(), errors, references);
    }

    private static (Compilation Output, string[] Errors) Generated(CSharpCompilation compilation)
    {
        var code = GeneratorCompileHarness.Run(
            compilation, new ApiGenerator(), new McpToolGenerator(), new JsonCodecGenerator());
        var checks = GeneratorCompileHarness.Run(compilation, new RegistrationGenerator());
        var output = code.Output.AddSyntaxTrees(checks.Output.SyntaxTrees.Where(
            t => t.FilePath.EndsWith(RegistrationGenerator.McpHint, StringComparison.Ordinal)));
        return (output, Errors([.. code.Diagnostics, .. checks.Diagnostics]));
    }

    private static string[] Errors(IEnumerable<Diagnostic> diagnostics) =>
    [
        .. diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error || d.Id == "CS8785")
            .Select(d => d.Id + ": " + d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)),
    ];

    private sealed class Context(IReadOnlyDictionary<string, Unit> units) : AssemblyLoadContext
    {
        protected override Assembly? Load(AssemblyName name) =>
            units.TryGetValue(name.Name!, out var unit) ? LoadFromStream(new MemoryStream(unit.Image)) : null;
    }

    internal sealed class Loaded
    {
        private readonly AssemblyLoadContext _context;

        internal Loaded(Unit host)
        {
            var units = host.Closure().DistinctBy(u => u.Name).ToDictionary(u => u.Name, StringComparer.Ordinal);
            _context = new Context(units);
        }

        internal Assembly Of(Unit unit) => _context.LoadFromAssemblyName(new AssemblyName(unit.Name));

        private Type KitType(string name) => Of(Kit).GetType("K." + name)!;

        internal List<string> Asked => (List<string>)KitType("Log").GetField("Asked")!.GetValue(null)!;

        private ServiceProvider Services(string? userId)
        {
            var services = EndpointRuntimeHarness.BaseServices(userId);
            services.AddSingleton(KitType("Access"));
            services.AddSingleton(typeof(IAuthorizer), KitType("Authorizer"));
            return services.BuildServiceProvider();
        }

        internal async Task<(int Status, string Text)> RestAsync(
            Unit endpoints, string route, string? userId, string query = "", string? body = null)
        {
            using var provider = Services(userId);
            var endpoint = Assert.Single(
                EndpointRuntimeHarness.Endpoints(Of(endpoints), provider),
                e => e.RoutePattern.RawText!.EndsWith(route, StringComparison.Ordinal));
            var values = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tenantId"] = "00000000-0000-0000-0000-0000000000a1",
                ["orgKey"] = "00000000-0000-0000-0000-0000000000a1",
                ["projectId"] = "00000000-0000-0000-0000-0000000000a1",
                ["userId"] = "00000000-0000-0000-0000-0000000000a1",
                ["memberId"] = "00000000-0000-0000-0000-0000000000a1",
                ["roleId"] = "00000000-0000-0000-0000-0000000000a1",
                ["group"] = "00000000-0000-0000-0000-0000000000a1",
                ["grant"] = "00000000-0000-0000-0000-0000000000a1",
            };
            var answer = await EndpointRuntimeHarness.InvokeAsync(endpoint, provider, values, context =>
            {
                context.Request.QueryString = new QueryString(query);
                if (body is null) return;
                context.Request.Method = "POST";
                context.Request.ContentType = "application/json";
                context.Request.Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(body));
                context.Request.ContentLength = context.Request.Body.Length;
            });
            return (answer.StatusCode, answer.Text);
        }

        internal async Task<McpSecurityHarness.Answer> McpAsync(
            Unit host, string tool, string arguments, string? userId)
        {
            var assembly = Of(host);
            RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
            var registration = Assert.Single(
                ApiLiteRegistry.McpHosts, h => h.Assembly == assembly.GetName().Name);
            using var provider = Services(userId);
            using var request = JsonDocument.Parse(
                $$$"""
                {"jsonrpc":"2.0","id":2,"method":"tools/call",
                "params":{"name":"{{{tool}}}","arguments":{{{arguments}}}}}
                """);
            var wire = await registration.Create(provider).AnswerAsync(
                "tools/call", request.RootElement.Clone(), "2", new McpCaller(userId), provider,
                new ApiLiteOptions());
            return McpSecurityHarness.Read(wire);
        }
    }
}
