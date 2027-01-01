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

                [Grpc] [Get("t/{tenantId}/notes")] [Put("notes")] public Task<Outcome<int>> Listed() => Ran();

                [Soap] [Get("t/{tenantId}/x")] [Put("o/{orgId}/x")] public Task<Outcome<int>> Either() => Ran();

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

    private const string Unfiled = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;

        [assembly: ApiLiteModel("noteId", typeof(Guid), typeof(Shop.Access), Reach = nameof(Shop.Access.Reach),
            Permission = nameof(Shop.Access.Permitted))]
        [assembly: ApiLiteDenialAudit(typeof(Shop.Trail), nameof(Shop.Trail.Record))]

        namespace Shop
        {
            public sealed class Access
            {
                public Task<bool> Reach(Guid caller, Guid id) => Task.FromResult(true);
                public Task<bool> Permitted(Guid caller, Guid id, string permission) => Task.FromResult(false);
            }

            public sealed class Trail
            {
                public Task Record(Guid actor, string entityType, Guid entityId, string attempted, Guid noteId) =>
                    Task.CompletedTask;
            }

            [Authorize]
            [ApiController("notes")]
            public sealed class Notes
            {
                [Grpc] [RequirePermission("notes.write")] [AuditPermissionDenial("", "write")] [Get("{noteId}")]
                public Task<Outcome<int>> Written() => Task.FromResult(Outcome<int>.Ok(1));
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

    [Fact(DisplayName = "[APIL-238 AC4] a denial audit declaration REST refuses is its build error, and the call of "
        + "that action files nothing")]
    public void A_refused_audit_declaration_is_not_filed_by_a_call()
    {
        var run = Generate(
            Unfiled, BuildProperties.None, new ProtocolGenerator(), new JsonCodecGenerator(), new ApiGenerator());

        Assert.Equal("APILITE018", Assert.Single(run.Diagnostics).Id);
        var call = run.Result.Results.SelectMany(x => x.GeneratedSources)
            .Single(x => x.HintName.StartsWith(Prefix, StringComparison.Ordinal)).SourceText.ToString();
        Assert.Contains("Permitted", call, StringComparison.Ordinal);
        Assert.DoesNotContain("Trail", call, StringComparison.Ordinal);
    }
}
