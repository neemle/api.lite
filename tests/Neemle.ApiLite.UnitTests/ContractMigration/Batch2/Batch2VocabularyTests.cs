using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-194 (APIL-143 T6d2) AC1: the files of the second migration batch speak the declared contract. None of them names
// the Legacy tenancy vocabulary, a three-parameter IAuthorizer member, the Legacy test doubles or a Legacy form of the MCP
// helpers, and every McpToolFixture.Source sits inside NoModel. The scan calls Batch1VocabularyTests.Scan (the corrected
// patterns of the first batch: the tenancy words, the qualified and the bare Legacy forms, every spelling of a
// three-parameter member) and adds what this batch also removes. Two refinements over it: a bare Legacy name (Fixture,
// Call, Variant, Head, Standard) is flagged only in a file that has `using static ...McpSecurityHarness`, because a rig
// may define a member called Call of its own (McpGateRig), and a qualified one is flagged in every file; and the denial
// tenant of the masked-denial hook is allowed in exactly the rows listed in DenialTenantRows, a list that can only shrink.
[Trait("Layer", "Unit")]
public sealed class Batch2VocabularyTests
{
    private const string Folder = "tests/Neemle.ApiLite.UnitTests/";

    private const string OwnFolder = "ContractMigration/Batch2/";

    // The 43 files of the claim, and the files the plan verified unchanged (they name no token and no Legacy form).
    private static readonly string[] Claim =
    [
        "ModelGates/ModelGateDiagnosticsTests.cs", "ModelGates/RegistrationDeclarationTests.cs",
        "ModelGates/RuntimeRoleGateTests.cs", "ModelGates/SkipResourceGatesTests.cs",
        "McpEnvelopeConfiguredIgnoreTests.cs", "McpGeneratedWritePathTests.cs", "McpMapShapedArgumentTests.cs",
        "McpRequiredAliasGroupTests.cs", "McpUnboundRuleGrammarTests.cs", "McpUnboundRuleMessageTests.cs",
        "McpUnreachableMalformedLiteralTests.cs", "MetadataEnvelopeTests.cs",
        "McpToolDeclarationArmTests.cs", "McpToolEmissionTests.cs", "McpToolNullArmTests.cs",
        "McpToolRefusalMatrixTests.cs", "McpToolTolerantArmTests.cs", "McpToolCatalogueArmTests.cs",
        "McpToolDuplicateCatalogueFieldTests.cs", "McpToolReferencedActionTests.cs", "McpToolRefusalReaderTests.cs",
        "McpToolShapeArmTests.cs", "McpToolShapeTests.cs",
        "McpDiagnosticMessageTextTests.cs", "McpDiagnosticSiteTests.cs", "McpHostRegistrationShapeTests.cs",
        "McpSecurityGapTests.cs", "McpHostAmbiguousNameTests.cs", "McpRegistrationNamedArgumentsAttackTests.cs",
        "McpIdentityParityTests.cs", "McpEmptyScopeTenantAuditAttackTests.cs",
        "McpPreDispatchAuthenticationAttackTests.cs", "McpHostToolNameGuardTests.cs",
        "McpMalformedNotificationMethodAttackTests.cs", "McpWrapperAuthenticationAloneTests.cs",
        "McpEraToolsCall/ToolsCallSecTests.cs", "McpRegistryGate/McpGateBypassRowTests.cs",
        "McpRegistryGate/McpGateCallableTests.cs", "McpRegistryGate/McpGateHandlerResultTests.cs",
        "McpRegistryGate/McpGateHostGateTests.cs", "McpRegistryGate/McpGateOrderTests.cs",
        "McpRegistryGate/McpGateParityTests.cs", "McpRegistryGate/McpGateRig.cs",
    ];

    private static readonly string[] Unchanged =
    [
        "McpNotificationAdmissionAttackTests.cs", "McpHostRegistrationNamedArgumentsTests.cs",
        "McpRegistryGate/McpGateStartupTests.cs", "McpRegistryHost/McpWiringAccessTests.cs",
        "McpEraToolsCall/ToolsCallRoutineTests.cs",
    ];

