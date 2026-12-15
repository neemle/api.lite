using System.Reflection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class VocabularyAuditTests
{
    public sealed class Planted
    {
        public sealed class TenantNamedType;

        public class NamedMember
        {
            public int TenantCount = 1;
            public string Clean { get; set; } = "";
            protected int Workspace = 3;
            internal int TenantInternal = 4;
            private int tenantPrivate = 5;
            public const string Constant = "my Tenant";

            public void WorkspaceMethod() { }

            public void Run(int workspaceId) => Workspace = workspaceId;

            public int Touch() => tenantPrivate + TenantInternal + Workspace;
        }

        public enum Kinds
        {
            Plain,
            Tenant,
        }

        [System.ComponentModel.Description("tenant is gone")]
        public sealed class Marked;

        [System.Diagnostics.DebuggerDisplay("x", Name = "workspace")]
        public sealed class MarkedNamed;

        public sealed class Generic<TTenant>;

        public sealed class Clean
        {
            internal int TenantInternal = 1;
            private int tenantPrivate = 2;

            public int Total(int count) => count + TenantInternal + tenantPrivate;
        }
    }

    private static string Root => LibraryTree.Root;

    public static TheoryData<string> Assemblies() => ["runtime", "generator", "runner"];

    private static Assembly Assembly(string name) => name switch
    {
        "runtime" => typeof(McpHost).Assembly,
        "generator" => typeof(ApiGenerator).Assembly,
        _ => typeof(Neemle.ApiLite.Runner.Bootstrap).Assembly,
    };

    [Theory(DisplayName = "[APIL-185 AC1] the text of a tree entry holds neither tenant nor workspace, in any case")]
    [InlineData("src")]
    [InlineData("docs")]
    [InlineData("demo")]
    [InlineData("README.md")]
    public void The_tree_names_neither_word(string entry)
    {
        var scanned = VocabularyAudit.Files(Root, entry);

        Assert.NotEmpty(scanned);
        Assert.Empty(VocabularyAudit.InTree(Root, entry));
    }

    [Fact(DisplayName = "[APIL-185 AC1] the audit reads the files it claims to: source, docs, demo and the readme")]
    public void The_audit_is_not_vacuous()
    {
        var files = VocabularyAudit.Files(Root, "src", "docs", "demo", "README.md");

        Assert.Contains("src/Neemle.ApiLite.Generator/McpToolGenerator.cs", files);
        Assert.Contains("src/Neemle.ApiLite.Generator/AnalyzerReleases.Unshipped.md", files);
        Assert.Contains("docs/diagnostics.md", files);
        Assert.Contains("demo/Items.cs", files);
        Assert.Contains("README.md", files);
        Assert.All(files, file => Assert.DoesNotContain("/obj/", "/" + file));
    }

    [Theory(DisplayName = "[APIL-185 AC1] the public API of a shipped assembly (types, members, parameters, "
        + "attribute arguments) names neither word")]
    [MemberData(nameof(Assemblies))]
    public void The_public_api_names_neither_word(string assembly)
    {
        var built = Assembly(assembly);

        Assert.NotEmpty(built.GetExportedTypes());
        Assert.Empty(PublicSurfaceAudit.Findings(built));
    }

    [Fact(DisplayName = "[APIL-185 AC1] the runtime's public API is read whole: it holds the host contract the audit "
        + "is about")]
    public void The_runtime_surface_is_read()
    {
        var names = typeof(McpHost).Assembly.GetExportedTypes().Select(t => t.Name).ToArray();

        Assert.Contains("IAuthorizer", names);
        Assert.Contains("ApiLiteModelAttribute", names);
        Assert.Contains("McpAccessAttribute", names);
    }

    [Fact(DisplayName = "[APIL-185 AC1] the demo's generated sources, its OpenAPI paths and schemas and its tools/list "
        + "name neither word")]
    public void The_demo_outputs_name_neither_word()
    {
        var demo = DemoBuild.Demo;
        var module = Assert.Single(ApiLiteRegistry.Modules, m => m.Assembly == demo.Assembly.GetName().Name);
        var outputs = demo.Generated.ToDictionary(file => file.Key, file => file.Value);
        outputs["openapi.paths"] = module.OpenApiPaths;
        outputs["openapi.schemas"] = module.OpenApiSchemas;
        outputs["tools/list"] = DemoBuild.ToolsList(demo);

        Assert.True(outputs["openapi.paths"].Length > 100);
        Assert.True(outputs["tools/list"].Length > 100);
        Assert.Empty(outputs.SelectMany(
            output => VocabularyAudit.InText(output.Value).Select(hit => output.Key + ":" + hit)));
    }

    [Theory(DisplayName = "[APIL-185 AC1] a host that has no tenant gets none from the library: the generated sources "
        + "and the answers of the org/project host name neither word")]
    [InlineData("rest")]
    [InlineData("mcp")]
    public void A_host_without_the_word_gets_none(string surface)
    {
        var rig = GateRigs.Create("org", surface, "keyed");
        var shape = HostShape.OrgProject;
        var build = surface == "rest" ? GateBuilds.Rest(shape, "keyed") : GateBuilds.Mcp(shape, "keyed");
        var answers = new[]
        {
            rig.Call("root", GateAssertions.Root).Raw, Refusal(rig), rig.Call("root", anonymous: true).Raw,
        };

        Assert.Empty(VocabularyAudit.InText(build.Text));
        Assert.All(answers, answer => Assert.Empty(VocabularyAudit.InText(answer)));
    }

    [Theory(DisplayName = "[APIL-185 AC1] control: the LeaseVibe-shaped host's own token is the one place the word "
        + "appears in what it generates, so the scan does see the word")]
    [InlineData("rest")]
    [InlineData("mcp")]
    public void The_adapter_host_shows_the_scan_sees_the_word(string surface)
    {
        var build = surface == "rest" ? GateBuilds.Rest(HostShape.LeaseVibe) : GateBuilds.Mcp(HostShape.LeaseVibe);

        Assert.NotEmpty(VocabularyAudit.InText(build.Text));
        Assert.Empty(VocabularyAudit.InText(
            build.Text.Replace(HostShape.LeaseVibe.Root, "x", StringComparison.Ordinal)
                .Replace(HostShape.LeaseVibe.RootFact, "X", StringComparison.Ordinal)
                .Replace(HostShape.LeaseVibe.ReachRoot, "y", StringComparison.Ordinal)
                .Replace(HostShape.LeaseVibe.GateRoot, "z", StringComparison.Ordinal)
                .Replace(HostShape.LeaseVibe.PermissionRoot, "w", StringComparison.Ordinal)
                .Replace(HostShape.LeaseVibe.ParentOfChild, "v", StringComparison.Ordinal)));
    }

    [Fact(DisplayName = "[APIL-185 AC1] the allow-list is exactly the migration page, and nothing else is excused")]
    public void The_allow_list_is_the_migration_page()
    {
        using var temp = new TempTree();
        temp.Write("src/a.cs", "var Tenant = 1;\n");
        temp.Write("docs/migration-model-declaration.md", "tenant workspace\n");
        temp.Write("docs/other.md", "ok\nthe Workspace\n");
        temp.Write("demo/b.txt", "TENANT\n");
        temp.Write("README.md", "clean\n");
        temp.Write("src/bin/x.cs", "tenant\n");
        temp.Write("src/obj/y.cs", "tenant\n");

        var found = VocabularyAudit.InTree(temp.Path, "src", "docs", "demo", "README.md");

        Assert.Equal(["docs/migration-model-declaration.md"], VocabularyAudit.AllowList);
        Assert.Equal(["demo/b.txt:1:tenant", "docs/other.md:2:workspace", "src/a.cs:1:tenant"], found);
        Assert.Contains("docs/migration-model-declaration.md", VocabularyAudit.Files(temp.Path, "docs"));
        Assert.DoesNotContain("src/bin/x.cs", VocabularyAudit.Files(temp.Path, "src"));
    }

    [Fact(DisplayName = "[APIL-185 AC1] a binary file is skipped and a missing entry is an error, not a pass")]
    public void A_binary_file_is_skipped_and_a_missing_entry_fails()
    {
        using var temp = new TempTree();
        File.WriteAllBytes(Path.Combine(temp.Path, "x.bin"), [116, 101, 110, 97, 110, 116, 0, 1]);
        temp.Write("y.txt", "clean\n");

        Assert.Equal(["y.txt"], VocabularyAudit.Files(temp.Path, "x.bin", "y.txt"));
        Assert.Throws<DirectoryNotFoundException>(() => VocabularyAudit.Files(temp.Path, "absent"));
    }

    [Theory(DisplayName = "[APIL-185 AC1] the text scan catches each spelling of the two words")]
    [InlineData("Tenant")]
    [InlineData("TENANT")]
    [InlineData("a tenantId b")]
    [InlineData("MyTenants")]
    [InlineData("workspace")]
    [InlineData("WorkSpace")]
    [InlineData("workspaces")]
    public void The_scan_catches_the_spellings(string text) => Assert.NotEmpty(VocabularyAudit.InText(text));

    [Theory(DisplayName = "[APIL-185 AC1] the text scan leaves other words alone")]
    [InlineData("")]
    [InlineData("tenan")]
    [InlineData("work space")]
    [InlineData("model, org and project")]
    public void The_scan_leaves_other_words_alone(string text) => Assert.Empty(VocabularyAudit.InText(text));

    [Theory(DisplayName = "[APIL-185 AC1] the public-API scan catches a planted word in a type, member, parameter, "
        + "constant, enum value, generic parameter and attribute argument")]
    [InlineData(typeof(Planted.TenantNamedType))]
    [InlineData(typeof(Planted.NamedMember))]
    [InlineData(typeof(Planted.Kinds))]
    [InlineData(typeof(Planted.Marked))]
    [InlineData(typeof(Planted.MarkedNamed))]
    [InlineData(typeof(Planted.Generic<>))]
    public void The_surface_scan_catches_the_planted_word(Type type) =>
        Assert.NotEmpty(PublicSurfaceAudit.Findings([type]));

    [Fact(DisplayName = "[APIL-185 AC1] the public-API scan names the place of each planted member and skips what is "
        + "not public")]
    public void The_surface_scan_names_the_place()
    {
        var found = PublicSurfaceAudit.Findings([typeof(Planted.NamedMember)]);

        Assert.Contains(found, f => f.Contains("TenantCount", StringComparison.Ordinal));
        Assert.Contains(found, f => f.Contains("WorkspaceMethod", StringComparison.Ordinal));
        Assert.Contains(found, f => f.Contains("workspaceId", StringComparison.Ordinal));
        Assert.Contains(found, f => f.Contains("my Tenant", StringComparison.Ordinal));
        Assert.Contains(found, f => f.Contains("Workspace", StringComparison.Ordinal));
        Assert.DoesNotContain(found, f => f.Contains("TenantInternal", StringComparison.Ordinal));
        Assert.DoesNotContain(found, f => f.Contains("tenantPrivate", StringComparison.Ordinal));
        Assert.Empty(PublicSurfaceAudit.Findings([typeof(Planted.Clean)]));
    }

    private static string Refusal(IGateRig rig)
    {
        rig.Set("Granted", false);
        return rig.Call("root", GateAssertions.Root).Raw;
    }
}
