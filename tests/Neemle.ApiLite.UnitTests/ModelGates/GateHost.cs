using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;

namespace Neemle.ApiLite.Tests;

internal static class GateHost
{
    internal const string Types = """
        public sealed class OrgAdminAttribute : Attribute { }

        public sealed class OrgMemberAttribute : Attribute { }

        public sealed class ProjectEditAttribute : Attribute { }

        public sealed class ProjectNamedAttribute(string name) : Attribute { public string Name { get; } = name; }

        public sealed class ProjectEitherAttribute : Attribute
        {
            public ProjectEitherAttribute() { }
            public ProjectEitherAttribute(string name) { }
        }

        public sealed class OrgAuditor : Attribute { }

        [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
        public sealed class ProjectRuleAttribute(string name) : Attribute { public string Name { get; } = name; }

        namespace Foreign1 { public sealed class OrgAdminAttribute : Attribute { } }

        namespace Foreign2 { public sealed class ProjectEditAttribute : Attribute { } }

        namespace Foreign3 { public sealed class ProjectNamedAttribute(string name) : Attribute { } }

        public sealed class GateAccess
        {
            public Task<bool> OrgReach(Guid caller, Guid id) => Task.FromResult(true);
            public Task<bool> ProjectReach(Guid caller, Guid id) => Task.FromResult(true);
            public Task<Guid?> OrgOfProject(Guid id) => Task.FromResult<Guid?>(null);
            public Task<bool> OrgAdmin(Guid caller, Guid id) => Task.FromResult(true);
            public Task<bool> OrgMember(Guid caller, Guid id) => Task.FromResult(true);
            public Task<bool> ProjectEdit(Guid caller, Guid id) => Task.FromResult(true);
            public Task<bool> ProjectNamed(Guid caller, Guid id, string name) => Task.FromResult(true);
            public Task Record(Guid actor, Guid orgId, string entityType, Guid entityId, string attempted) =>
                Task.CompletedTask;
        }
        """;

    internal const string Models = """
        [assembly: ApiLiteModel("orgId", typeof(Guid), typeof(GateAccess), Reach = nameof(GateAccess.OrgReach))]
        [assembly: ApiLiteModel("projectId", typeof(Guid), typeof(GateAccess), Reach = nameof(GateAccess.ProjectReach),
            Parent = "orgId", ParentOf = nameof(GateAccess.OrgOfProject))]

        """;

    internal const string Gates = """
        [assembly: ApiLiteGate(typeof(OrgAdminAttribute), Model = "orgId", Method = nameof(GateAccess.OrgAdmin))]
        [assembly: ApiLiteGate(typeof(OrgMemberAttribute), Model = "orgId", Method = nameof(GateAccess.OrgMember))]
        [assembly: ApiLiteGate(typeof(ProjectEditAttribute), Model = "projectId",
            Method = nameof(GateAccess.ProjectEdit))]
        [assembly: ApiLiteGate(typeof(ProjectNamedAttribute), Model = "projectId",
            Method = nameof(GateAccess.ProjectNamed))]
        [assembly: ApiLiteGate(typeof(ProjectEitherAttribute), Model = "projectId",
            Method = nameof(GateAccess.ProjectNamed))]
        [assembly: ApiLiteGate(typeof(OrgAuditor), Model = "orgId", Method = nameof(GateAccess.OrgAdmin))]
        [assembly: ApiLiteGate(typeof(ProjectRuleAttribute), Model = "projectId",
            Method = nameof(GateAccess.ProjectNamed))]

        """;

    internal const string Declarations = Models + Gates;

    internal const string DenialAudit =
        "[assembly: ApiLiteDenialAudit(typeof(GateAccess), nameof(GateAccess.Record))]\n";

    internal static string Controller(string members, string attributes = "") =>
        "[ApiController" + attributes + "]\npublic sealed class C\n{\n    public C() { }\n" + members + "\n}\n";

    internal static CSharpCompilation Compile(
        string members, string attributes = "", string declarations = Declarations)
    {
        var trees = new[]
        {
            GeneratorCompileHarness.Parse(DeclarationFixture.Usings + declarations, null, "Declarations.cs"),
            GeneratorCompileHarness.Parse(DeclarationFixture.Usings + Types, null, "Types.cs"),
            GeneratorCompileHarness.Parse(
                DeclarationFixture.Usings + "using Neemle.ApiLite;\n" + Controller(members, attributes), null,
                "Controller.cs"),
        };
        return GeneratorCompileHarness.Compile("Gated" + Guid.NewGuid().ToString("N"), trees,
            GeneratorCompileHarness.PlatformReferences());
    }

    internal static GeneratorCompileHarness.Outcome Run(
        string members, string attributes = "", string declarations = Declarations) =>
        GeneratorCompileHarness.Run(Compile(members, attributes, declarations), new ApiGenerator());

    internal static Diagnostic[] Reported(GeneratorCompileHarness.Outcome run, string id) =>
        [.. run.Diagnostics.Where(d => d.Id == id)];

    internal static string[] Ids(GeneratorCompileHarness.Outcome run) =>
        [.. run.Diagnostics.Select(d => d.Id).Where(i => i.StartsWith("APILITE", StringComparison.Ordinal))
            .Distinct().Order(StringComparer.Ordinal)];

    internal static IMethodSymbol Method(CSharpCompilation compilation, string name) =>
        compilation.GetTypeByMetadataName("C")!.GetMembers(name).OfType<IMethodSymbol>().Single();
}