    // The rows of the masked-denial hook (AuditDenial, DenialTenant, DenialFacts, [McpDenialRows]) are exempt until the
    // owner of the generator's reader decides the hook's end state (APIL-199, APIL-184): the word DenialTenant may stand
    // in these files exactly this many times. The list can only shrink: a file not named here names the word nowhere,
    // and a count that is not the actual count is a red row, so a removed row is a smaller number here.
    internal static readonly IReadOnlyDictionary<string, int> DenialTenantRows = new Dictionary<string, int>
    {
        ["McpToolRefusalMatrixTests.cs"] = 13,
        ["McpToolEmissionTests.cs"] = 2,
        ["McpToolDeclarationArmTests.cs"] = 1,
        ["McpToolNullArmTests.cs"] = 1,
    };

    private const string DenialTenantFinding = "the denial tenant";

    // The words this batch removes beyond the ones Batch1VocabularyTests names. Written in two halves so this file does
    // not name them.
    private static readonly (string Name, Regex Pattern)[] Further =
    [
        ("the tenancy refusal of the Legacy double", Word("Tenancy" + "Refusal")),
        ("the Legacy tenant access double", Word("TenantAccess" + "Double")),
        ("the Legacy permission denial audit double",
            new Regex(@"(?:McpSecurityFixtures|Static)\s*\.\s*Audit\b", RegexOptions.None, TimeSpan.FromSeconds(10))),
    ];

    // A qualified Legacy form of the harness: McpSecurityHarness.Fixture, .Call, .Standard, .Head, .Variant, with the
    // whitespace a qualified name may carry. DeclaredFixture, CallOn, DeclaredHead and DeclaredVariant are not these.
    private static readonly Regex Qualified = new(
        @"(?<=McpSecurityHarness\s*\.\s*)(?:Fixture|Call|Standard|Head|Variant)\b", RegexOptions.None,
        TimeSpan.FromSeconds(10));

    private static readonly Regex UsingStatic = new(
        @"using\s+static\s+(?:global::)?(?:Neemle\.ApiLite\.Tests\.)?McpSecurityHarness\s*;", RegexOptions.None,
        TimeSpan.FromSeconds(10));

    // The template line: a Source( call, bare or through the type, that does not sit directly inside NoModel(.
    private static readonly Regex[] Template =
    [
        new(@"(?<!NoModel\(\s*)(?<![\w.])Source\s*\(", RegexOptions.None, TimeSpan.FromSeconds(10)),
        new(@"(?<!NoModel\(\s*)McpToolFixture\s*\.\s*Source\s*\(", RegexOptions.None, TimeSpan.FromSeconds(10)),
    ];

    private static Regex Word(string pattern) =>
        new(@"(?<![\w])" + pattern + @"(?![\w])", RegexOptions.None, TimeSpan.FromSeconds(10));

    private static string InTree(string file) => System.IO.Path.Combine(LibraryTree.Root, Folder + file);

    private static string Read(string file) => File.ReadAllText(InTree(file));

    private static string[] Own() =>
        [.. Directory.GetFiles(InTree(OwnFolder), "*.cs")
            .Select(f => OwnFolder + System.IO.Path.GetFileName(f))
            .Where(f => System.IO.Path.GetFileName(f) != "Batch2VocabularyTests.cs")
            .Order(StringComparer.Ordinal)];

    public static TheoryData<string> Files()
    {
        var data = new TheoryData<string>();
        foreach (var file in Claim.Concat(Unchanged).Concat(Own())) data.Add(file);
        return data;
    }

