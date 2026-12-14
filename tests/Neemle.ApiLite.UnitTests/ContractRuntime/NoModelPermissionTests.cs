using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class NoModelPermissionTests
{
    private const string UserId = "11111111-1111-1111-1111-111111111111";
    private const string Plain = "/api/v1/free/plain";
    private const string Tokened = "/api/v1/free/t/{tenantId}";

    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace NoModel19;

        public static class Reached { public static int Count; }

        [ApiController("free")]
        public class FreeController
        {
            [RequirePermission("free.read")]
            [Get("plain")]
            public Task<IResult> Plain() { Reached.Count++; return Task.FromResult(Results.Text("ran")); }

            [RequirePermission("free.read")]
            [Get("t/{tenantId}")]
            public Task<IResult> Tokened(Guid tenantId)
            {
                Reached.Count++;
                return Task.FromResult(Results.Text("ran"));
            }
        }
        """;

    private static readonly Lazy<Built> NoModels = new(() => Build("NoModel19", Source));

    [Fact(DisplayName = "[APIL-199] F2: a host that declares no model is never reported APILITE019 and asks the "
                        + "two-argument question, on a plain route and on a route with a token")]
    public void A_host_with_no_model_is_not_reported()
    {
        var built = NoModels.Value;

        var arities = CSharpSyntaxTree.ParseText(built.Source).GetRoot().DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "HasPermissionAsync" })
            .Select(i => i.ArgumentList.Arguments.Count);

        Assert.DoesNotContain(built.GeneratorDiagnostics, d => d.Id == "APILITE019");
        Assert.Equal([2, 2], arities);
    }

    [Theory(DisplayName = "[APIL-199] F2: at run time the host's authorizer decides: a refusal is 403 and the action "
                          + "does not run, a grant is 200")]
    [InlineData(Plain, false, 403)]
    [InlineData(Plain, true, 200)]
    [InlineData(Tokened, false, 403)]
    [InlineData(Tokened, true, 200)]
    public async Task The_authorizer_decides(string route, bool granted, int status)
    {
        var assembly = NoModels.Value.Load();
        var reached = assembly.GetType("NoModel19.Reached")!.GetField("Count")!;
        reached.SetValue(null, 0);
        var authorizer = new RecordingAuthorizer(granted);
        var services = BaseServices(UserId);
        services.AddSingleton<IAuthorizer>(authorizer);
        var provider = services.BuildServiceProvider();

        var result = await InvokeAsync(
            EndpointFor(assembly, route, provider, expectedCount: 2), provider,
            new Dictionary<string, string> { ["tenantId"] = "22222222-2222-2222-2222-222222222222" });

        Assert.Equal(status, result.StatusCode);
        Assert.Equal(granted ? 1 : 0, (int)reached.GetValue(null)!);
        Assert.Equal([(UserId, "free.read")], authorizer.Calls);
    }

    [Fact(DisplayName = "[APIL-199] F2: a host that declares a model is still reported APILITE019 on its route with "
                        + "no token, and only there")]
    public void A_model_host_is_still_reported_on_a_tokenless_route()
    {
        var built = Build("Model19", Source, declarations: TenantDeclarations.Access);

        var reported = Assert.Single(built.GeneratorDiagnostics, d => d.Id == "APILITE019");

        Assert.Contains("Action 'Plain' ", reported.GetMessage(), StringComparison.Ordinal);
    }
}
