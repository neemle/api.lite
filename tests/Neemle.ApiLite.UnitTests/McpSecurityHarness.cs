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
    internal static IServiceCollection AddDeclared(IServiceCollection services) => services
        .AddSingleton<IAuthorizer, McpSecurityFixtures.Authorizer>()
        .AddSingleton<McpSecurityFixtures.DeclaredAccess>()
        .AddSingleton<McpSecurityFixtures.DeclaredAudit>()
        .AddSingleton<IAdmissionStage, McpSecurityFixtures.Stage>();

    internal static Answer Of(ChainReply reply) =>
        reply.Status == 200 ? Read(reply.Body) : new Answer(true, reply.Body, null, reply.Body);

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
            public partial class SecMcp : McpHost;
        """;

    // ---- The declared form (APIL-192, the target contract of APIL-143) ---------------------------------------------
    // The fixture over declared models, LeaseVibe-shaped: tenantId, a Guid root with Reach, Resolve and Permission, and
    // scopeId, a Guid under it (Parent tenantId, ParentOf ScopeTenantId). The service of both models is
    // McpSecurityFixtures.DeclaredAccess and the denial audit is McpSecurityFixtures.DeclaredAudit.
    internal const string DeclaredModels = """
        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(McpSecurityFixtures.DeclaredAccess),
            Reach = nameof(McpSecurityFixtures.DeclaredAccess.CanAccessTenant),
            Resolve = nameof(McpSecurityFixtures.DeclaredAccess.TenantResolve)
            , Permission = nameof(McpSecurityFixtures.DeclaredAccess.TenantPermission))]
        [assembly: ApiLiteModel("scopeId", typeof(Guid), typeof(McpSecurityFixtures.DeclaredAccess),
            Reach = nameof(McpSecurityFixtures.DeclaredAccess.CanAccessScope), Parent = "tenantId",
            ParentOf = nameof(McpSecurityFixtures.DeclaredAccess.ScopeTenantId))]
        [assembly: ApiLiteGate(typeof(Sec.SecOwnerAttribute), Model = "tenantId",
            Method = nameof(McpSecurityFixtures.DeclaredAccess.TenantOwner))]
        [assembly: ApiLiteGate(typeof(Sec.SecMemberAttribute), Model = "tenantId",
            Method = nameof(McpSecurityFixtures.DeclaredAccess.IsTenantMember))]
        [assembly: ApiLiteGate(typeof(Sec.SecOwnerOrPermissionAttribute), Model = "tenantId",
            Method = nameof(McpSecurityFixtures.DeclaredAccess.TenantOwnerOrPermission))]
        [assembly: ApiLiteGate(typeof(Sec.SecScopeMutateAttribute), Model = "scopeId",
            Method = nameof(McpSecurityFixtures.DeclaredAccess.CanMutateScope))]
        [assembly: ApiLiteDenialAudit(typeof(McpSecurityFixtures.DeclaredAudit),
            nameof(McpSecurityFixtures.DeclaredAudit.Record))]
        """;

    private const string DeclaredGateTypes = """
            public sealed class SecOwnerAttribute : Attribute { }

            public sealed class SecMemberAttribute : Attribute { }

            public sealed class SecOwnerOrPermissionAttribute(string key) : Attribute
            {
                public string Key { get; } = key;
            }

            public sealed class SecScopeMutateAttribute : Attribute { }

        """;

    // The head of the declared form: Head with the declarations after its usings, the gate attribute types, and a host
    // that overrides nothing (the declared form asks the models).
    internal static string DeclaredHead => DeclareHead();

    private static string DeclareHead()
    {
        const string usings = "using Neemle.ApiLite.Tests;";
        const string host = "    [McpToolHost]";
        var hostAt = Head.IndexOf(host, StringComparison.Ordinal);
        Assert.True(hostAt > 0 && Head.Contains(usings, StringComparison.Ordinal), "the Head changed shape");
        return Head[..hostAt].Replace(
                usings, "using Neemle.ApiLite.Declarations;\n" + usings + "\n\n" + DeclaredModels, StringComparison.Ordinal)
            + DeclaredGateTypes + host + "\n    public partial class SecMcp : McpHost;\n";
    }

    internal static string DeclaredStandard => DeclaredHead + """

            public class OpenTools
            {
                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("open.ping", Description = "ping", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Ping() => Act.Run();
            }

            public class MixedTools
            {
                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("mixed.public", Description = "public", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Public() => Act.Run();

                [Authorize]
                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("mixed.auth", Description = "auth", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Auth() => Act.Run();

                [RequirePermission("items.write")]
                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("mixed.perm", Description = "perm", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Perm() => Act.Run();

                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("mixed.current", Description = "current", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Current([CurrentUser] Guid userId) => Act.Run();
            }

            [Authorize]
            public class ClassTools
            {
                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("class.a", Description = "a", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> A() => Act.Run();

                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("class.b", Description = "b", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> B() => Act.Run();
            }

            [Authorize]
            public class RoleTools
            {
                [SecOwner]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("role.owner", Description = "owner", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Owner(Guid tenantId) => Act.Run();

                [SecMember]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("role.member", Description = "member", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Member(Guid tenantId) => Act.Run();

                [SecOwnerOrPermission("items.either")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("role.either", Description = "either", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Either(Guid tenantId) => Act.Run();

                [SecScopeMutate]
                [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
                [McpTool("role.mutate", Description = "mutate", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Mutate(Guid scopeId) => Act.Run();
            }

            public class RoleWithoutAuthorize
            {
                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("role.noauth", Description = "no authenticate", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> NoAuth(Guid tenantId) => Act.Run();
            }

            [Authorize]
            public class AuthorizedBase { }

            public class DerivedTools : AuthorizedBase
            {
                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("derived.ping", Description = "derived", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Ping() => Act.Run();
            }

            [Authorize]
            public class AccessTools
            {
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("access.tenant", Description = "tenant", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Tenant(Guid tenantId) => Act.Run();

                [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
                [McpTool("access.scope", Description = "scope", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Scope(Guid scopeId) => Act.Run();

                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId",
                    AbsentReason = "the tool lists across tenants without one")]
                [McpTool("access.optional", Description = "optional", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Optional(Guid? tenantId) => Act.Run();

                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantA")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantB")]
                [McpTool("access.two", Description = "two", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Two(Guid tenantA, Guid tenantB) => Act.Run();

                [RequirePermission("items.write")]
                [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeA")]
                [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeB")]
                [McpTool("access.scopes", Description = "two scopes", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Scopes(Guid scopeA, Guid scopeB) => Act.Run();

                [RequirePermission("items.write")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantA")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantB")]
                [McpTool("access.same", Description = "two tenants", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Same(Guid tenantA, Guid tenantB) => Act.Run();

                [SecMember]
                [RequirePermission("items.write")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("order.all", Description = "role, stage and permission", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> All(Guid tenantId) => Act.Run();

                [RequirePermission("items.write")]
                [AuditPermissionDenial("item", "write", EntityIdRouteParameter = "itemId")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
                [McpTool("scope.audit", Description = "audited scope and tenant", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Audited(Guid tenantId, Guid scopeId, Guid itemId) => Act.Run();
            }

            public class AccessPublic
            {
                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("access.public", Description = "public", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Public(Guid tenantId, Guid scopeId) => Act.Run();
            }

            public class NullPermissionTools
            {
                [RequirePermission(null!)]
                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("perm.null", Description = "null permission", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Null() => Act.Run();
            }

            [Authorize]
            public class TextTenantTools
            {
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantA")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantB")]
                [McpTool("access.text", Description = "text tenant", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Text(Guid tenantA, string tenantB) => Act.Run();
            }

            public class TenantTools
            {
                [RequirePermission("items.write")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId",
                    AbsentReason = "the tool lists across tenants without one")]
                [McpTool("tenant.optional", Description = "optional tenant", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Optional(Guid? tenantId) => Act.Run();

                [RequirePermission("items.write")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("tenant.perm", Description = "tenant perm", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Perm(Guid tenantId) => Act.Run();

                [RequirePermission("items.write")]
                [AuditPermissionDenial("item", "write", EntityIdRouteParameter = "itemId")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("tenant.denied", Description = "tenant denied", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Denied(Guid tenantId, Guid itemId) => Act.Run();

                [RequirePermission("items.write")]
                [AuditPermissionDenial("item", "write")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("tenant.noentity", Description = "no entity", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> NoEntity(Guid tenantId) => Act.Run();

                [RequirePermission("items.write")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantA")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantB")]
                [McpTool("tenant.two", Description = "two tenants", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Two(Guid tenantA, Guid tenantB) => Act.Run();

                [RequirePermission("items.write")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
                [McpTool("scope.both", Description = "scope and tenant", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Both(Guid tenantId, Guid scopeId) => Act.Run();

                [RequirePermission("items.write")]
                [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
                [McpTool("scope.perm", Description = "scope perm", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Scope(Guid scopeId) => Act.Run();
            }
        }
        """;

    // A fixture of one tool class after the declared head, for the variants a diagnostic is read from.
    internal static string DeclaredVariant(string tools) => DeclaredHead + "\n" + tools + "\n}\n";

    private const string RootPermission =
        ", Permission = nameof(McpSecurityFixtures.DeclaredAccess.TenantPermission)";

    internal static string DeclaredPlainVariant(string tools) =>
        DeclaredVariant(tools).Replace(RootPermission, "", StringComparison.Ordinal);

    private static readonly Lazy<Built> PlainShared = new(() => Compile(
        DeclaredStandard.Replace(RootPermission, "", StringComparison.Ordinal), loaded: true));

    internal static Built DeclaredPlainFixture => PlainShared.Value;

    private static readonly Lazy<Built> DeclaredShared = new(() => Compile(DeclaredStandard, loaded: true));

    internal static Built DeclaredFixture => DeclaredShared.Value;

    // A tools/call against any Built the way /mcp serves it: it registers the doubles that Built asks for, the model
    // service and the denial audit when it declares models, the tenant access and permission audit when it does not.
    internal static Answer CallOn(Built built, string tool, string arguments, string? caller, Setup? setup = null)
    {
        var (http, stage, authorizer, instance) = setup ?? new Setup();
        var services = new ServiceCollection();
        if (authorizer) services.AddSingleton<IAuthorizer, McpSecurityFixtures.Authorizer>();
        if (built.Assembly.GetCustomAttributes(typeof(Neemle.ApiLite.Declarations.ApiLiteModelAttribute), false).Length > 0)
        {
            services.AddSingleton<McpSecurityFixtures.DeclaredAccess>();
            services.AddSingleton<McpSecurityFixtures.DeclaredAudit>();
        }
        else
        {
            services.AddSingleton<IPermissionDenialAudit, McpSecurityFixtures.Audit>();
            services.AddSingleton<ITenantAccess, McpSecurityFixtures.TenantAccessDouble>();
        }

        if (instance is not null) services.AddSingleton(instance);
        else if (stage) services.AddSingleton<IAdmissionStage, McpSecurityFixtures.Stage>();
        if (http is not null)
            services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = http });
        var provider = services.BuildServiceProvider();

        using var request = JsonDocument.Parse(
            $$$"""
            {"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"{{{tool}}}","arguments":{{{arguments}}}}}
            """);
        var wire = built.Registration.Create(provider)
            .AnswerAsync(
                "tools/call", request.RootElement.Clone(), "2", new McpCaller(caller), provider, new ApiLiteOptions())
            .GetAwaiter().GetResult();
        return Read(wire);
    }

    internal sealed record Built(
        Assembly Assembly, ApiLiteMcpHostRegistration Registration, string Tools, string RegistrationText,
        Diagnostic[] Diagnostics);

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
