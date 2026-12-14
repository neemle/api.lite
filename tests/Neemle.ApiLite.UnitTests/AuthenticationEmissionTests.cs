using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class AuthenticationEmissionTests
{
    private static readonly Type[] LoadedForReferences =
        [typeof(Microsoft.AspNetCore.Http.IResult), typeof(Microsoft.AspNetCore.Http.Results), typeof(ApiControllerAttribute)];

    public static TheoryData<string, string, string, bool> Shapes() => new()
    {
        { "no attribute, no current-user parameter", "", """[Get("a")] public Task<IResult> A() => Task.FromResult(Results.Ok());""", false },
        { "no attribute, a route token only", "", """[Get("b/{id}")] public Task<IResult> B(System.Guid id) => Task.FromResult(Results.Ok());""", false },
        { "a method-level Authorize", "", """[Get("c")] [Authorize] public Task<IResult> C() => Task.FromResult(Results.Ok());""", true },
        { "a class-level Authorize alone", "[Authorize]", """[Get("d")] public Task<IResult> D() => Task.FromResult(Results.Ok());""", true },
        { "a RequirePermission alone", "", """[Get("tenants/{tenantId}/e")] [RequirePermission("thing.read")] public Task<IResult> E(System.Guid tenantId) => Task.FromResult(Results.Ok());""", true },
        { "a current-user parameter alone", "", """[Get("f")] public Task<IResult> F([CurrentUser] System.Guid userId) => Task.FromResult(Results.Ok());""", true },
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void The_authenticator_runs_exactly_when_one_of_the_four_authority_terms_holds(
        string label, string classAttributes, string action, bool expectAuthenticate)
    {
        Assert.NotEmpty(LoadedForReferences);
        var source = $$"""
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;

            namespace AuthenticationProbe;

            [ApiController(Versioned = true)]
            {{classAttributes}}
            public class ProbeController
            {
                {{action}}
            }
            """;

        var compilation = GeneratorCompileHarness.Compile(
            "AuthenticationEmission",
            source.Replace(
                "namespace AuthenticationProbe;", TenantDeclarations.Access + "namespace AuthenticationProbe;",
                StringComparison.Ordinal),
            GeneratorCompileHarness.LoadedAssemblyReferences());
        var (diagnostics, generated) = GeneratorCompileHarness.Generate(compilation, "ApiLite.Endpoints.g.cs", new ApiGenerator());

        Assert.DoesNotContain(diagnostics, d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
        Assert.False(string.IsNullOrWhiteSpace(generated), label + ": the generator produced no endpoint source");
        Assert.Equal(expectAuthenticate, generated.Contains(".Authenticate(ctx)", StringComparison.Ordinal));
    }
}
