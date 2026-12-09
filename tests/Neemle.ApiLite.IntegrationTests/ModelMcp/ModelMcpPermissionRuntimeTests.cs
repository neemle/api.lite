using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Integration")]
public sealed class ModelMcpPermissionRuntimeTests
{
    private static readonly Guid Caller = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Tenant = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid Item = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private const string Source = ModelRestHosts.Usings + """
        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(RtAccess), Reach = nameof(RtAccess.CanAccess),
            Permission = nameof(RtAccess.Permitted))]
        [assembly: ApiLiteFacts(typeof(RtFacts))]
        [assembly: ApiLiteDenialAudit(typeof(RtAudit), nameof(RtAudit.Record))]

        public static class RtLog
        {
            public static readonly List<string> Entries = [];
            public static bool Grant = true;
        }

        public sealed class RtFacts
        {
            private static readonly object Key = new();

            public Guid? TenantId { get; set; }

            public static RtFacts Of(HttpContext ctx)
            {
                if (ctx.Items.TryGetValue(Key, out var stored) && stored is RtFacts facts) return facts;
                var created = new RtFacts();
                ctx.Items[Key] = created;
                return created;
            }
        }

        public sealed class RtStage : IAdmissionStage
        {
            public ValueTask<bool> AdmitAsync(HttpContext ctx)
            {
                RtLog.Entries.Add("stage:" + RtFacts.Of(ctx).TenantId);
                return ValueTask.FromResult(true);
            }
        }

        public sealed class RtAccess
        {
            public Task<bool> CanAccess(Guid caller, Guid id) => Task.FromResult(true);

            public Task<bool> Permitted(Guid caller, Guid id, string permission)
            {
                RtLog.Entries.Add("permission:" + id + ":" + permission);
                return Task.FromResult(RtLog.Grant);
            }
        }

        public sealed class RtAudit
        {
            public Task Record(Guid actor, string entityType, Guid entityId, string attempted, Guid tenantId)
            {
                RtLog.Entries.Add($"audit:{actor}:{entityType}:{entityId}:{attempted}:{tenantId}");
                return Task.CompletedTask;
            }
        }

        public sealed class RtAuthorizer : IAuthorizer
        {
            public Task<bool> HasPermissionAsync(string userId, string permission, Guid? tenantId) =>
                Task.FromResult(true);
        }

        namespace Rt
        {
            public sealed record Row(string Id);

            public static class RowView
            {
                public static string Render(Row row) => "row:" + row.Id;
            }

            [Authorize]
            public class RtTools
            {
                [RequirePermission("items.write")]
                [AuditPermissionDenial("item", "write", EntityIdRouteParameter = "item")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("rt.write", Description = "write", Mask = "Masked", View = typeof(RowView))]
                public Task<Outcome<Row>> Write(Guid tenantId, Guid item) =>
                    Task.FromResult(Outcome<Row>.Ok(new Row(item.ToString())));
            }

            [McpToolHost]
            public partial class RtHost : McpHost;
        }
        """;

