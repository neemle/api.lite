using System.Globalization;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RemovedSpellingCompileTests
{
    private const string Usings = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        """;

    private static readonly MetadataReference[] Shipped = GeneratorCompileHarness.PlatformReferences(
        path => Path.GetFileName(path).StartsWith("Neemle.ApiLite.", StringComparison.Ordinal)
            && Path.GetFileName(path) != "Neemle.ApiLite.Runtime.dll");

    private static string Action(string attribute, string token) =>
        "[ApiController(\"x\")] public class C { [Authorize] " + attribute + " [Get(\"{" + token + "}\")] "
        + "public void A(Guid " + token + ") { } }";

    private static string Host(string member) => "public class H : McpHost { protected override " + member + " }";

    private static readonly GeneratorCompileHarness.Uncompilable Removed = new(
        "every source spells something the runtime has removed",
        "'RequireTenant",
        "'RequireScopeMutate",
        "'McpTenancy",
        "'McpTenancyClass'",
        "'SkipTenantResolution'",
        "'ITenantAccess'",
        "'RequestFacts'",
        "'H.AdmitTenancy(",
        "'H.Audit(",
        "'IAuthorizer.HasPermissionAsync(",
        "'DenialTenant'");

    private static string[] Errors(string source) =>
    [
        .. GeneratorCompileHarness.Compile("Removed", Usings + source, Shipped, doesNotCompile: Removed)
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.Id + " " + d.GetMessage(CultureInfo.InvariantCulture)),
    ];

    public static TheoryData<string, string, string> Rows => new()
    {
        { Action("[RequireTenantOwner]", "tenantId"), "CS0246", "RequireTenantOwnerAttribute" },
        { Action("[RequireTenantMember]", "tenantId"), "CS0246", "RequireTenantMemberAttribute" },
        { Action("[RequireTenantOwnerOrPermission(\"k\")]", "tenantId"), "CS0246",
            "RequireTenantOwnerOrPermissionAttribute" },
        { Action("[RequireScopeMutate]", "scopeId"), "CS0246", "RequireScopeMutateAttribute" },
        { "public class C { [McpTenancy(McpTenancyClass.Bound, TenantArg = \"tenantId\")] [McpTool(\"t.x\")] "
            + "public void A(Guid tenantId) { } }", "CS0246", "McpTenancyAttribute" },
        { "[ApiController(\"x\", SkipTenantResolution = true)] public class C { }", "CS0246",
            "SkipTenantResolution" },
        { "public class C { public ITenantAccess? Access { get; set; } }", "CS0246", "ITenantAccess" },
        { "public class C { public RequestFacts? Facts { get; set; } }", "CS0246", "RequestFacts" },
        { Host("Task<string?> AdmitTenancy(string id) => null!;"), "CS0115", "H.AdmitTenancy" },
        { Host("Task Audit(McpCaller caller, Guid tenantId, Guid scopeId, string entityType, Guid entityId, "
            + "string action) => Task.CompletedTask;"), "CS0115", "H.Audit" },
        { "public class A : IAuthorizer { public Task<bool> HasPermissionAsync(string u, string p, Guid? t) => "
            + "Task.FromResult(true); }", "CS0535", "IAuthorizer.HasPermissionAsync(string, string)" },
        { "public class C { [McpTool(\"t.x\", DenialTenant = \"id\")] public void A(Guid id) { } }", "CS0246",
            "DenialTenant" },
    };

    [Theory(DisplayName = "[APIL-184] a removed spelling does not compile against the shipped runtime")]
    [MemberData(nameof(Rows))]
    public void A_removed_spelling_does_not_compile(string source, string id, string symbol)
    {
        var errors = Errors(source);

        Assert.Contains(errors, e => e.StartsWith(id, StringComparison.Ordinal)
            && e.Contains("'" + symbol, StringComparison.Ordinal));
    }

    [Fact(DisplayName = "[APIL-184] the same shapes in the neutral spelling compile against the shipped runtime")]
    public void The_neutral_spelling_compiles()
    {
        var source = Action("", "tenantId")
            + " [ApiController(\"y\", SkipResourceGates = true)] public class D { "
            + "[McpTool(\"t.x\", DenialArg = \"id\")] public void A(Guid id) { } } "
            + Host("bool RequiresAuthentication(string tool) => true;")
            + " public class G : IAuthorizer { public Task<bool> HasPermissionAsync(string u, string p) => "
            + "Task.FromResult(true); }";

        Assert.Empty(Errors(source));
    }
}
