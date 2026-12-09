using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ModelChainStartupTests
{
    private const string Models = """
        [assembly: ApiLiteModel("orgId", typeof(string), typeof(ChainOrgAccess), Reach = nameof(ChainOrgAccess.OrgReach),
            Permission = nameof(ChainOrgAccess.OrgPermission))]
        [assembly: ApiLiteModel("projectId", typeof(int), typeof(ChainProjectAccess),
            Reach = nameof(ChainProjectAccess.ProjectReach), Parent = "orgId",
            ParentOf = nameof(ChainProjectAccess.OrgOfProject))]
        [assembly: ApiLiteModel("jobId", typeof(long), typeof(ChainJobAccess), Reach = nameof(ChainJobAccess.JobReach),
            Parent = "projectId", ParentOf = nameof(ChainJobAccess.ProjectOfJob))]

        """;

    private const string Types = """
        public sealed class ChainOrgAccess
        {
            public Task<bool> OrgReach(Guid caller, string id) => Task.FromResult(true);
            public Task<bool> OrgPermission(Guid caller, string id, string permission) => Task.FromResult(true);
        }

        public sealed class ChainProjectAccess
        {
            public Task<bool> ProjectReach(Guid caller, int id) => Task.FromResult(true);
            public Task<string?> OrgOfProject(int id) => Task.FromResult<string?>("acme");
        }

        public sealed class ChainJobAccess
        {
            public Task<bool> JobReach(Guid caller, long id) => Task.FromResult(true);
            public Task<int?> ProjectOfJob(long id) => Task.FromResult<int?>(7);
        }

        [ApiController("chain")]
        public sealed class ChainController
        {
            [Authorize] [Get("jobs/{jobId}")] public Task<IResult> Job(long jobId) => null!;
            [Authorize] [Get("projects/{projectId}")] public Task<IResult> Project(int projectId) => null!;
            [Authorize] [RequirePermission("p")] [Get("orgs/{orgId}")] public Task<IResult> Org(string orgId) => null!;
        }
        """;

    private static Assembly Build()
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.Tests.dll" }.Select(f => Path.Combine(AppContext.BaseDirectory, f)));
        var trees = new[]
        {
            GeneratorCompileHarness.Parse(ModelRestHosts.Usings + Models, null, "Declarations.cs"),
            GeneratorCompileHarness.Parse(ModelRestHosts.Usings + Types, null, "Types.cs"),
        };
        var compilation = GeneratorCompileHarness.Compile("Chain" + Guid.NewGuid().ToString("N"), trees, references);
        var run = GeneratorCompileHarness.Run(
            compilation, new ApiGenerator(), new OpenApiGenerator(), new McpToolGenerator(), new RegistrationGenerator());
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        return GeneratorCompileHarness.EmitAndLoad(run);
    }

    private static List<string> Missing(Assembly assembly, params string[] registered)
    {
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        var module = Assert.Single(ApiLiteRegistry.Modules, m => m.Assembly == assembly.GetName().Name);
        var services = new ServiceCollection().AddApiLite();
        foreach (var name in registered) services.AddSingleton(assembly.GetType(name)!);
        return ApiLiteExtensions.Missing(
            services.BuildServiceProvider().GetRequiredService<IServiceProviderIsService>(), [module]).ToList();
    }

    private static bool Needs(List<string> missing, string service, string action) =>
        missing.Any(m => m.StartsWith("- " + service + ", needed by ", StringComparison.Ordinal)
            && m.Contains("ChainController." + action, StringComparison.Ordinal));

    [Fact(DisplayName = "start-up requires every service of the chain below the root for a deep route, and not the "
                        + "root's service unless a permission is asked of it")]
    public void A_deep_route_requires_the_job_and_project_services()
    {
        var missing = Missing(Build());

        Assert.True(Needs(missing, "ChainJobAccess", "Job"));
        Assert.True(Needs(missing, "ChainProjectAccess", "Job"));
        Assert.False(Needs(missing, "ChainOrgAccess", "Job"));
        Assert.True(Needs(missing, "ChainProjectAccess", "Project"));
        Assert.False(Needs(missing, "ChainJobAccess", "Project"));
        Assert.False(Needs(missing, "ChainOrgAccess", "Project"));
        Assert.True(Needs(missing, "ChainOrgAccess", "Org"));
    }

    [Fact(DisplayName = "start-up names the middle service of the chain when only the job service is registered")]
    public void A_registered_job_service_leaves_the_project_service_missing()
    {
        var missing = Missing(Build(), "ChainJobAccess", "ChainOrgAccess");

        Assert.False(Needs(missing, "ChainJobAccess", "Job"));
        Assert.True(Needs(missing, "ChainProjectAccess", "Job"));
        Assert.True(Needs(missing, "ChainProjectAccess", "Project"));
    }

    [Fact(DisplayName = "start-up passes for the deep route once the three services are registered")]
    public void Registered_services_of_the_chain_are_not_missing()
    {
        var missing = Missing(Build(), "ChainJobAccess", "ChainProjectAccess", "ChainOrgAccess");

        Assert.DoesNotContain(missing, m => m.StartsWith("- Chain", StringComparison.Ordinal));
    }
}
