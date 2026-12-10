using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-198 (APIL-143 T6f) AC1: the files this leaf migrated speak the declared contract. None of them names the Legacy
// tenancy vocabulary, a three-parameter IAuthorizer member, or a Legacy form of the MCP security helpers; the three
// files of the removed tenancy classification are gone. The words are written in two parts below, so that this file does
// not name what it scans for and is not itself in the list it reads.
[Trait("Layer", "Unit")]
public sealed class PortedVocabularyTests
{
    private const string Folder = "tests/Neemle.ApiLite.UnitTests/";

    private const string PortedFolder = Folder + "ContractMigration/Ported/";

    // The seven files edited in place; the files of Ported/ are read from the folder (this one excepted).
    private static readonly string[] InPlace =
    [
        "McpTenantAccessTests.cs", "McpRoleGateTests.cs", "McpRequestFactsTests.cs", "McpPermissionDenialAuditTests.cs",
        "RuntimeAttributeSurfaceTests.cs", "McpConflictingRoleAttackTests.cs", "McpSkipControllerRoleAttributeTests.cs",
    ];

    private static readonly string[] Deleted =
    [
        "McpTen" + "ancyClassificationTests.cs", "McpTen" + "ancyDeclarationMembersTests.cs",
        "McpAdmission" + "StageEmissionTests.cs",
    ];

    // The spellings of the parameter types a three-parameter member may use: string, System.String, global::System.String;
    // Guid?, System.Guid?, global::System.Guid?, Nullable<Guid> and the same qualified.
    private const string Text = @"(?:global::)?(?:System\.)?(?:string|String)";

    private const string NullableGuid =
        @"(?:(?:global::)?(?:System\.)?Guid\?|Nullable\s*<\s*(?:global::)?(?:System\.)?Guid\s*>)";

    // The words the declared contract removes.
    private static readonly (string Name, Regex Pattern)[] Forbidden =
    [
        ("the tenancy attribute and class", Word("McpTen" + @"ancy\w*")),
        ("the skip spelling of the tenant resolution", Word("SkipTenant" + "Resolution")),
        ("the tenant route token", Word("ApiLiteTenant" + "RouteToken")),
        ("the scope route token", Word("ApiLiteScope" + "RouteToken")),
        ("the denial tenant", Word("Denial" + "Tenant")),
        ("the host tenancy admission", Word("Admit" + "Tenancy")),
        ("the fixture knob of the host refusal", Word("Tenancy" + "Refusal")),
        ("a three-parameter IAuthorizer member",
            new Regex(
                @"HasPermissionAsync\s*\(\s*" + Text + @"\s+\w+\s*,\s*" + Text + @"\s+\w+\s*,\s*" + NullableGuid,
                RegexOptions.None, TimeSpan.FromSeconds(10))),
    ];

    // The Legacy forms of McpSecurityHarness, reached through `using static` by their bare names or qualified. The
    // declared ones (DeclaredFixture, CallOn, DeclaredVariant, DeclaredHead, DeclaredStandard) are not matched. Only a
    // text that uses the harness is read for them: others have a Fixture of their own.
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

    private static string[] PortedFiles() =>
        [.. Directory.EnumerateFiles(Path.Combine(LibraryTree.Root, PortedFolder), "*.cs")
            .Select(f => Path.GetFileName(f)!)
            .Where(f => f != nameof(PortedVocabularyTests) + ".cs")
            .Order(StringComparer.Ordinal)];

    public static TheoryData<string> Files()
    {
        var data = new TheoryData<string>();
        foreach (var file in InPlace) data.Add(Folder + file);
        foreach (var file in PortedFiles()) data.Add(PortedFolder + file);
        return data;
    }

    private static string Read(string relative) => File.ReadAllText(Path.Combine(LibraryTree.Root, relative));

    [Theory(DisplayName = "[APIL-198] a file of the migrated claim names none of the Legacy tenancy vocabulary, no "
        + "three-parameter IAuthorizer member and no Legacy form of the MCP security helpers")]
    [MemberData(nameof(Files))]
    public void The_file_speaks_the_declared_contract(string file)
    {
        Assert.Empty(Scan(Read(file)));
    }

    // What the scan finds in a text: the forbidden words, and the Legacy forms when the text uses the harness.
    internal static string[] Scan(string text)
    {
        (string Name, Regex Pattern)[] forms =
            text.Contains("McpSecurityHarness", StringComparison.Ordinal) ? LegacyForms : [];
        return Forbidden.Concat(forms)
            .SelectMany(f => f.Pattern.Matches(text).Select(m => $"{f.Name}: '{m.Value}'"))
            .ToArray();
    }

