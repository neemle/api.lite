using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-193 (APIL-143 T6d1) AC1: the files of the first migration batch speak the declared contract. None of them names
// the Legacy tenancy vocabulary, a three-parameter IAuthorizer member, or a Legacy form of the MCP security helpers.
// The scan reads the files of the claim from the source tree; a file added to the claim is added to the list below.
[Trait("Layer", "Unit")]
public sealed class Batch1VocabularyTests
{
    private const string Folder = "tests/Neemle.ApiLite.UnitTests/";

    private static readonly string[] Claim =
    [
        "ActorScopeEmissionTests.cs", "BodyMemberProseTests.cs", "ConfiguredArraySchemaTests.cs",
        "ConfiguredMapSurfaceAgreementTests.cs", "EnvelopeSchemaShapesTests.cs", "GeneratorCapabilityTests.cs",
        "GuardBinderMalformedTests.cs", "McpAliasedIdRequirednessTests.cs", "McpBodyValidationReportTests.cs",
        "McpCatalogueBindingSeamTests.cs", "McpDeclaredRequiredArgumentTests.cs",
        "ActionSecurityTests.cs", "GlobalNamespaceEmissionTests.cs", "McpAuthorizationEmissionTests.cs",
        "McpAuthorizationRegistrationTests.cs",
        "AdmissionPipelineTests.cs", "AdmissionRefusalRestTests.cs", "McpAdmissionRequestFactsAttackTests.cs",
        "McpAdmissionStageTests.cs", "McpAuthenticationBeforeShapeTests.cs", "McpAuthorizationTests.cs",
        "ApiGeneratorShapeTests.cs", "ApiGeneratorSkipResourceGatesTests.cs", "AdmissionStagePositionTests.cs",
        "AdmissionRefusalTests.cs", "AuthProviders/ProtectedSitesTests.cs", "AuthProviders/ProviderStartupTests.cs",
        "McpCancellation/McpCancellationGeneratedToolTests.cs",
    ];

    // The spellings of the parameter types a three-parameter member may use: string, System.String, global::System.String;
    // Guid?, System.Guid?, global::System.Guid?, Nullable<Guid> and the same qualified.
    private const string Text = @"(?:global::)?(?:System\.)?(?:string|String)";

    private const string NullableGuid =
        @"(?:(?:global::)?(?:System\.)?Guid\?|Nullable\s*<\s*(?:global::)?(?:System\.)?Guid\s*>)";

    // The words the declared contract removes.
    private static readonly (string Name, Regex Pattern)[] Forbidden =
    [
        ("the tenancy attribute and class", Word(@"McpTenancy\w*")),
        ("the skip spelling of the tenant resolution", Word("SkipTenantResolution")),
        ("the tenant route token", Word("ApiLiteTenantRouteToken")),
        ("the scope route token", Word("ApiLiteScopeRouteToken")),
        ("the denial tenant", Word("DenialTenant")),
        ("the host tenancy admission", Word("AdmitTenancy")),
        ("a three-parameter IAuthorizer member",
            new Regex(
                @"HasPermissionAsync\s*\(\s*" + Text + @"\s+\w+\s*,\s*" + Text + @"\s+\w+\s*,\s*" + NullableGuid,
                RegexOptions.None, TimeSpan.FromSeconds(10))),
    ];

    // The Legacy forms of McpSecurityHarness, reached through `using static` by their bare names: Fixture, Call, Variant,
    // Head, Standard. The declared ones are DeclaredFixture, CallOn, DeclaredVariant, DeclaredHead and DeclaredStandard,
    // which these patterns do not match. Only a file that uses the harness is read for them: others have a Fixture of
    // their own.
    private static readonly (string Name, Regex Pattern)[] LegacyForms =
    [
        ("the Legacy fixture", Word("Fixture")),
        ("the Legacy call", new Regex(
            @"(?:(?<![\w.])|(?<=McpSecurityHarness\s*\.\s*))Call\s*\(", RegexOptions.None, TimeSpan.FromSeconds(10))),
        ("the Legacy variant", Word("Variant")),
        ("the Legacy head", Word("Head")),
        ("the Legacy standard", Word("Standard")),
    ];

