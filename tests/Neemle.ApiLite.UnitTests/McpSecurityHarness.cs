using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// Compiles a fixture whose [McpTool] actions carry [Authorize] and [RequirePermission] in the shapes APIL-27 settles,
// through the real generators against the real runtime, and calls its tools the way /mcp does.
internal static class McpSecurityHarness
{
    internal const string Head = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Tests;

        namespace Sec
        {
            public sealed record Thing(Guid Id, string Name);

            public static class ThingView
            {
                public static string Render(Thing thing) => thing.Name;
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            public sealed class SecJson() : System.Text.Json.Serialization.JsonSerializerContext(null)
            {
                public static SecJson Default { get; } = new();

                protected override System.Text.Json.JsonSerializerOptions? GeneratedSerializerOptions => null;

                public override System.Text.Json.Serialization.Metadata.JsonTypeInfo? GetTypeInfo(Type type) => null;

                public System.Text.Json.Serialization.Metadata.JsonTypeInfo<Thing> Thing =>
                    (System.Text.Json.Serialization.Metadata.JsonTypeInfo<Thing>)
                        System.Text.Json.JsonSerializerOptions.Default.GetTypeInfo(typeof(Thing));
            }

            public static class Act
            {
                public static Task<Outcome<Thing>> Run()
                {
                    McpSecurityFixtures.Ran++;
                    McpSecurityFixtures.Reached("action");
                    var thing = new Thing(Guid.Empty, "ran");
                    return Task.FromResult(Outcome<Thing>.Ok(thing));
                }
            }

            [McpToolHost]
            public partial class SecMcp : McpHost
            {
                protected override Task<string?> AdmitTenancy(
                    IServiceProvider services, string rpcId, Guid userId, McpTenancyClass scope,
                    string? tenantArg, string? scopeArg, string? kind, string? idValue)
                {
                    McpSecurityFixtures.Reached("tenancy");
                    var refusal = McpSecurityFixtures.TenancyRefusal;
                    return Task.FromResult(refusal is { } text ? McpWire.ToolError(rpcId, text) : null);
                }
            }
        """;

    internal const string Standard = Head + """

            public class OpenTools
            {
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("open.ping", Description = "ping", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Ping() => Act.Run();
            }