    // What the scan finds in a text: the findings of the first batch (without the bare Legacy forms of a file that has no
    // `using static` of the harness), the qualified Legacy forms, the words of this batch, and, when the text names
    // McpToolFixture, every Source( that is not directly inside NoModel(.
    internal static string[] Scan(string text)
    {
        var found = Batch1VocabularyTests.Scan(text).AsEnumerable();
        var bare = UsingStatic.IsMatch(text);
        if (!bare) found = found.Where(f => !f.StartsWith("the Legacy ", StringComparison.Ordinal));
        var list = found.ToList();
        if (!bare)
            list.AddRange(Qualified.Matches(text).Select(m => $"a qualified Legacy form of the harness: '{m.Value}'"));
        list.AddRange(Further.SelectMany(f => f.Pattern.Matches(text).Select(m => $"{f.Name}: '{m.Value}'")));
        if (text.Contains("McpToolFixture", StringComparison.Ordinal))
            list.AddRange(Template.SelectMany(p => p.Matches(text).Select(m => $"a Source( outside NoModel: '{m.Value}'")));
        return [.. list];
    }

    [Theory(DisplayName = "[APIL-194] a file of the second migration batch names none of the Legacy tenancy vocabulary, "
        + "no three-parameter IAuthorizer member, no Legacy double, no Legacy form of the MCP helpers and no "
        + "McpToolFixture.Source outside NoModel; the denial tenant only where the list allows it")]
    [MemberData(nameof(Files))]
    public void The_file_speaks_the_declared_contract(string file)
    {
        var found = Scan(Read(file));

        Assert.DoesNotContain(found, f => !f.StartsWith(DenialTenantFinding, StringComparison.Ordinal));
        Assert.Equal(
            DenialTenantRows.GetValueOrDefault(file, 0),
            found.Count(f => f.StartsWith(DenialTenantFinding, StringComparison.Ordinal)));
    }

    [Theory(DisplayName = "[APIL-194] the scan catches the forms it exists for: a qualified Legacy call and fixture, a "
        + "three-parameter member in every spelling, the tenancy words, the Legacy doubles, a bare Legacy form under "
        + "using static and a Source outside NoModel")]
    [InlineData("McpSecurityHarness.Call(x)")]
    [InlineData("McpSecurityHarness . Fixture.Registration")]
    [InlineData("McpSecurityHarness.Variant(x)")]
    [InlineData("var tools = McpSecurityHarness.Standard;")]
    [InlineData("public Task<bool> HasPermissionAsync(string u, string p, System.Guid? t)")]
    [InlineData("public Task<bool> HasPermissionAsync(string u, string p, global::System.Guid? t)")]
    [InlineData("public Task<bool> HasPermissionAsync(System.String u, global::System.String p, Nullable<Guid> t)")]
    [InlineData("public Task<bool> HasPermissionAsync(string u, string p, Guid? t)")]
    [InlineData("[McpTenancy(McpTenancyClass.Bound)]")]
    [InlineData("public Task<string?> AdmitTenancy(IServiceProvider sp)")]
    [InlineData("[ApiController(SkipTenantResolution = true)]")]
    [InlineData("services.AddSingleton<ITenantAccess, McpSecurityFixtures.TenantAccessDouble>();")]
    [InlineData("services.AddSingleton<IPermissionDenialAudit, Static.Audit>();")]
    [InlineData("services.AddSingleton<IPermissionDenialAudit, McpSecurityFixtures.Audit>();")]
    [InlineData("McpSecurityFixtures.TenancyRefusal = null;")]
    [InlineData("using static Neemle.ApiLite.Tests.McpSecurityHarness;\nvar a = Variant(x);")]
    [InlineData("using static Neemle.ApiLite.Tests.McpSecurityHarness;\nvar a = Fixture.Registration;")]
    [InlineData("using static Neemle.ApiLite.Tests.McpSecurityHarness;\nvar a = Call(\"t\", \"{}\", null);")]
    [InlineData("using static Neemle.ApiLite.Tests.McpToolFixture;\nvar s = Source(Named());")]
    [InlineData("var s = McpToolFixture.Source(McpToolFixture.Named());")]
    public void The_scan_catches_the_forms_it_exists_for(string text) => Assert.NotEmpty(Scan(text));