    private static readonly Lazy<(Assembly Assembly, ApiLiteMcpHostRegistration Registration)> Built = new(() =>
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.Tests.dll" }
                .Select(file => Path.Combine(AppContext.BaseDirectory, file)));
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("RtMcp" + Guid.NewGuid().ToString("N"), Source, references,
                uniqueName: false),
            new McpToolGenerator(), new RegistrationGenerator(), new JsonCodecGenerator(), new ValidationGenerator());
        AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return (assembly, Assert.Single(ApiLiteRegistry.McpHosts, h => h.Assembly == assembly.GetName().Name));
    });

    private static ServiceProvider Provider(HttpContext? context)
    {
        var services = new ServiceCollection();
        var assembly = Built.Value.Assembly;
        services.AddSingleton(assembly.GetType("RtAccess")!);
        services.AddSingleton(assembly.GetType("RtAudit")!);
        services.AddSingleton(typeof(IAuthorizer), assembly.GetType("RtAuthorizer")!);
        services.AddSingleton(typeof(IAdmissionStage), assembly.GetType("RtStage")!);
        if (context is not null)
            services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = context });
        return services.BuildServiceProvider();
    }

    private static List<string> Log() =>
        (List<string>)Built.Value.Assembly.GetType("RtLog")!.GetField("Entries")!.GetValue(null)!;

    private static void Grant(bool granted)
    {
        Log().Clear();
        Built.Value.Assembly.GetType("RtLog")!.GetField("Grant")!.SetValue(null, granted);
    }

    private static Guid? FactsOf(HttpContext context)
    {
        var facts = Built.Value.Assembly.GetType("RtFacts")!.GetMethod("Of")!.Invoke(null, [context])!;
        return (Guid?)facts.GetType().GetProperty("TenantId")!.GetValue(facts);
    }

    private static string Call(ServiceProvider provider)
    {
        using var request = JsonDocument.Parse(
            $$$$"""
            {"jsonrpc":"2.0","id":2,"method":"tools/call",
            "params":{"name":"rt.write","arguments":{"tenantId":"{{{{Tenant}}}}","item":"{{{{Item}}}}"}}}
            """);
        return Built.Value.Registration.Create(provider)
            .AnswerAsync(
                "tools/call", request.RootElement.Clone(), "2", new McpCaller(Caller.ToString()), provider,
                new ApiLiteOptions())
            .GetAwaiter().GetResult();
    }

    [Fact(DisplayName = "a call on a real request hands the stage the stamped facts and asks the root permission "
        + "after it")]
    public void The_real_request_carries_the_stamped_facts()
    {
        Grant(true);
        var context = new DefaultHttpContext();

        var wire = Call(Provider(context));

        Assert.DoesNotContain("isError\":true", wire, StringComparison.Ordinal);
        Assert.Equal([$"stage:{Tenant}", $"permission:{Tenant}:items.write"], Log());
        Assert.Equal(Tenant, FactsOf(context));
    }

    [Fact(DisplayName = "a refused permission answers the Forbidden tool error and files the row through the "
        + "declared audit service")]
    public void A_refused_permission_files_the_declared_row()
    {
        Grant(false);

        var wire = Call(Provider(new DefaultHttpContext()));

        Assert.Contains("\"isError\":true", wire, StringComparison.Ordinal);
        Assert.Contains("Forbidden", wire, StringComparison.Ordinal);
        Assert.Equal(
            [$"stage:{Tenant}", $"permission:{Tenant}:items.write", $"audit:{Caller}:item:{Item}:write:{Tenant}"],
            Log());
    }

    [Fact(DisplayName = "the start-up requirements name the declared access, audit and authorizer services and not "
        + "the removed audit service")]
    public void The_requirements_name_the_declared_services()
    {
        var assembly = Built.Value.Assembly;
        var needed = Built.Value.Registration.Requires!.Select(r => r.Service).ToArray();

        Assert.Contains(assembly.GetType("RtAccess")!, needed);
        Assert.Contains(assembly.GetType("RtAudit")!, needed);
        Assert.Contains(typeof(IAuthorizer), needed);
        Assert.DoesNotContain(needed, t => t.Name == "IPermissionDenialAudit");
    }

    [Fact(DisplayName = "a host that registered every service but the declared audit service is refused at start-up "
        + "naming that service alone")]
    public void A_missing_audit_service_is_named()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAuthenticator>(new StubAuthenticator(Caller.ToString()));
        services.AddSingleton(Built.Value.Assembly.GetType("RtAccess")!);
        services.AddSingleton(typeof(IAuthorizer), Built.Value.Assembly.GetType("RtAuthorizer")!);
        using var host = services.BuildServiceProvider();

        var missing = ApiLiteExtensions.Missing(
            host.GetRequiredService<IServiceProviderIsService>(), [], [Built.Value.Registration]);

        var line = Assert.Single(missing);
        Assert.Contains("RtAudit", line, StringComparison.Ordinal);
    }
}
