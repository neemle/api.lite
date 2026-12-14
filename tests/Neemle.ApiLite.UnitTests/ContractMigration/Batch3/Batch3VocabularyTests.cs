using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-195 (APIL-143 T6d3) AC1: the files of the third migration batch speak the declared contract. None of them names the
// Legacy tenancy vocabulary, a three-parameter IAuthorizer member, or a Legacy form of the MCP security helpers. The
// patterns are those of Batch1VocabularyTests.Scan, which is CALLED, not copied. The files are read from the source tree;
// a file added to the claim is added to the list below.
[Trait("Layer", "Unit")]
public sealed class Batch3VocabularyTests
{
    private const string Folder = "tests/Neemle.ApiLite.UnitTests/";

    private const string Probing = "ModelMcp/ModelMcpDeclarationTests.cs";

    private const string AdmitFinding = "the host tenancy admission: ";

    // The claim: the files edited by this batch, then the files scanned and found clean.
    private static readonly string[] Claim =
    [
        "NumberPlaceholderTests.cs", "PublishedRefusalTests.cs", "RecursiveEnvelopeWalkTests.cs",
        "VocabularyPlaceholderTests.cs", "PreCompileStandDownTests.cs",
        "ModelRest/ModelAuditConditionTests.cs", "PermissionDenialAuditGeneratorTests.cs",
        "TenantFreePermissionDiagnosticTests.cs", "RunnerOptionsTests.cs",
        "ModelRest/ModelAuditSharedTokenTests.cs", "RegistrationRequirementTests.cs",
        "SecAuthorizationBuildGuardTests.cs",
        "RegistrationSeamTests.cs", "RuntimeMcpHostTests.cs", "SecMcpHostInputTests.cs",
        Probing,
        "ModelMcp/ModelMcpRuntimeTests.cs", "ModelMcpPermission/ModelMcpRootPermissionTests.cs",
        "ModelMcpPermission/ModelMcpAuthorizerRequirementTests.cs", "ModelMcpPermission/ModelMcpNoLeftoversTests.cs",
        "ModelRest/ModelHookEmitTests.cs", "RegistrationCoverageTests.cs", "SecStartupFailClosedTests.cs",
    ];

    // Shared helpers of this range that are NOT edited and NOT scanned: two hold the three-argument fakes that assert the
    // tenant until APIL-199, the other two are the declared run helpers.
    private static readonly string[] Exempt =
    [
        "ModelMcp/ModelMcpHosts.cs", "ModelMcp/ModelMcpRun.cs", "ModelMcpPermission/ModelMcpPermissionHosts.cs",
        "ModelMcpPermission/PermissionSession.cs",
    ];

    public static TheoryData<string> Files()
    {
        var data = new TheoryData<string>();
        foreach (var file in Claim.Where(f => f != Probing)) data.Add(file);
        return data;
    }

    private static string Read(string file) =>
        File.ReadAllText(Path.Combine(LibraryTree.Root, Folder + file));

    [Theory(DisplayName = "[APIL-195] a file of the third migration batch names none of the Legacy tenancy vocabulary, "
        + "no three-parameter IAuthorizer member and no Legacy form of the MCP security helpers")]
    [MemberData(nameof(Files))]
    public void The_file_speaks_the_declared_contract(string file)
    {
        Assert.Empty(Batch1VocabularyTests.Scan(Read(file)));
    }

    [Fact(DisplayName = "[APIL-195] the one exemption: the declaring-host file keeps AdmitTenancy in its absence rows "
        + "and names no tenancy class")]
    public void The_declaration_file_keeps_exactly_one_tenancy_class()
    {
        var text = Read(Probing);

        var findings = Batch1VocabularyTests.Scan(text);

        Assert.Contains("AdmitTenancy", text, StringComparison.Ordinal);
        Assert.DoesNotContain(findings, f => !f.StartsWith(AdmitFinding, StringComparison.Ordinal));
    }

    [Fact(DisplayName = "[APIL-195] the claim names each file once, each is in the tree, and no shared helper is in it")]
    public void The_claim_is_in_the_tree()
    {
        Assert.Equal(Claim.Length, Claim.Distinct(StringComparer.Ordinal).Count());
        Assert.NotEmpty(Claim);
        Assert.All(Claim, file => Assert.True(File.Exists(Path.Combine(LibraryTree.Root, Folder + file)), file));
        Assert.All(Exempt, file => Assert.DoesNotContain(file, Claim));
        Assert.All(Exempt, file => Assert.True(File.Exists(Path.Combine(LibraryTree.Root, Folder + file)), file));
    }
}
