using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): which of the generator's refusals and warnings an action raises, one action to a
// row, over the combinations of attributes, route tokens and JSON path that each rule looks at. A row names the
// diagnostics that must be raised and the ones that must not, so a rule that fires for the wrong shape fails a row as
// surely as one that does not fire.
[Trait("Layer", "Unit")]
public sealed class ApiGeneratorDiagnosticMatrixTests
{
    private static readonly string Header = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;
        namespace A
        {
            public sealed class Body { [Required] public string? Name { get; set; } }
            [ApiController("things")]
            public sealed class C
            {

        """.Replace(
            "namespace A\n", TenantDeclarations.Owning + TenantDeclarations.DenialAudit + "namespace A\n",
            StringComparison.Ordinal);

    private const string Footer = "\n    }\n}\n";

    private static string[] Ids(string member, params (string Key, string Value)[] properties)
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "Matrix", Header + member + Footer, GeneratorCompileHarness.ShippedReferences()),
            new BuildProperties(properties.ToDictionary(p => "build_property.ApiLite" + p.Key, p => p.Value)),
            new ApiGenerator());
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        return [.. run.Diagnostics.Select(d => d.Id).Where(i => i.StartsWith("APILITE", StringComparison.Ordinal))
            .Distinct().Order(StringComparer.Ordinal)];
    }

    public static TheoryData<string, string, string, string> Rows => new()
    {
        { "both tokens", "[Authorize][Get(\"x/{tenantId}/y/{scopeId}\")] public Task A() => Task.CompletedTask;",
            "APILITE002", "" },
        { "leading slash", "[Get(\"/x\")] public Task A() => Task.CompletedTask;", "APILITE003", "" },
        { "permission, no tenant",
            "[RequirePermission(\"things.read\")][Get(\"x\")] public Task A() => Task.CompletedTask;",
            "APILITE019", "APILITE018" },
        { "scope mutate, no scope", "[RequireScopeMutate][Get(\"x\")] public Task A() => Task.CompletedTask;",
            "APILITE004", "" },
        { "scope mutate, with scope",
            "[Authorize][RequireScopeMutate][Get(\"x/{scopeId}\")] public Task A() => Task.CompletedTask;",
            "", "APILITE004" },
        { "two predicates",
            "[Authorize][RequireTenantOwner][RequireTenantMember][Get(\"x/{tenantId}\")] "
            + "public Task A() => Task.CompletedTask;",
            "APILITE021", "APILITE020" },
        { "owner, no tenant",
            "[RequireTenantOwner][Get(\"x\")] public Task A() => Task.CompletedTask;", "APILITE020", "APILITE021" },
        { "member, no tenant",
            "[RequireTenantMember][Get(\"x\")] public Task A() => Task.CompletedTask;", "APILITE020", "" },
        { "owner or permission, no tenant",
            "[RequireTenantOwnerOrPermission(\"p\")][Get(\"x\")] public Task A() => Task.CompletedTask;",
            "APILITE020", "" },
        { "predicate with tenant",
            "[Authorize][RequireTenantMember][Get(\"x/{tenantId}\")] public Task A() => Task.CompletedTask;",
            "", "APILITE020,APILITE021" },
        { "non-nullable pat",
            "[Get(\"p\")] public Task A([CurrentPat] string pat) => Task.CompletedTask;", "APILITE016", "" },
        { "nullable pat",
            "[Get(\"p\")] public Task A([CurrentPat] string? pat) => Task.CompletedTask;", "", "APILITE016" },
        { "inert parameter validation",
            "[Get(\"v\")] public Task A([Required] string x) => Task.CompletedTask;", "APILITE006", "" },
        { "two audits",
            "[Authorize][RequirePermission(\"p\")][AuditPermissionDenial(\"e\", \"a\")]"
            + "[AuditPermissionDenial(\"e\", \"b\")]"
            + "[Get(\"x/{tenantId}\")] public Task A() => Task.CompletedTask;", "APILITE018", "" },
        { "audit without permission",
            "[Authorize][AuditPermissionDenial(\"e\", \"a\")][Get(\"x/{tenantId}\")] "
            + "public Task A() => Task.CompletedTask;",
            "APILITE018", "" },
        { "audit without tenant",
            "[RequirePermission(\"p\")][AuditPermissionDenial(\"e\", \"a\")][Get(\"x\")] "
            + "public Task A() => Task.CompletedTask;",
            "APILITE018,APILITE019", "" },
        { "audit with blank entity",
            "[Authorize][RequirePermission(\"p\")][AuditPermissionDenial(\" \", \"a\")]"
            + "[Get(\"x/{tenantId}\")] public Task A() "
            + "=> Task.CompletedTask;", "APILITE018", "" },
        { "audit with blank attempt",
            "[Authorize][RequirePermission(\"p\")][AuditPermissionDenial(\"e\", \"\")]"
            + "[Get(\"x/{tenantId}\")] public Task A() "
            + "=> Task.CompletedTask;", "APILITE018", "" },
        { "audit naming a blank route parameter",
            "[Authorize][RequirePermission(\"p\")][AuditPermissionDenial(\"e\", \"a\", EntityIdRouteParameter = \" \")]"
            + "[Get(\"x/{tenantId}\")] public Task A() => Task.CompletedTask;", "APILITE018", "" },
        { "audit naming a route parameter the route lacks",
            "[Authorize][RequirePermission(\"p\")]"
            + "[AuditPermissionDenial(\"e\", \"a\", EntityIdRouteParameter = \"id\")]"
            + "[Get(\"x/{tenantId}\")] public Task A() => Task.CompletedTask;", "APILITE018", "" },
        { "audit naming a route parameter that is no Guid",
            "[Authorize][RequirePermission(\"p\")]"
            + "[AuditPermissionDenial(\"e\", \"a\", EntityIdRouteParameter = \"id\")]"
            + "[Get(\"x/{tenantId}/{id}\")] public Task A(Guid tenantId, string id) => Task.CompletedTask;",
            "APILITE018", "" },
        { "audit well formed",
            "[Authorize][RequirePermission(\"p\")]"
            + "[AuditPermissionDenial(\"e\", \"a\", EntityIdRouteParameter = \"id\")]"
            + "[Get(\"x/{tenantId}/{id}\")] public Task A(Guid tenantId, Guid id) => Task.CompletedTask;",
            "", "APILITE018" },
    };

    [Theory(DisplayName = "an action raises the diagnostics its shape earns and none that it does not")]
    [MemberData(nameof(Rows))]
    public void An_action_raises_what_it_earns(string row, string member, string raised, string absent)
    {
        var ids = Ids(member);

        foreach (var id in raised.Split(',', StringSplitOptions.RemoveEmptyEntries)) Assert.Contains(id, ids);
        foreach (var id in absent.Split(',', StringSplitOptions.RemoveEmptyEntries)) Assert.DoesNotContain(id, ids);
        Assert.NotEmpty(row);
    }

    [Theory(DisplayName = "under the System.Text.Json path with no context, a body is APILITE001 and an outcome is "
                          + "APILITE005; under json.lite neither")]
    [InlineData("[Post(\"b\")] public Task A(Body body) => Task.CompletedTask;", "stj", "APILITE001")]
    [InlineData(
        "[Post(\"b\")] public Task<Outcome<int>> A() => throw new NotImplementedException();", "stj", "APILITE005")]
    [InlineData("[Post(\"b\")] public Task A(Body body) => Task.CompletedTask;", "jsonlite", "")]
    [InlineData("[Post(\"b\")] public Task<Outcome<int>> A() => throw new NotImplementedException();", "jsonlite", "")]
    public void The_json_path_decides_the_context_refusals(string member, string mode, string expected)
    {
        var ids = Ids(member, ("Json", mode)).Where(i => i is "APILITE001" or "APILITE005").ToArray();

        Assert.Equal(expected.Length == 0 ? [] : [expected], ids);
    }
}