    [Theory(DisplayName = "[APIL-194] the scan leaves the declared forms alone: CallOn, a call on a rig, a member of a "
        + "rig called Call, NoModel around Source, a two-parameter member and the declared doubles")]
    [InlineData("McpSecurityHarness.CallOn(DeclaredFixture, x)")]
    [InlineData("McpSecurityHarness.DeclaredFixture.Registration.Create(provider)")]
    [InlineData("var tools = McpSecurityHarness.DeclaredStandard;")]
    [InlineData("rig.Call(x)")]
    [InlineData("internal McpSecurityHarness.Answer Call(string tool, string? caller) => Read(x);")]
    [InlineData("using static Neemle.ApiLite.Tests.McpSecurityHarness;\nother.Call(x);")]
    [InlineData("using static Neemle.ApiLite.Tests.McpSecurityHarness;\nvar a = DeclaredVariant(x);")]
    [InlineData("using static Neemle.ApiLite.Tests.McpSecurityHarness;\nvar a = CallOn(DeclaredFixture, \"t\", \"{}\", null);")]
    [InlineData("using static Neemle.ApiLite.Tests.McpToolFixture;\nvar s = NoModel(Source(Named()));")]
    [InlineData("using static Neemle.ApiLite.Tests.McpToolFixture;\nvar s = NoModel(\n    Source(Named()));")]
    [InlineData("var s = McpToolFixture.NoModel(McpToolFixture.Source(McpToolFixture.Named()));")]
    [InlineData("private static string Source(string shape) => shape;\nvar s = Source(x);")]
    [InlineData("public Task<bool> HasPermissionAsync(string u, string p) => Task.FromResult(true);")]
    [InlineData("services.AddSingleton<McpSecurityFixtures.DeclaredAudit>();")]
    [InlineData("services.AddSingleton<Static.DeclaredAudit>();")]
    public void The_scan_leaves_the_declared_forms_alone(string text) => Assert.Empty(Scan(text));

    [Fact(DisplayName = "[APIL-194] the denial tenant is allowed only where the list names it, as often as the file holds it, "
        + "and the list names nothing that is not in the claim")]
    public void The_denial_tenant_list_is_exact()
    {
        Assert.NotEmpty(DenialTenantRows);
        Assert.All(DenialTenantRows, row =>
        {
            Assert.Contains(row.Key, Claim);
            Assert.True(row.Value > 0, row.Key);
            Assert.Equal(row.Value, Regex.Matches(Read(row.Key), "Denial" + "Tenant", RegexOptions.None, TimeSpan.FromSeconds(10)).Count);
        });
        Assert.Equal(DenialTenantRows.Count, Claim.Count(f => Regex.IsMatch(
            Read(f), "Denial" + "Tenant", RegexOptions.None, TimeSpan.FromSeconds(10))));
    }

    [Fact(DisplayName = "[APIL-194] the transitional pin directory holds only files named LegacyCoveragePinApil<n>.cs, each "
        + "starting with the line that says APIL-199 deletes the directory; the scan reads none of them")]
    public void The_pin_directory_is_labelled()
    {
        var folder = InTree("ContractMigration/LegacyPins");
        if (!Directory.Exists(folder)) return;

        foreach (var file in Directory.GetFiles(folder))
        {
            var name = System.IO.Path.GetFileName(file);
            Assert.Matches(@"^LegacyCoveragePinApil\d+\.cs$", name);
            Assert.Contains("TRANSITIONAL: APIL-199 deletes this directory", File.ReadLines(file).First(), StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "[APIL-194] the scan names every file of the claim, each of them and each verified-unchanged file "
        + "is in the tree, and the scan reads at least this batch's own new files")]
    public void The_claim_is_in_the_tree()
    {
        Assert.Equal(43, Claim.Length);
        Assert.Equal(Claim.Length, Claim.Distinct(StringComparer.Ordinal).Count());
        Assert.All(Claim.Concat(Unchanged), file => Assert.True(File.Exists(InTree(file)), file));
        Assert.NotEmpty(Own());
        Assert.Contains(OwnFolder + "Batch2TolerantAccessTests.cs", Own());
    }
}
