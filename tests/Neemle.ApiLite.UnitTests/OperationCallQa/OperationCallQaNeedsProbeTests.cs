using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class OperationCallQaNeedsProbeTests
{
    private const string Head = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;
        using Neemle.ApiLite.Tests;

        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "free.use")]
        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(Shop.TenantAccess),
            Reach = nameof(Shop.TenantAccess.Reach), Permission = nameof(Shop.TenantAccess.Permitted))]
        [assembly: ApiLiteModel("noteId", typeof(Guid), typeof(Shop.NoteAccess),
            Reach = nameof(Shop.NoteAccess.Reach), Parent = "tenantId", ParentOf = nameof(Shop.NoteAccess.TenantOf))]
        [assembly: ApiLiteModel("boxId", typeof(Guid), typeof(Shop.BoxAccess), Reach = nameof(Shop.BoxAccess.Reach))]
        [assembly: ApiLiteModel("lidId", typeof(Guid), typeof(Shop.LidAccess),
            Reach = nameof(Shop.LidAccess.Reach), Parent = "boxId", ParentOf = nameof(Shop.LidAccess.BoxOf))]
        [assembly: ApiLiteGate(typeof(Shop.OwnerAttribute), Model = "tenantId",
            Method = nameof(Shop.TenantAccess.Owner))]
        [assembly: ApiLiteDenialAudit(typeof(Shop.Trail), nameof(Shop.Trail.Record))]

        namespace Shop
        {
            public sealed class OwnerAttribute : Attribute { }

            public sealed class Clock { }

            public sealed class TenantAccess
            {
                public Task<bool> Reach(Guid caller, Guid id) => Task.FromResult(true);
                public Task<bool> Owner(Guid caller, Guid id) => Task.FromResult(true);
                public Task<bool> Permitted(Guid caller, Guid id, string permission) =>
                    Task.FromResult(!OperationScript.Current.Log.Contains("deny"));
            }

            public sealed class NoteAccess
            {
                public Task<bool> Reach(Guid caller, Guid id) => Task.FromResult(true);
                public Task<Guid?> TenantOf(Guid id) => Task.FromResult<Guid?>(id);
            }

            public sealed class BoxAccess
            {
                public Task<bool> Reach(Guid caller, Guid id) => Task.FromResult(true);
            }

            public sealed class LidAccess
            {
                public Task<bool> Reach(Guid caller, Guid id) => Task.FromResult(true);
                public Task<Guid?> BoxOf(Guid id) => Task.FromResult<Guid?>(id);
            }

            public sealed class Authorizer : IAuthorizer
            {
                public Task<bool> HasPermissionAsync(string userId, string permission) =>
                    Task.FromResult(!OperationScript.Current.Log.Contains("deny"));
            }

            public sealed class Stage : IAdmissionStage
            {
                public ValueTask<bool> AdmitAsync(HttpContext ctx) => ValueTask.FromResult(true);
            }

            public sealed class Trail
            {
                public Task Record(Guid actor, string entityType, Guid entityId, string attempted, Guid tenantId) =>
                    Task.CompletedTask;
            }
        }

        """;

    [Theory(DisplayName = "[APIL-238 QA] the services a protocol registration requires are the ones its call asks for")]
    [InlineData("open", "", "[Get(\"open\")]", "(Clock clock)")]
    [InlineData("authorize", "[Authorize]", "[Get(\"own\")]", "")]
    [InlineData("permission", "", "[RequirePermission(\"free.use\")] [Get(\"p\")]", "")]
    [InlineData("reach", "[Authorize]", "[Get(\"{tenantId}\")]", "")]
    [InlineData("gate", "[Authorize]", "[Owner] [Get(\"{tenantId}\")]", "")]
    [InlineData("root-permission", "",
        "[RequirePermission(\"x.w\")] [AuditPermissionDenial(\"t\", \"w\")] [Get(\"{tenantId}\")]", "")]
    [InlineData("child-permission", "",
        "[RequirePermission(\"x.w\")] [AuditPermissionDenial(\"n\", \"w\")] [Get(\"{noteId}\")]", "(Clock clock)")]
    [InlineData("child-reach", "[Authorize]", "[Get(\"{noteId}\")]", "")]
    [InlineData("no-root-permission-method", "", "[RequirePermission(\"x.w\")] [Get(\"{boxId}\")]", "")]
    [InlineData("child-of-that", "", "[RequirePermission(\"x.w\")] [Get(\"{lidId}\")]", "")]
    [InlineData("two-routes", "[Authorize]", "[Get(\"{boxId}\")] [Put(\"{boxId}/x\")]", "")]
    public async Task The_requirements_are_what_the_call_asks_for(
        string name, string type, string marked, string constructor)
    {
        var source = Head + $$"""
            namespace Shop
            {
                {{type}}
                [ApiController("c")]
                public sealed class CaseController{{constructor}}
                {
                    {{(constructor.Length == 0 ? "" : "public Clock Held => clock;")}}
                    [Grpc] {{marked}} public Task<Outcome<int>> Act() => Task.FromResult(Outcome<int>.Ok(1));
                }
            }
            """;
        var run = OperationCallFixture.Generate(
            source, OperationCallFixture.Properties("none", "none"),
            new ProtocolGenerator(), new JsonCodecGenerator(), new ApiGenerator(), new ProtocolRegistrationProbe());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);

        var required = ProtocolRegistrationRun.Module(run, AuthSurface.Grpc).Requires
            .Select(x => x.Service.Name).Order(StringComparer.Ordinal).ToArray();
        var asked = await Asked(GeneratedFixture.Load(run));

        Assert.True(
            required.SequenceEqual(asked),
            name + ": required " + string.Join(",", required) + " | asked " + string.Join(",", asked));
    }

    private static async Task<string[]> Asked(Assembly assembly)
    {
        Type Host(string type) => assembly.GetType("Shop." + type, true)!;
        var asked = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var deny in new[] { false, true })
        {
            var script = new OperationScript();
            var context = OperationCallFixture.Context(
                script, "11111111-1111-1111-1111-111111111111", services =>
                {
                    foreach (var type in new[] { "Clock", "TenantAccess", "NoteAccess", "BoxAccess", "LidAccess", "Trail" })
                        services.AddSingleton(Host(type));
                    services.AddSingleton(typeof(IAuthorizer), Host("Authorizer"));
                    services.AddSingleton(typeof(IAdmissionStage), Host("Stage"));
                });
            if (deny) script.Log.Add("deny");
            context.RequestServices = new Recording(context.RequestServices, asked);
            var method = OperationCallFixture.Find(assembly, "CaseController_Act")!;
            var values = new Dictionary<string, StringValues>();
            foreach (var token in new[] { "tenantId", "noteId", "boxId", "lidId" })
                values[token] = "22222222-2222-2222-2222-222222222222";
            var result = await (Task<CallResult>)method.Invoke(
                null, [context, new OperationRequest(values, null), CancellationToken.None])!;
            Assert.Contains(result.Status, new[] { CallStatus.Ok, CallStatus.Forbidden });
        }

        return [.. asked];
    }

    private sealed class Recording(IServiceProvider inner, SortedSet<string> asked) : IServiceProvider
    {
        public object? GetService(Type serviceType)
        {
            asked.Add(serviceType.Name);
            return inner.GetService(serviceType);
        }
    }
}
