using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.OperationCallFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationCallGateBuildTests
{
    private const string Models =
        "its routes ask about different models and a request cannot say which route it means; give its routes one "
        + "model token or remove the marker";

    private const string Clash =
        "its request cannot carry the model id 'tenantId' its gate asks about, since another field has that name; "
        + "rename that field or remove the marker";

    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;

        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "free.use")]
        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(Shop.Access), Reach = nameof(Shop.Access.Reach))]
        [assembly: ApiLiteModel("orgId", typeof(Guid), typeof(Shop.Access), Reach = nameof(Shop.Access.Reach))]

        namespace Shop
        {
            public sealed class Access
            {
                public Task<bool> Reach(Guid caller, Guid id) => Task.FromResult(false);
            }

            public sealed record Named(Guid TenantId, string Label);

            public sealed record Other(string Label);

            [Authorize]
            [ApiController("routes")]
            public sealed class Routes
            {
                private static Task<Outcome<int>> Ran() => Task.FromResult(Outcome<int>.Ok(1));

                [Grpc] [Get("t/{tenantId}/notes")] [Get("notes")] public Task<Outcome<int>> Listed() => Ran();

                [Soap] [Get("t/{tenantId}/x")] [Get("o/{orgId}/x")] public Task<Outcome<int>> Either() => Ran();

                [Grpc] [Get("t/{tenantId}/same")] [Put("t/{tenantId}/other")]
                public Task<Outcome<int>> Same() => Ran();

                [Grpc] [Get("one")] [Put("two")] public Task<Outcome<int>> Neither() => Ran();
            }

            [Authorize]
            [ApiController("bodies")]
            public sealed class Bodies
            {
                private static Task<Outcome<int>> Ran() => Task.FromResult(Outcome<int>.Ok(1));

                [Grpc] [Post("t/{tenantId}/renamed")] public Task<Outcome<int>> Renamed(Named named) => Ran();

                [Grpc] [Post("t/{tenantId}/taken")]
                public Task<Outcome<int>> Taken(Guid tenantId, Named named) => Ran();

                [Grpc] [Post("t/{tenantId}/plain/{part}")]
                public Task<Outcome<int>> Plain(string part, Other other) => Ran();

                [Grpc] [Post("free")] public Task<Outcome<int>> Free(Named named) => Ran();
            }
        }
        """;

    private static readonly Lazy<GeneratorCompileHarness.Outcome> Run = new(() => Generate(
        Source, BuildProperties.None, new ProtocolGenerator(), new JsonCodecGenerator(), new ApiGenerator()));

    [Fact(DisplayName = "[APIL-238 AC5] a model id no protocol request can carry is a build error naming the "
        + "action and the reason, and nothing else is reported: REST serves the same actions")]
    public void An_unsendable_model_id_is_a_build_error()
    {
        var run = Run.Value;

        Assert.Equal(
            [
                "APILITE069 Shop.Bodies.Renamed cannot be carried by gRPC: " + Clash,
                "APILITE069 Shop.Bodies.Taken cannot be carried by gRPC: " + Clash,
                "APILITE069 Shop.Routes.Either cannot be carried by SOAP: " + Models,
                "APILITE069 Shop.Routes.Listed cannot be carried by gRPC: " + Models,
            ],
            ProtocolFixture.Messages(run));
        Assert.All(run.Diagnostics, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
        Assert.DoesNotContain(run.Output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact(DisplayName = "[APIL-238 AC5] a refused action has no call, and one whose model id can be carried has")]
    public void A_refused_action_has_no_call()
    {
        var calls = Files(Run.Value).Select(x => x[..x.LastIndexOf('_')]);

        Assert.Equal(["Routes_Neither", "Routes_Same"], calls);
    }
}