            public class MixedTools
            {
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("mixed.public", Description = "public", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Public() => Act.Run();

                [Authorize]
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("mixed.auth", Description = "auth", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Auth() => Act.Run();

                [RequirePermission("items.write")]
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("mixed.perm", Description = "perm", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Perm() => Act.Run();

                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("mixed.current", Description = "current", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Current([CurrentUser] Guid userId) => Act.Run();
            }

            [Authorize]
            public class ClassTools
            {
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("class.a", Description = "a", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> A() => Act.Run();

                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("class.b", Description = "b", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> B() => Act.Run();
            }

            [Authorize]
            public class RoleTools
            {
                [RequireTenantOwner]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
                [McpTool("role.owner", Description = "owner", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Owner(Guid tenantId) => Act.Run();

                [RequireTenantMember]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
                [McpTool("role.member", Description = "member", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Member(Guid tenantId) => Act.Run();

                [RequireTenantOwnerOrPermission("items.either")]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
                [McpTool("role.either", Description = "either", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Either(Guid tenantId) => Act.Run();

                [RequireScopeMutate]
                [McpTenancy(McpTenancyClass.Bound, ScopeArg = "scopeId")]
                [McpTool("role.mutate", Description = "mutate", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Mutate(Guid scopeId) => Act.Run();
            }

            public class RoleWithoutAuthorize
            {
                [RequireTenantOwner]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
                [McpTool("role.noauth", Description = "no authenticate", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> NoAuth(Guid tenantId) => Act.Run();
            }

            [Authorize]
            public class AuthorizedBase { }

            public class DerivedTools : AuthorizedBase
            {
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("derived.ping", Description = "derived", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Ping() => Act.Run();
            }

            [Authorize]
            public class AccessTools
            {
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
                [McpTool("access.tenant", Description = "tenant", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Tenant(Guid tenantId) => Act.Run();

                [McpTenancy(McpTenancyClass.Bound, ScopeArg = "scopeId")]
                [McpTool("access.scope", Description = "scope", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Scope(Guid scopeId) => Act.Run();

                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId",
                    AbsentReason = "the tool lists across tenants without one")]
                [McpTool("access.optional", Description = "optional", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Optional(Guid? tenantId) => Act.Run();

                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantA")]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantB")]
                [McpTool("access.two", Description = "two", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Two(Guid tenantA, Guid tenantB) => Act.Run();

                [RequirePermission("items.write")]
                [McpTenancy(McpTenancyClass.Bound, ScopeArg = "scopeA")]
                [McpTenancy(McpTenancyClass.Bound, ScopeArg = "scopeB")]
                [McpTool("access.scopes", Description = "two scopes", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Scopes(Guid scopeA, Guid scopeB) => Act.Run();

                [RequirePermission("items.write")]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantA")]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantB")]
                [McpTool("access.same", Description = "two tenants", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Same(Guid tenantA, Guid tenantB) => Act.Run();

                [RequireTenantMember]
                [RequirePermission("items.write")]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
                [McpTool("order.all", Description = "role, stage and permission", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> All(Guid tenantId) => Act.Run();

                [RequirePermission("items.write")]
                [AuditPermissionDenial("item", "write", EntityIdRouteParameter = "itemId")]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId", ScopeArg = "scopeId")]
                [McpTool("scope.audit", Description = "audited scope and tenant", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Audited(Guid tenantId, Guid scopeId, Guid itemId) => Act.Run();
            }

            public class AccessPublic
            {
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId", ScopeArg = "scopeId")]
                [McpTool("access.public", Description = "public", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Public(Guid tenantId, Guid scopeId) => Act.Run();
            }

            public class NullPermissionTools
            {
                [RequirePermission(null!)]
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("perm.null", Description = "null permission", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Null() => Act.Run();
            }

            [Authorize]
            public class TextTenantTools
            {
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantA")]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantB")]
                [McpTool("access.text", Description = "text tenant", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Text(Guid tenantA, string tenantB) => Act.Run();
            }

            public class TenantTools
            {
                [RequirePermission("items.write")]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId",
                    AbsentReason = "the tool lists across tenants without one")]
                [McpTool("tenant.optional", Description = "optional tenant", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Optional(Guid? tenantId) => Act.Run();

                [RequirePermission("items.write")]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
                [McpTool("tenant.perm", Description = "tenant perm", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Perm(Guid tenantId) => Act.Run();

                [RequirePermission("items.write")]
                [AuditPermissionDenial("item", "write", EntityIdRouteParameter = "itemId")]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
                [McpTool("tenant.denied", Description = "tenant denied", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Denied(Guid tenantId, Guid itemId) => Act.Run();

                [RequirePermission("items.write")]
                [AuditPermissionDenial("item", "write")]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
                [McpTool("tenant.noentity", Description = "no entity", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> NoEntity(Guid tenantId) => Act.Run();

                [RequirePermission("items.write")]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantA")]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantB")]
                [McpTool("tenant.two", Description = "two tenants", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Two(Guid tenantA, Guid tenantB) => Act.Run();

                [RequirePermission("items.write")]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId", ScopeArg = "scopeId")]
                [McpTool("scope.both", Description = "scope and tenant", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Both(Guid tenantId, Guid scopeId) => Act.Run();

                [RequirePermission("items.write")]
                [McpTenancy(McpTenancyClass.Bound, ScopeArg = "scopeId")]
                [McpTool("scope.perm", Description = "scope perm", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Scope(Guid scopeId) => Act.Run();
            }
        }
        """;

    // A fixture of one tool class after the head, for the variants a diagnostic is read from.
    internal static string Variant(string tools) => Head + "\n" + tools + "\n}\n";

    internal sealed record Built(
        Assembly Assembly, ApiLiteMcpHostRegistration Registration, string Tools, string RegistrationText,
        Diagnostic[] Diagnostics);

    private static readonly Lazy<Built> Shared = new(() => Compile(Standard, loaded: true));

    internal static Built Fixture => Shared.Value;

    // Runs the generators over a fixture. loaded: also emit and load it, and register its MCP host.
    internal static Built Compile(string source, bool loaded = false)
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.UnitTests.dll" }
                .Select(f => Path.Combine(AppContext.BaseDirectory, f)));
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "Sec" + Guid.NewGuid().ToString("N"), source, references, uniqueName: false),
            new McpToolGenerator(), new RegistrationGenerator());
        var tools = run.Text("ApiLite.McpTools.g.cs");
        var registrationText = run.Text(RegistrationGenerator.McpHint);
        if (!loaded) return new Built(null!, null!, tools, registrationText, [.. run.Diagnostics]);

        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        var registration = Assert.Single(ApiLiteRegistry.McpHosts, h => h.Assembly == assembly.GetName().Name);
        return new Built(assembly, registration, tools, registrationText, [.. run.Diagnostics]);
    }

    internal sealed record Answer(bool IsError, string Text, string? Kind, string Wire);

    // What a call is given besides its caller: the request's HTTP context, whether the host registers a stage and an
    // authorizer, and a stage instance to register instead of the fixture's.
    internal sealed record Setup(
        HttpContext? Http = null, bool Stage = true, bool Authorizer = true, IAdmissionStage? Instance = null);

    // A tools/call the way /mcp serves it: the caller and the services of the request.
    internal static Answer Call(string tool, string arguments, string? caller, Setup? setup = null)
    {
        var (http, stage, authorizer, instance) = setup ?? new Setup();
        var services = new ServiceCollection();
        if (authorizer) services.AddSingleton<IAuthorizer, McpSecurityFixtures.Authorizer>();
        services.AddSingleton<IPermissionDenialAudit, McpSecurityFixtures.Audit>();
        services.AddSingleton<ITenantAccess, McpSecurityFixtures.TenantAccessDouble>();
        if (instance is not null) services.AddSingleton(instance);
        else if (stage) services.AddSingleton<IAdmissionStage, McpSecurityFixtures.Stage>();
        if (http is not null)
            services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = http });
        var provider = services.BuildServiceProvider();

        using var request = JsonDocument.Parse(
            $$$"""
            {"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"{{{tool}}}","arguments":{{{arguments}}}}}
            """);
        var wire = Fixture.Registration.Create(provider)
            .AnswerAsync(
                "tools/call", request.RootElement.Clone(), "2", new McpCaller(caller), provider, new ApiLiteOptions())
            .GetAwaiter().GetResult();
        return Read(wire);
    }

    internal static Answer Read(string wire)
    {
        if (wire.Length == 0) return new Answer(false, "", null, wire);
        using var document = JsonDocument.Parse(wire);
        var result = document.RootElement.GetProperty("result");
        var isError = result.TryGetProperty("isError", out var flag) && flag.GetBoolean();
        var text = result.GetProperty("content")[0].GetProperty("text").GetString() ?? "";
        string? kind = result.TryGetProperty("structuredContent", out var structured)
            && structured.TryGetProperty("kind", out var k) ? k.GetString() : null;
        return new Answer(isError, text, kind, wire);
    }

    internal static string Wrapper(string generated, string method)
    {
        var start = generated.IndexOf($"Task<string> {method}(", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{method} was not emitted:\n{generated}");
        var end = generated.IndexOf("Task<string> ", start + 1, StringComparison.Ordinal);
        return GeneratorCompileHarness.Flat(end < 0 ? generated[start..] : generated[start..end]);
    }
}
