using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.OperationCallFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationCallNeverSkipsTests
{
    private const string User = "11111111-1111-1111-1111-111111111111";

    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;
        using Neemle.ApiLite.Tests;

        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "items.write")]
        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(Shop.Tenants), Reach = nameof(Shop.Tenants.CanAccess))]
        [assembly: ApiLiteGate(typeof(Shop.OwnerAttribute), Model = "tenantId", Method = nameof(Shop.Tenants.IsOwner))]

        namespace Shop
        {
            public sealed class OwnerAttribute : Attribute { }

            public sealed class Tenants
            {
                public Task<bool> CanAccess(Guid caller, Guid id) => Task.FromResult(false);

                public Task<bool> IsOwner(Guid caller, Guid id) => Task.FromResult(false);
            }

            public sealed record Payload(string Name);

            [ApiController("checked")]
            public sealed class CheckedController
            {
                private static Task<Outcome<int>> Ran() => OperationScript.Current.Answer(1);

                [Grpc] [RequirePermission("items.write")] [Get("permitted")]
                public Task<Outcome<int>> Permitted() => Ran();

                [Grpc] [Authorize] [Get("{tenantId}/hooked")]
                public Task<Outcome<int>> Hooked() => Ran();

                [Grpc] [Authorize] [Owner] [Get("{tenantId}/gated")]
                public Task<Outcome<int>> Gated() => Ran();

                [Grpc] [Get("query")]
                public Task<Outcome<int>> Queried(int page) => Ran();

                [Grpc] [Get("route/{id}")]
                public Task<Outcome<int>> Routed(Guid id) => Ran();

                [Grpc] [Post("body")]
                public Task<Outcome<int>> Bodied(Payload payload) => Ran();

                [Grpc] [Get("who")]
                public Task<Outcome<int>> Who([CurrentUser] Guid user) => Ran();

                [Grpc] [Get("context")]
                public Task<Outcome<int>> Contextual(HttpContext context) => Ran();

                [Grpc] [Get("sealed")]
                public Task<IResult> Sealed()
                {
                    OperationScript.Current.Log.Add("action");
                    return Task.FromResult(Results.Ok());
                }
            }
        }
        """;

    private static readonly Lazy<Assembly> Built = new(Refused);

    private static Assembly Refused()
    {
        var run = Generate(Source, BuildProperties.None, Application());

        Assert.Equal(
            [
                "APILITE069 Shop.CheckedController.Contextual cannot be carried by gRPC: it takes the HttpContext "
                    + "parameter 'context', which only a REST request has; remove the parameter or the marker",
                "APILITE069 Shop.CheckedController.Sealed cannot be carried by gRPC: it returns IResult, which only "
                    + "REST can answer; return Task<Outcome<T>> or remove the marker",
            ],
            run.Diagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
                .Select(d => d.Id + " " + d.GetMessage())
                .Order(StringComparer.Ordinal));
        return GeneratedFixture.Load(run);
    }

    [Theory(DisplayName = "no operation call runs an action past a check it declares or a value it reads")]
    [InlineData("Permitted", User)]
    [InlineData("Hooked", User)]
    [InlineData("Gated", User)]
    [InlineData("Queried", User)]
    [InlineData("Routed", User)]
    [InlineData("Bodied", User)]
    [InlineData("Who", null)]
    [InlineData("Contextual", null)]
    [InlineData("Sealed", null)]
    public async Task The_action_is_not_run(string action, string? user)
    {
        var assembly = Built.Value;
        var script = new OperationScript();
        var name = "CheckedController_" + action;

        if (Find(assembly, name) is not null)
        {
            var context = Context(script, user, services => services
                .AddSingleton<IAuthorizer>(new EndpointRuntimeHarness.StubAuthorizer(false))
                .AddSingleton(assembly.GetType("Shop.Tenants", true)!));
            var result = await Call(assembly, name, context);

            Assert.NotEqual(CallStatus.Ok, result.Status);
        }

        Assert.DoesNotContain("action", script.Log);
    }
}
