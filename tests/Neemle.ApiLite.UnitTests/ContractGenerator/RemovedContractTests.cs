using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RemovedContractTests
{
    private static readonly string[] RemovedNames =
    [
        "AccessMode.Legacy", "AccessMode.Free", "ModeOf", "Bridged", "ReadScopes", "LegacyDeclarations", "AdmitTenancy",
        "TenantStampMember", "ScopeStampMember", "ApiLiteTenantAccess", "ApiLiteTenantRouteToken",
        "ApiLiteScopeRouteToken", "ApiLiteRequestFacts",
    ];

    private const string PermissionRoute =
        "[Authorize] [RequirePermission(\"p\")] [Get(\"t/{tenantId}\")] "
        + "public Task<IResult> T(Guid tenantId) => null!;";

    private const string Tool = "[McpTool(\"t.x\", Description = \"d\", Mask = \"m\", " + ModelMcpRun.Tool + ")]";

    private static string Tools(string attributes, string signature) => ModelMcpRun.Free($$"""
        [Authorize]
        public class T
        {
            {{attributes}}
            {{Tool}}
            public Task<Outcome<Thing>> X({{signature}}) => Act.Run();
        }
        """);

    [Fact(DisplayName = "[APIL-199] AC1: the generator, the package assets and the runner name nothing of the removed "
        + "modes, bindings and build properties")]
    public void The_removed_names_are_gone()
    {
        var files = new[] { "src/Neemle.ApiLite.Generator", "src/Neemle.ApiLite/assets", "src/Neemle.ApiLite.Runner" }
            .SelectMany(top => LibraryTree.SourceFiles(Path.Combine([LibraryTree.Root, .. top.Split('/')]), "*"))
            .ToArray();

        var found = files.SelectMany(file => RemovedNames
            .Where(name => File.ReadAllText(file).Contains(name, StringComparison.Ordinal))
            .Select(name => Path.GetRelativePath(LibraryTree.Root, file) + ": " + name));

        Assert.Contains(files, f => f.EndsWith("Neemle.ApiLite.props", StringComparison.Ordinal));
        Assert.Contains(files, f => f.EndsWith("McpToolGenerator.cs", StringComparison.Ordinal));
        Assert.Empty(found);
    }

    [Theory(DisplayName = "[APIL-199] AC2: the generated-source scan of the MCP files sees each retired spelling")]
    [InlineData("await Audit(__pat, __id);")]
    [InlineData("Stamp(__row.TenantId, __row.ScopeId);")]
    [InlineData("global::Neemle.ApiLite.McpPermission.AskAsync(__a)")]
    [InlineData("GetRequiredService<global::Neemle.ApiLite.IPermissionDenialAudit>()")]
    [InlineData("new global::Neemle.ApiLite.PermissionDenialAudit(__uid)")]
    public void The_scan_sees_each_retired_spelling(string generated) =>
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => McpEmissionScan.Check(generated));

    [Fact(DisplayName = "[APIL-199] AC2: the scan passes a host's own declared members of the same words")]
    public void The_scan_passes_a_declared_member() =>
        McpEmissionScan.Check(
            "await __service.Audit(__uid); await AuditDenial(__a); global::Host.McpPermission.Ask();");

    private static int[] Arities(string generated) =>
    [
        .. CSharpSyntaxTree.ParseText(generated).GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "HasPermissionAsync" })
            .Select(i => i.ArgumentList.Arguments.Count),
    ];

    [Fact(DisplayName = "[APIL-199] AC3: a REST host with no models asks IAuthorizer for a model-free permission with "
        + "the caller and the permission only")]
    public void A_rest_host_with_no_models_asks_the_authorizer_with_two_arguments()
    {
        var endpoints = ModelRestRun.Endpoints(
            PermissionRoute,
            "[assembly: System.Reflection.AssemblyMetadata(\"Neemle.ApiLite.ModelFreePermissions.v1\", \"p\")]\n", "");

        Assert.Equal([2], Arities(endpoints));
    }

    [Fact(DisplayName = "[APIL-199] AC3: a REST model host whose root model declares no Permission asks IAuthorizer "
        + "with two arguments")]
    public void A_root_without_a_permission_member_asks_the_authorizer_with_two_arguments()
    {
        var endpoints = ModelRestRun.Endpoints(PermissionRoute, TenantDeclarations.Access, "");

        Assert.Equal([2], Arities(endpoints));
    }

    [Fact(DisplayName = "[APIL-199] AC3: a REST model host whose root model declares a Permission asks that member and "
        + "not IAuthorizer")]
    public void A_root_with_a_permission_member_does_not_ask_the_authorizer()
    {
        var endpoints = ModelRestRun.Endpoints(
            PermissionRoute, ModelRestHosts.LeaseVibe, ModelRestHosts.LeaseVibeTypes);

        Assert.Contains(".TenantPermission(", endpoints, StringComparison.Ordinal);
        Assert.Empty(Arities(endpoints));
    }

    [Fact(DisplayName = "[APIL-199] AC3: an MCP host with no models asks IAuthorizer with two arguments")]
    public void An_mcp_host_with_no_models_asks_the_authorizer_with_two_arguments()
    {
        var built = ModelMcpRun.Compile(Tools("[RequirePermission(\"p\")]", ""));

        Assert.Empty(ModelMcpRun.Ids(built));
        Assert.Equal([2], Arities(built.Tools));
    }

    [Theory(DisplayName = "[APIL-199] AC4: setting a removed build property changes no generated source and reports "
        + "nothing, and no package asset names it")]
    [InlineData("TenantAccess", "Alt.Access")]
    [InlineData("RequestFacts", "Alt.Facts")]
    [InlineData("TenantRouteToken", "orgId")]
    [InlineData("ScopeRouteToken", "projectId")]
    public void A_removed_build_property_has_no_effect(string name, string value)
    {
        var compilation = ModelRestRun.Compile(PermissionRoute, TenantDeclarations.Access, "");
        var properties = new BuildProperties(
            new Dictionary<string, string> { ["build_property.ApiLite" + name] = value });

        var plain = Generate(compilation, BuildProperties.None);
        var set = Generate(compilation, properties);

        Assert.Equal(Sources(plain), Sources(set));
        Assert.Equal(plain.Diagnostics.Select(d => d.ToString()), set.Diagnostics.Select(d => d.ToString()));
        Assert.DoesNotContain(set.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.All(new[] { "Neemle.ApiLite.props", "Neemle.ApiLite.targets" }, asset => Assert.DoesNotContain(
            "ApiLite" + name, File.ReadAllText(LibraryTree.Path("src", "Neemle.ApiLite", "assets", asset)),
            StringComparison.Ordinal));
    }

    private static GeneratorCompileHarness.Outcome Generate(
        CSharpCompilation compilation, BuildProperties properties) =>
        GeneratorCompileHarness.Run(
            compilation, properties, new ApiGenerator(), new OpenApiGenerator(), new McpToolGenerator(),
            new RegistrationGenerator());

    private static string[] Sources(GeneratorCompileHarness.Outcome run) =>
    [
        .. run.Result.Results.SelectMany(r => r.GeneratedSources)
            .Select(s => s.HintName + "\n" + s.SourceText)
            .Order(StringComparer.Ordinal),
    ];

    [Fact(DisplayName = "[APIL-199] StampFrom without Audit is refused: nothing reads it")]
    public void A_stamp_source_without_an_audit_is_refused()
    {
        var built = ModelMcpRun.Compile(Tools("", "").Replace(
            "Description = \"d\"", "Description = \"d\", StampFrom = \".\"", StringComparison.Ordinal));

        Assert.Contains(
            "StampFrom is declared without Audit, so nothing reads it", ModelMcpRun.Message(built, "APILITE007"),
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-199] a [CurrentPat] parameter of any type but McpCaller is refused")]
    public void A_current_pat_of_another_type_is_refused()
    {
        var built = ModelMcpRun.Compile(Tools("", "[CurrentPat] string pat"));

        Assert.Contains(
            "the wrapper holds the authenticated caller as Neemle.ApiLite.McpCaller",
            ModelMcpRun.Message(built, "APILITE007"), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-199] a [CurrentPat] McpCaller parameter is bound")]
    public void A_current_pat_of_the_caller_type_is_bound()
    {
        var built = ModelMcpRun.Compile(Tools("", "[CurrentPat] McpCaller caller"));

        Assert.Empty(ModelMcpRun.Ids(built));
    }

    [Fact(DisplayName = "[APIL-199] an [McpTenancy] left on a tool is not read: the wrapper is the one of the tool "
        + "without it")]
    public void A_left_over_tenancy_attribute_changes_nothing()
    {
        var bare = ModelMcpRun.Compile(Tools("", "Guid tenantId"));
        var marked = ModelMcpRun.Compile(
            Tools("[McpTenancy(McpTenancyClass.Bound, TenantArg = \"tenantId\")]", "Guid tenantId"),
            new GeneratorCompileHarness.Uncompilable(
                "the tool carries [McpTenancy], which the runtime no longer declares",
                "CS0246 The type or namespace name 'McpTenancyAttribute' could not be found",
                "CS0246 The type or namespace name 'McpTenancy' could not be found",
                "CS0103 The name 'McpTenancyClass' does not exist"));

        Assert.Empty(ModelMcpRun.Ids(marked));
        Assert.Equal(bare.Tools, marked.Tools);
    }
}
