// APIL-191 (T6b) AC1: a controller marked SkipResourceGates behaves exactly as one marked SkipTenantResolution, on
// the real runtime attribute, through the generated REST endpoint and the generated MCP tool. TRANSITIONAL: it needs the
// old spelling, so APIL-184 deletes this file when it removes SkipTenantResolution; the neutral spelling alone is
// SkipResourceGatesAttributeTests, which stays.
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed partial class SkipSpellingsTests
{
    private const string Old = "SkipTenantResolution";
    private const string Neutral = "SkipResourceGates";
    private const string UserId = "11111111-1111-1111-1111-111111111111";

    private static readonly Guid User = Guid.Parse(UserId);
    private static readonly Guid Tenant = Guid.Parse("22222222-2222-2222-2222-222222222222");

    public static TheoryData<string> Spellings => new() { Old, Neutral };

    // ---- REST ----

    private const string RestSource = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "skip.read")]

        namespace SkipRest;

        public static class Reached { public static int Count; }

        [ApiController("tenants/{tenantId}", __SPELLING__ = true)]
        public class SkippingController
        {
            [Get("gated")]
            [RequirePermission("skip.read")]
            public Task<IResult> Gated(Guid tenantId) { Reached.Count++; return Task.FromResult(Results.Text("ran", "text/plain")); }
        }

        [ApiController("control/{tenantId}")]
        public class ControlController
        {
            [Get("gated")]
            [RequirePermission("skip.read")]
            public Task<IResult> Gated(Guid tenantId) { Reached.Count++; return Task.FromResult(Results.Text("ran", "text/plain")); }
        }
        """;

    private const string SkipRoute = "/api/v1/tenants/{tenantId}/gated";
    private const string ControlRoute = "/api/v1/control/{tenantId}/gated";

    private static readonly Dictionary<string, EndpointRuntimeHarness.Built> RestBuilt = [];

    private static EndpointRuntimeHarness.Built Rest(string spelling)
    {
        lock (RestBuilt)
        {
            if (!RestBuilt.TryGetValue(spelling, out var built))
                RestBuilt[spelling] = built = Build(
                    "SkipRest", RestSource.Replace("__SPELLING__", spelling), declarations: TenantDeclarations.Access);
            return built;
        }
    }

    // The facts of one request: the answer, the authorizer's calls, the tenant questions and the number of runs.
    private sealed record RestSeen(int Status, string Body, string Asked, string Access, int Ran);

    private static async Task<RestSeen> SendRest(string spelling, string route)
    {
        Reset();
        var assembly = Rest(spelling).Load();
        var reached = assembly.GetType("SkipRest.Reached")!.GetField("Count")!;
        reached.SetValue(null, 0);
        var authorizer = new RecordingAuthorizer(granted: true);
        var services = BaseServices(UserId);
        services.AddSingleton<IAuthorizer>(authorizer);
        services.AddSingleton<ITenantAccess, TenantAccessDouble>();
        var provider = services.BuildServiceProvider();
        var endpoint = EndpointFor(assembly, route, provider, expectedCount: 2);

        var result = await InvokeAsync(
            endpoint, provider, new Dictionary<string, string> { ["tenantId"] = Tenant.ToString() });

        var asked = string.Join(";", authorizer.Calls.Select(c => $"{c.UserId}|{c.Permission}|"));
        return new RestSeen(
            result.StatusCode, result.Text, asked, string.Join(";", Access), (int)reached.GetValue(null)!);
    }

    [GeneratedRegex(@"SkipRest_?[0-9a-f]{32}")]
    private static partial Regex RestAssemblyName();

    [Fact(DisplayName = "[APIL-191] the generated REST source of a controller marked SkipResourceGates is the one of a "
                        + "controller marked SkipTenantResolution, and differs from an unmarked controller's")]
    public void The_generated_rest_source_is_the_same_for_both_spellings()
    {
        string Normal(string spelling) => RestAssemblyName().Replace(Rest(spelling).Source, "SkipRest");

        var oldSource = Normal(Old);
        var neutralSource = Normal(Neutral);

        Assert.NotEmpty(oldSource);
        Assert.Equal(oldSource, neutralSource);
        Assert.Contains("HasPermissionAsync", neutralSource, StringComparison.Ordinal);
        // Not vacuous: the control controller of the same source is generated with the tenant hook the skipping one lacks.
        var control = oldSource[oldSource.IndexOf("control/{tenantId}/gated", StringComparison.Ordinal)..];
        var skipping = oldSource[..oldSource.IndexOf("control/{tenantId}/gated", StringComparison.Ordinal)];
        Assert.Contains("ITenantAccess", control, StringComparison.Ordinal);
        Assert.DoesNotContain("ITenantAccess", skipping, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[APIL-191] at run time a REST controller of either spelling runs no tenant hook, asks the "
                          + "authorizer with no tenant, and answers as the other spelling does")]
    [MemberData(nameof(Spellings))]
    public async Task A_skipping_rest_controller_behaves_as_one_whatever_the_spelling(string spelling)
    {
        var seen = await SendRest(spelling, SkipRoute);

        Assert.Equal(new RestSeen(200, "ran", $"{UserId}|skip.read|", "", 1), seen);
    }

    [Fact(DisplayName = "[APIL-191] an unmarked controller of the same route shape does run the tenant hook and asks the "
                        + "authorizer after it, so the rows above cannot pass vacuously")]
    public async Task An_unmarked_rest_controller_differs()
    {
        var seen = await SendRest(Old, ControlRoute);

        Assert.Equal(200, seen.Status);
        Assert.Contains($"CanAccessTenant|{UserId}|{Tenant}", seen.Access, StringComparison.Ordinal);
        Assert.Equal($"{UserId}|skip.read|", seen.Asked);
    }

    // ---- MCP ----

    private const string McpTools = """
        [Authorize]
        [ApiController("skipped", __SPELLING__ = true)]
        public class SkippedTools
        {
            [SecOwner]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("skip.owner", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Owner(Guid tenantId) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("skip.open", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Open(Guid tenantId) => Act.Run();

            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("skip.perm", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Perm(Guid tenantId) => Act.Run();
        }

        [Authorize]
        [ApiController("plain")]
        public class PlainTools
        {
            [SecOwner]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("plain.owner", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Owner(Guid tenantId) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("plain.open", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Open(Guid tenantId) => Act.Run();

            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("plain.perm", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Perm(Guid tenantId) => Act.Run();
        }
        """;

    private sealed record McpBuilt(McpSecurityHarness.Built Host, string Tools);

    private static readonly Dictionary<string, McpBuilt> McpCompiled = [];

    // The fixture's compile helper cannot load an [ApiController] class (the registration refers to the generated
    // OpenApi type), so this runs the four generators, as McpSkipControllerRoleAttributeTests does.
    private static McpBuilt Mcp(string spelling)
    {
        lock (McpCompiled)
        {
            if (McpCompiled.TryGetValue(spelling, out var cached)) return cached;
            var references = GeneratorCompileHarness.PlatformReferencesWith(
                new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.UnitTests.dll" }
                    .Select(f => Path.Combine(AppContext.BaseDirectory, f)));
            var run = GeneratorCompileHarness.Run(
                GeneratorCompileHarness.Compile(
                    "SkipMcp" + Guid.NewGuid().ToString("N"),
                    DeclaredVariant(McpTools.Replace("__SPELLING__", spelling)), references, uniqueName: false),
                new Neemle.ApiLite.Generator.McpToolGenerator(), new Neemle.ApiLite.Generator.RegistrationGenerator(),
                new Neemle.ApiLite.Generator.ApiGenerator(), new Neemle.ApiLite.Generator.OpenApiGenerator());
            Assert.DoesNotContain(run.Diagnostics, d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
            var assembly = GeneratorCompileHarness.EmitAndLoad(run);
            System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
            var registration = Assert.Single(ApiLiteRegistry.McpHosts, h => h.Assembly == assembly.GetName().Name);
            return McpCompiled[spelling] = new McpBuilt(
                new McpSecurityHarness.Built(assembly, registration, run.Text("ApiLite.McpTools.g.cs"), "", [.. run.Diagnostics]),
                run.Text("ApiLite.McpTools.g.cs"));
        }
    }

    private sealed record McpSeen(bool IsError, string Text, string Access, string Asked, int Ran);

    private static McpSeen CallMcp(string spelling, string tool)
    {
        Reset();
        Owner = User;
        using var provider = new ServiceCollection()
            .AddSingleton<IAuthorizer, Authorizer>()
            .AddSingleton<DeclaredAccess>()
            .AddSingleton<DeclaredAudit>()
            .BuildServiceProvider();
        using var request = System.Text.Json.JsonDocument.Parse(
            "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool
            + "\",\"arguments\":{\"tenantId\":\"" + Tenant + "\"}}}");
        var wire = Mcp(spelling).Host.Registration.Create(provider)
            .AnswerAsync("tools/call", request.RootElement.Clone(), "2", new McpCaller(UserId), provider,
                new ApiLiteOptions())
            .GetAwaiter().GetResult();
        var answer = Read(wire);
        return new McpSeen(answer.IsError, answer.Text, string.Join(";", Access), string.Join(";", Asked), McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[APIL-191] the generated MCP source of a controller marked SkipResourceGates is the one of a "
                        + "controller marked SkipTenantResolution")]
    public void The_generated_mcp_source_is_the_same_for_both_spellings()
    {
        var oldTools = Mcp(Old).Tools;
        var neutralTools = Mcp(Neutral).Tools;

        Assert.NotEmpty(oldTools);
        Assert.Equal(Regex.Replace(oldTools, @"SkipMcp[0-9a-f]{32}", "SkipMcp"), Regex.Replace(neutralTools, @"SkipMcp[0-9a-f]{32}", "SkipMcp"));
    }

    [Theory(DisplayName = "[APIL-191] at run time an MCP tool of a controller of either spelling still asks its role "
                          + "attribute and its permission, is given no default tenant-access question, and answers "
                          + "as the other spelling does")]
    [MemberData(nameof(Spellings))]
    public void A_skipping_mcp_controller_behaves_as_one_whatever_the_spelling(string spelling)
    {
        var owner = CallMcp(spelling, "skip.owner");
        var open = CallMcp(spelling, "skip.open");
        var perm = CallMcp(spelling, "skip.perm");

        Assert.Equal(new McpSeen(false, "m", $"TenantOwner|{Tenant}", "", 1), owner with { Text = "m" });
        Assert.Equal(new McpSeen(false, "m", "", "", 1), open with { Text = "m" });
        Assert.Equal(new McpSeen(false, "m", "", $"{UserId}|items.write|{Tenant}", 1), perm with { Text = "m" });
    }

    [Fact(DisplayName = "[APIL-191] an unmarked MCP controller of the same tools does ask the default tenant-access "
                        + "question the skipping one is not asked, so the rows above cannot pass vacuously")]
    public void An_unmarked_mcp_controller_differs()
    {
        var open = CallMcp(Old, "plain.open");
        var perm = CallMcp(Old, "plain.perm");

        Assert.False(open.IsError, open.Text);
        Assert.Equal($"CanAccessTenant|{UserId}|{Tenant}", open.Access);
        Assert.False(perm.IsError, perm.Text);
        Assert.Equal($"CanAccessTenant|{UserId}|{Tenant}", perm.Access);
        Assert.Equal($"{UserId}|items.write|{Tenant}", perm.Asked);
    }

    [Fact(DisplayName = "[APIL-191] the two spellings are independent members of the attribute: setting one leaves the "
                        + "other unset")]
    public void The_two_spellings_are_independent_members()
    {
        Assert.False(new ApiControllerAttribute { SkipResourceGates = true }.SkipTenantResolution);
        Assert.False(new ApiControllerAttribute { SkipTenantResolution = true }.SkipResourceGates);
    }
}