    [Theory(DisplayName = "[APIL-198] the scan catches the forms it exists for: a qualified Legacy call, every word "
        + "of the removed vocabulary and a three-parameter member in every spelling of its types")]
    [InlineData("McpSecurityHarness.Call(x)")]
    [InlineData("McpSecurityHarness . Call (x)")]
    [InlineData("using static McpSecurityHarness; var x = Fixture.Tools;")]
    [InlineData("using static McpSecurityHarness; Variant(\"\")")]
    [InlineData("public Task<bool> HasPermissionAsync(string u, string p, System.Guid? t)")]
    [InlineData("public Task<bool> HasPermissionAsync(string u, string p, global::System.Guid? t)")]
    [InlineData("public Task<bool> HasPermissionAsync(System.String u, global::System.String p, Nullable<Guid> t)")]
    [InlineData("public Task<bool> HasPermissionAsync(string u, string p, Guid? t)")]
    [InlineData("McpTen" + "ancy(")]
    [InlineData("McpTen" + "ancyClass.Bound")]
    [InlineData("SkipTenant" + "Resolution = true")]
    [InlineData("typeof(ApiLiteTenant" + "RouteToken)")]
    [InlineData("typeof(ApiLiteScope" + "RouteToken)")]
    [InlineData("DenialTenant" + " = \"x\"")]
    [InlineData("Admit" + "Tenancy(")]
    [InlineData("McpSecurityFixtures.Tenancy" + "Refusal = \"x\"")]
    public void The_scan_catches_the_forms_it_exists_for(string text) => Assert.NotEmpty(Scan(text));

    [Theory(DisplayName = "[APIL-198] the scan leaves the declared forms alone: CallOn, a call on another type, the "
        + "declared helpers and a two-parameter member")]
    [InlineData("McpSecurityHarness.CallOn(DeclaredFixture, x)")]
    [InlineData("using static McpSecurityHarness; other.Call(x)")]
    [InlineData("using static McpSecurityHarness; client.Call(x); DeclaredVariant(\"\"); DeclaredHead; DeclaredStandard")]
    [InlineData("public Task<bool> HasPermissionAsync(string u, string p)")]
    [InlineData("public Task<bool> HasPermissionAsync(string u, string p, string t)")]
    [InlineData("McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"tenantId\")")]
    public void The_scan_leaves_the_declared_forms_alone(string text) => Assert.Empty(Scan(text));

    [Fact(DisplayName = "[APIL-198] the scan names every file of the claim: the seven edited in place and exactly the "
        + "files of Ported/, and each is in the tree")]
    public void The_claim_is_in_the_tree()
    {
        Assert.Equal(InPlace.Length, InPlace.Distinct(StringComparer.Ordinal).Count());
        Assert.All(InPlace, file => Assert.True(File.Exists(Path.Combine(LibraryTree.Root, Folder + file)), file));
        Assert.Equal(
            ["PortedAccessClassificationTests.cs", "PortedDeclaredFixtures.cs", "PortedStageEmissionTests.cs"],
            PortedFiles());
        Assert.Equal(InPlace.Length + 3, Files().Cast<object[]>().Count());
    }

    [Fact(DisplayName = "[APIL-198] the transitional pin directory (TL rule LegacyCoveragePin) holds only files named "
        + "LegacyCoveragePinApil*.cs, and each starts with the header line that says APIL-199 deletes the directory")]
    public void The_pin_directory_holds_only_headed_pin_files()
    {
        var files = Directory.EnumerateFiles(
                Path.Combine(LibraryTree.Root, Folder + "ContractMigration/LegacyPins"), "*", SearchOption.AllDirectories)
            .ToArray();

        Assert.NotEmpty(files);
        Assert.All(files, f => Assert.StartsWith("LegacyCoveragePinApil", Path.GetFileName(f), StringComparison.Ordinal));
        Assert.All(files, f => Assert.EndsWith(".cs", f, StringComparison.Ordinal));
        Assert.All(files, f => Assert.Equal(
            "// TRANSITIONAL: APIL-199 deletes this directory", File.ReadLines(f).First()));
    }

    [Fact(DisplayName = "[APIL-198] the three files of the removed tenancy classification do not exist")]
    public void The_three_files_are_gone()
    {
        Assert.Equal(3, Deleted.Length);
        Assert.All(Deleted, file => Assert.False(File.Exists(Path.Combine(LibraryTree.Root, Folder + file)), file));
    }

    [Fact(DisplayName = "[APIL-198] no row of a Ported/ class shares its method name with a row of a file kept in "
        + "place: each mapped row has one home")]
    public void No_ported_row_repeats_the_name_of_a_row_kept_in_place()
    {
        static string[] Rows(Type type) =>
            [.. type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => m.GetCustomAttributes(typeof(FactAttribute), true).Length > 0)
                .Select(m => m.Name)];

        Type[] kept =
        [
            typeof(McpTenantAccessTests), typeof(McpRoleGateTests), typeof(McpRequestFactsTests),
            typeof(McpPermissionDenialAuditTests), typeof(RuntimeAttributeSurfaceTests),
            typeof(McpConflictingRoleAttackTests), typeof(McpSkipControllerRoleAttributeTests),
        ];
        Type[] ported = [typeof(PortedAccessClassificationTests), typeof(PortedStageEmissionTests)];

        var keptNames = kept.SelectMany(Rows).ToList();
        var portedNames = ported.SelectMany(Rows).ToList();
        Assert.NotEmpty(keptNames);
        Assert.NotEmpty(portedNames);
        Assert.Empty(keptNames.Intersect(portedNames, StringComparer.Ordinal));
    }
}