    private static Regex Word(string pattern) =>
        new(@"(?<![\w])" + pattern + @"(?![\w])", RegexOptions.None, TimeSpan.FromSeconds(10));

    public static TheoryData<string> Files()
    {
        var data = new TheoryData<string>();
        foreach (var file in Claim) data.Add(file);
        return data;
    }

    private static string Read(string file) =>
        File.ReadAllText(Path.Combine(LibraryTree.Root, Folder + file));

    [Theory(DisplayName = "[APIL-193] a file of the first migration batch names none of the Legacy tenancy vocabulary, "
        + "no three-parameter IAuthorizer member and no Legacy form of the MCP security helpers")]
    [MemberData(nameof(Files))]
    public void The_file_speaks_the_declared_contract(string file)
    {
        Assert.Empty(Scan(Read(file)));
    }

    // What the scan finds in a text: the forbidden words, and the Legacy forms when the text uses the harness.
    internal static string[] Scan(string text)
    {
        (string Name, Regex Pattern)[] forms = text.Contains("McpSecurityHarness", StringComparison.Ordinal) ? LegacyForms : [];
        return Forbidden.Concat(forms)
            .SelectMany(f => f.Pattern.Matches(text).Select(m => $"{f.Name}: '{m.Value}'"))
            .ToArray();
    }

    [Theory(DisplayName = "[APIL-193] the scan catches the forms it exists for: a qualified Legacy call and a "
        + "three-parameter member in every spelling of its types")]
    [InlineData("McpSecurityHarness.Call(x)")]
    [InlineData("public Task<bool> HasPermissionAsync(string u, string p, System.Guid? t)")]
    [InlineData("public Task<bool> HasPermissionAsync(string u, string p, global::System.Guid? t)")]
    [InlineData("public Task<bool> HasPermissionAsync(System.String u, global::System.String p, Nullable<Guid> t)")]
    public void The_scan_catches_the_forms_it_exists_for(string text) => Assert.NotEmpty(Scan(text));

    [Theory(DisplayName = "[APIL-193] the scan leaves the declared forms alone: CallOn, a call on another type and a "
        + "two-parameter member")]
    [InlineData("McpSecurityHarness.CallOn(DeclaredFixture, x)")]
    [InlineData("using static McpSecurityHarness; other.Call(x)")]
    [InlineData("public Task<bool> HasPermissionAsync(string u, string p)")]
    public void The_scan_leaves_the_declared_forms_alone(string text) => Assert.Empty(Scan(text));

    [Fact(DisplayName = "[APIL-193] the scan names every file of the claim and each of them is in the tree")]
    public void The_claim_is_in_the_tree()
    {
        Assert.Equal(Claim.Length, Claim.Distinct(StringComparer.Ordinal).Count());
        Assert.All(Claim, file => Assert.True(File.Exists(Path.Combine(LibraryTree.Root, Folder + file)), file));
        Assert.False(File.Exists(Path.Combine(LibraryTree.Root, Folder + "ApiGeneratorSkipTenantResolutionTests.cs")));
    }

    [Fact(DisplayName = "[APIL-193] the cancellation tests build McpToolFixture.Source only through its no-model form")]
    public void Every_source_of_the_cancellation_tests_is_a_no_model_source()
    {
        var text = Read("McpCancellation/McpCancellationGeneratedToolTests.cs");

        var sources = Regex.Count(text, @"(?<![\w.])Source\(", RegexOptions.None, TimeSpan.FromSeconds(10));
        var wrapped = Regex.Count(text, @"NoModel\(\s*Source\(", RegexOptions.None, TimeSpan.FromSeconds(10));

        Assert.True(sources > 0);
        Assert.Equal(sources, wrapped);
    }
}
