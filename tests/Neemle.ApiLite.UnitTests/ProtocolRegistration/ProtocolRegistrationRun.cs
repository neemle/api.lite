using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class ProtocolRegistrationRun
{
    internal const string Grpc = "ApiLite.Registration.Grpc.g.cs";

    internal const string Soap = "ApiLite.Registration.Soap.g.cs";

    internal const string Shop = """
        namespace Shop;

        public sealed class Clock;

        [ApiController("orders")]
        public sealed class OrdersController(Clock clock)
        {
            public Clock Clock => clock;

            [Grpc] [Get("open")] public Task<IResult> Open() => null!;
            [Grpc] [Authorize] [Get("own")] public Task<IResult> Own() => null!;
            [Grpc] [RequirePermission("orders.write")] [Post("")] public Task<IResult> Add() => null!;
            [Grpc] [Authorize(Scheme = "pat")] [Put("one")] public Task<IResult> Change() => null!;
        }
        """;

    internal const string Unmarked = """

        public sealed class Vault;

        [ApiController("vault")]
        public sealed class VaultController(Vault vault)
        {
            public Vault Vault => vault;

            [Soap] [Get("")] public Task<IResult> Read() => null!;
            [RequirePermission("vault.erase")] [Delete("")] public Task<IResult> Erase() => null!;
        }
        """;

    internal const string Things = ModelRestHosts.LeaseVibeTypes + """
        [ApiController("things")]
        public sealed class ThingsController
        {
            [Grpc] [Authorize] [Get("{tenantId}")] public Task<IResult> Read(Guid tenantId) => null!;

            [Grpc] [RequirePermission("things.write")] [AuditPermissionDenial("thing", "write")] [Put("{tenantId}")]
            public Task<IResult> Change(Guid tenantId) => null!;
        }
        """;

    internal static GeneratorCompileHarness.Outcome Generate(
        string types, string declarations = "", params IIncrementalGenerator[] rest)
    {
        IIncrementalGenerator[] generators = [new ProtocolRegistrationProbe(), .. rest];
        var run = GeneratorCompileHarness.Run(Compile(types, declarations), generators);
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        return run;
    }

    internal static Microsoft.CodeAnalysis.CSharp.CSharpCompilation Compile(string types, string declarations = "") =>
        GeneratorCompileHarness.Compile(
            "Registrations" + Guid.NewGuid().ToString("N"),
            [GeneratorCompileHarness.Parse(ProtocolFixture.Markers, path: "Markers.cs"),
                GeneratorCompileHarness.Parse(ModelRestHosts.Usings + declarations, path: "Declarations.cs"),
                GeneratorCompileHarness.Parse(ModelRestHosts.Usings + types, path: "Shop.cs")],
            GeneratedFixture.HostReferences());

    internal static IIncrementalGenerator[] Rest() =>
        [new ApiGenerator(), new OpenApiGenerator(), new McpToolGenerator(), new RegistrationGenerator()];

    internal static string[] Files(GeneratorCompileHarness.Outcome run) =>
    [
        .. run.Result.Results.SelectMany(r => r.GeneratedSources)
            .Select(s => s.HintName)
            .Order(StringComparer.Ordinal),
    ];

    internal static (ApiLiteModule[] Modules, ApiLiteProtocolModule[] Protocols) Registered(
        GeneratorCompileHarness.Outcome run)
    {
        (ApiLiteModule[], ApiLiteProtocolModule[]) registered = ([], []);
        ProtocolStartupFixture.ProtocolsAlone(() =>
        {
            GeneratedFixture.Load(run);
            registered = ([.. ApiLiteRegistry.Modules], [.. ApiLiteRegistry.ProtocolModules]);
        });
        return registered;
    }

    internal static ApiLiteProtocolModule Module(GeneratorCompileHarness.Outcome run, AuthSurface surface) =>
        Assert.Single(Registered(run).Protocols, m => m.Surface == surface);

    internal static string[] Stated(IReadOnlyList<ApiLiteRequirement> requires) =>
    [
        .. requires.Select(r => r.Service.Name + " | " + r.NeededBy + (r.Schemes is { } list ? " | " + list : "")),
    ];
}
