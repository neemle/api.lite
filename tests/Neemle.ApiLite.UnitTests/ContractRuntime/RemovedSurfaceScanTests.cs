using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RemovedSurfaceScanTests
{
    private const string Text = @"(?:global::)?(?:System\.)?(?:string|String)";

    private const string NullableGuid =
        @"(?:(?:global::)?(?:System\.)?Guid\?|Nullable\s*<\s*(?:global::)?(?:System\.)?Guid\s*>)";

    private static readonly (string Name, Regex Pattern)[] Removed =
    [
        ("the tenancy attribute and class", Pattern(@"(?<!\w)McpTenancy\w*")),
        ("the host tenancy admission", Pattern(@"(?<!\w)AdmitTenancy(?!\w)")),
        ("the skip spelling of the tenant resolution", Pattern(@"(?<!\w)SkipTenantResolution(?!\w)")),
        ("the denial tenant", Pattern(@"(?<!\w)DenialTenant(?!\w)")),
        ("the permission helper", Pattern(@"(?<!\w)McpPermission\s*\.")),
        ("a three-parameter IAuthorizer member", Pattern(
            @"HasPermissionAsync\s*\(\s*" + Text + @"\s+\w+\s*,\s*" + Text + @"\s+\w+\s*,\s*" + NullableGuid)),
        ("a qualified Legacy form of the harness",
            Pattern(@"McpSecurityHarness\s*\.\s*(?:Fixture|Call|Standard|Head|Variant)(?!\w)")),
    ];

    private static readonly (string File, string Reason)[] Exempt =
    [
        (Own("ContractRuntime/RemovedSurfaceScanTests.cs"), "the scan itself: its patterns and catch rows"),
        (Own("ContractRuntime/RemovedRuntimeSurfaceTests.cs"), "reflection rows: the names that must be absent"),
        (Own("ContractRuntime/RemovedSpellingCompileTests.cs"), "negative compile rows: each spelling must not build"),
        (Own("ContractRuntime/RemovedAuthorizerMemberTests.cs"), "APILITE062 rows: the shapes it refuses or leaves"),
        (Own("ContractGenerator/RemovedContractTests.cs"), "generator absence rows and the generated-source scan rows"),
        (Own("ContractMigration/Harness/DemoFormTests.cs"), "puts the removed line back: no generator reads it"),
        (Own("ContractMigration/Harness/NoModelFormTests.cs"), "absence rows of the no-model form"),
        (Own("ContractMigration/Harness/HarnessDeclaredModeTests.cs"), "absence row in the generated wrapper"),
        (Own("ModelMcp/ModelMcpDeclarationTests.cs"), "absence rows in the generated wrapper"),
        (Own("ModelMcp/ModelMcpEmitTests.cs"), "absence row in the generated wrapper"),
        (Own("ModelMcpPermission/ModelMcpNoLeftoversTests.cs"), "negative row: its pattern must see the old call"),
    ];

    private static string Tree => Path.Combine(LibraryTree.Root, "tests");

    private static string Own(string file) => "Neemle.ApiLite.UnitTests/" + file;

    private static Regex Pattern(string pattern) => new(pattern, RegexOptions.None, TimeSpan.FromSeconds(10));

    private static string[] Scan(string text) =>
        [.. Removed.SelectMany(r => r.Pattern.Matches(text).Select(m => $"{r.Name}: '{m.Value}'"))];

    private static string[] Sources() =>
        [.. new[] { "*.cs", "*.fixture" }
            .SelectMany(kind => Directory.EnumerateFiles(Tree, kind, SearchOption.AllDirectories))
            .Select(f => Path.GetRelativePath(Tree, f).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(f => !f.Split('/').Any(part => part is "bin" or "obj"))
            .Order(StringComparer.Ordinal)];

    private static string[] Findings(string file) => Scan(File.ReadAllText(Path.Combine(Tree, file)));

    [Fact(DisplayName = "[APIL-184] no test source or fixture names the removed surface outside the listed files")]
    public void No_source_names_the_removed_surface()
    {
        var sources = Sources();

        var found = sources.Except(Exempt.Select(e => e.File), StringComparer.Ordinal)
            .SelectMany(file => Findings(file).Select(finding => file + ": " + finding));

        Assert.Contains(sources, f => f.EndsWith("Endpoints.fixture", StringComparison.Ordinal));
        Assert.Contains(sources, f => f.StartsWith("PackConsumer/", StringComparison.Ordinal));
        Assert.Contains(sources, f => f.StartsWith("Neemle.ApiLite.IntegrationTests/", StringComparison.Ordinal));
        Assert.Empty(found);
    }

    [Fact(DisplayName = "[APIL-184] every exemption of the scan is listed once, has a reason and is still needed")]
    public void Every_exemption_is_needed()
    {
        Assert.Equal(Exempt.Length, Exempt.Select(e => e.File).Distinct(StringComparer.Ordinal).Count());
        Assert.All(Exempt, entry =>
        {
            Assert.False(string.IsNullOrWhiteSpace(entry.Reason), entry.File);
            Assert.NotEmpty(Findings(entry.File));
        });
    }

    [Theory(DisplayName = "[APIL-184] the scan catches each removed spelling")]
    [InlineData("McpSecurityHarness.Call(x)")]
    [InlineData("McpSecurityHarness . Call (x)")]
    [InlineData("McpSecurityHarness . Fixture.Registration")]
    [InlineData("McpSecurityHarness.Variant(x)")]
    [InlineData("var tools = McpSecurityHarness.Standard;")]
    [InlineData("public Task<bool> HasPermissionAsync(string u, string p, System.Guid? t)")]
    [InlineData("public Task<bool> HasPermissionAsync(string u, string p, global::System.Guid? t)")]
    [InlineData("public Task<bool> HasPermissionAsync(System.String u, global::System.String p, Nullable<Guid> t)")]
    [InlineData("public Task<bool> HasPermissionAsync(string u, string p, Guid? t)")]
    [InlineData("[McpTenancy(McpTenancyClass.Bound)]")]
    [InlineData("McpTenancyClass.Bound")]
    [InlineData("public Task<string?> AdmitTenancy(IServiceProvider sp)")]
    [InlineData("[ApiController(SkipTenantResolution = true)]")]
    [InlineData("DenialTenant = \"x\"")]
    [InlineData("await McpPermission.AskAsync(x)")]
    public void The_scan_catches_the_removed_spellings(string text) => Assert.NotEmpty(Scan(text));

    [Theory(DisplayName = "[APIL-184] the scan leaves the declared forms alone")]
    [InlineData("McpSecurityHarness.CallOn(DeclaredFixture, x)")]
    [InlineData("McpSecurityHarness.DeclaredFixture.Registration.Create(provider)")]
    [InlineData("var tools = McpSecurityHarness.DeclaredStandard;")]
    [InlineData("rig.Call(x)")]
    [InlineData("internal McpSecurityHarness.Answer Call(string tool, string? caller) => Read(x);")]
    [InlineData("using static McpSecurityHarness; other.Call(x)")]
    [InlineData("using static McpSecurityHarness; client.Call(x); DeclaredVariant(\"\"); DeclaredHead")]
    [InlineData("public Task<bool> HasPermissionAsync(string u, string p) => Task.FromResult(true);")]
    [InlineData("public Task<bool> HasPermissionAsync(string u, string p, string t)")]
    [InlineData("services.AddSingleton<McpSecurityFixtures.DeclaredAudit>();")]
    [InlineData("McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"tenantId\")")]
    public void The_scan_leaves_the_declared_forms_alone(string text) => Assert.Empty(Scan(text));
}
