// APIL-27 QA F1 (round 3): the role halves of ActionSecurity.Security.AsksTenant and AsksScope, for a tool of a
// SkipTenantResolution controller. docs/concepts.md (step 2): a role attribute on such a tool is still asked on MCP.
// The tenant row goes red when AsksTenant ignores the role attribute, the scope row when AsksScope does.
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpSkipControllerRoleAttributeTests
{
    private static readonly Guid User = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TenantA = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid TenantB = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid ScopeA = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private static readonly string TenantArguments = $$"""{"tenantId":"{{TenantA}}"}""";
    private static readonly string ScopeArguments = $$"""{"scopeId":"{{ScopeA}}"}""";

    private sealed record Seen(Guid? Tenant, Guid? Scope);

    // The fixture's compile helper cannot load an [ApiController] class (the registration refers to the generated
    // OpenApi type), so this one runs the four generators.
    private static Built CompileAll(string source)
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.UnitTests.dll" }
                .Select(f => Path.Combine(AppContext.BaseDirectory, f)));
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "SecSkip" + Guid.NewGuid().ToString("N"), source, references, uniqueName: false),
            new Neemle.ApiLite.Generator.McpToolGenerator(), new Neemle.ApiLite.Generator.RegistrationGenerator(),
            new Neemle.ApiLite.Generator.ApiGenerator(), new Neemle.ApiLite.Generator.OpenApiGenerator());
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        var registration = Assert.Single(ApiLiteRegistry.McpHosts, h => h.Assembly == assembly.GetName().Name);
        return new Built(assembly, registration, run.Text("ApiLite.McpTools.g.cs"), "", [.. run.Diagnostics]);
    }

    private static readonly Lazy<Built> Skipping = new(() => CompileAll(Variant("""
        [Authorize]
        [ApiController("skipped", SkipTenantResolution = true)]
        public class SkippedRoles
        {
            [RequireTenantOwner]
            [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
            [McpTool("skip.owner", Description = "d", Mask = "m", View = typeof(ThingView),
                Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Owner(Guid tenantId) => Act.Run();

            [RequireScopeMutate]
            [McpTenancy(McpTenancyClass.Bound, ScopeArg = "scopeId")]
            [McpTool("skip.mutate", Description = "d", Mask = "m", View = typeof(ThingView),
                Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Mutate(Guid scopeId) => Act.Run();
        }
        """)));

    // One tools/call of the skip controller by an authenticated caller; the stage records the facts it is shown.
    private static (Answer Answer, List<Seen> Seen) Call(string tool, string arguments)
    {
        var seen = new List<Seen>();
        StageAnswer = http =>
        {
            var facts = RequestFacts.Of(http);
            seen.Add(new Seen(facts.TenantId, facts.ScopeId));
            return true;
        };
        using var provider = new ServiceCollection()
            .AddSingleton<IAuthorizer, Authorizer>()
            .AddSingleton<IPermissionDenialAudit, Audit>()
            .AddSingleton<ITenantAccess, TenantAccessDouble>()
            .AddSingleton<IAdmissionStage, Stage>()
            .AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = new DefaultHttpContext() })
            .BuildServiceProvider();
        using var request = System.Text.Json.JsonDocument.Parse(
            $$$"""
            {"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"{{{tool}}}","arguments":{{{arguments}}}}}
            """);
        var wire = Skipping.Value.Registration.Create(provider)
            .AnswerAsync("tools/call", request.RootElement.Clone(), "2", new McpCaller(User.ToString()), provider,
                new ApiLiteOptions())
            .GetAwaiter().GetResult();
        return (Read(wire), seen);
    }

    [Fact(DisplayName = "[SEC][APIL-27] a [RequireTenantOwner] tool of a skip controller is still asked")]
    public void A_tenant_role_attribute_on_a_skipping_controller_is_asked()
    {
        Reset();
        Owner = TenantB;
        var (refused, seenRefused) = Call("skip.owner", TenantArguments);
        Assert.True(refused.IsError, refused.Wire);
        Assert.Equal("Forbidden", refused.Text);
        Assert.Contains($"TenantOwner|{TenantA}", Access);
        Assert.DoesNotContain(Access, a => a.StartsWith("CanAccessTenant"));
        Assert.Empty(seenRefused);
        Assert.DoesNotContain("stage", Order);
        Assert.Equal(0, McpSecurityFixtures.Ran);

        Reset();
        Owner = User;
        var (admitted, seenAdmitted) = Call("skip.owner", TenantArguments);
        Assert.False(admitted.IsError, admitted.Wire);
        Assert.Contains($"TenantOwner|{TenantA}", Access);
        Assert.Equal([new Seen(TenantA, null)], seenAdmitted);
        Assert.Equal(1, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[SEC][APIL-27] a [RequireScopeMutate] tool of a skip controller is still asked")]
    public void A_scope_role_attribute_on_a_skipping_controller_is_asked()
    {
        Reset();
        CanMutate = false;
        var (refused, seenRefused) = Call("skip.mutate", ScopeArguments);
        Assert.True(refused.IsError, refused.Wire);
        Assert.Equal("Forbidden", refused.Text);
        Assert.Contains($"CanMutateScope|{User}|{ScopeA}", Access);
        Assert.DoesNotContain(Access, a => a.StartsWith("CanAccessScope"));
        Assert.Empty(seenRefused);
        Assert.DoesNotContain("stage", Order);
        Assert.Equal(0, McpSecurityFixtures.Ran);

        Reset();
        CanMutate = true;
        ScopeTenants[ScopeA] = TenantA;
        var (admitted, seenAdmitted) = Call("skip.mutate", ScopeArguments);
        Assert.False(admitted.IsError, admitted.Wire);
        Assert.Contains($"CanMutateScope|{User}|{ScopeA}", Access);
        Assert.Equal([new Seen(TenantA, ScopeA)], seenAdmitted);
        Assert.Equal(1, McpSecurityFixtures.Ran);
    }
}
