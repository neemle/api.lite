using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-190 AC2: every way a tool of a declaring host cannot name its success audit is a build error with the sentence
// of that failure (APILITE007 on the tool; APILITE061 on a declaration the reader dropped), and none of them is emitted.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class WriteAuditRefusalTests
{
    private const string Audited = ", StampFrom = \".\", Audit = \"item created\"";

    private static ModelMcpRun.Built Build(string attributes = Audited, string declaration = WriteAuditHosts.Declaration) =>
        ModelMcpRun.Compile(WriteAuditHosts.Source(WriteAuditHosts.Tool(attributes), declaration));

    private static string Refused(ModelMcpRun.Built built)
    {
        var error = Assert.Single(built.Diagnostics, d => d.Id == "APILITE007");
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.DoesNotContain("WaAudit", built.Tools, StringComparison.Ordinal);
        return error.GetMessage(System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact(DisplayName = "the baseline of these rows is accepted whole")]
    public void The_baseline_is_accepted()
    {
        var built = Build();

        Assert.Empty(ModelMcpRun.Ids(built));
        Assert.Contains("WaAudit", built.Tools, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an Audit on a declaring host with no [assembly: ApiLiteWriteAudit] is refused naming the "
        + "missing declaration")]
    public void A_missing_declaration_is_refused()
    {
        var built = Build(declaration: "");

        Assert.Contains("the host declares no [assembly: ApiLiteWriteAudit] service", Refused(built), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a declaration the reader dropped (APILITE061) leaves its tools with the missing-declaration "
        + "error too: both are reported")]
    public void A_dropped_declaration_refuses_its_tools()
    {
        var source = WriteAuditHosts.Source(
            WriteAuditHosts.Tool(Audited), "[assembly: ApiLiteWriteAudit(typeof(WaAudit), \"Nope\")]\n");
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.UnitTests.dll" }
                .Select(f => Path.Combine(AppContext.BaseDirectory, f)));
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Wa" + Guid.NewGuid().ToString("N"), source, references, uniqueName: false),
            new McpToolGenerator(), new RegistrationGenerator(), new DeclarationProbeGenerator());

        Assert.Equal(
            ["APILITE007", "APILITE061"],
            run.Diagnostics.Select(d => d.Id).Where(i => i.StartsWith("APILITE", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal));
        Assert.Contains(
            "the host declares no [assembly: ApiLiteWriteAudit] service",
            run.Diagnostics.Single(d => d.Id == "APILITE007").GetMessage(), StringComparison.Ordinal);
        Assert.Contains(
            "The write-audit method 'Nope' of 'WaAudit' is not declared on the service",
            run.Diagnostics.Single(d => d.Id == "APILITE061").GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an Audit without a StampFrom is refused: the row it names is not known")]
    public void An_audit_without_stampfrom_is_refused()
    {
        var built = Build(", Audit = \"item created\"");

        Assert.Contains("Audit is declared but StampFrom is not", Refused(built), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an Audit that is not '<entityType> <action>' is refused with the sentence both modes share")]
    public void A_malformed_audit_is_refused()
    {
        var built = Build(", StampFrom = \".\", Audit = \"item\"");

        Assert.Contains("is not '<entityType> <action>'", Refused(built), StringComparison.Ordinal);
    }

    // A tool whose OK value is the type declared here, with a view of its own, so the row rejects nothing but the type.
    private static ModelMcpRun.Built Over(string declaration, string type, string attributes = Audited) =>
        ModelMcpRun.Compile(WriteAuditHosts.Source(
            WriteAuditHosts.Tool(
                attributes, $"Task<Outcome<{type}>> Make(Guid orgId) => throw null!;", "WaOtherView"),
            WriteAuditHosts.Declaration,
            WriteAuditHosts.Types + declaration + "\npublic static class WaOtherView { public static string Render("
            + type + " row) => \"\"; }\n"));

    [Fact(DisplayName = "a StampFrom that lands on a type with no Id is refused naming the type")]
    public void A_target_without_an_id_is_refused()
    {
        var built = Over("public sealed record WaBare(string Title);", "WaBare");

        Assert.Contains("WaBare, which has no public 'Id' property of type Guid", Refused(built), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "an Id that is not a public instance Guid property is refused")]
    [InlineData("public int Id { get; init; }")]
    [InlineData("public Guid? Id { get; init; }")]
    [InlineData("public static Guid Id { get; set; }")]
    [InlineData("internal Guid Id { get; init; }")]
    [InlineData("public Guid Id { set { } }")]
    public void An_id_that_is_no_guid_property_is_refused(string member)
    {
        var built = Over("public sealed class WaOdd { " + member + " }", "WaOdd");

        Assert.Contains("WaOdd, which has no public 'Id' property of type Guid", Refused(built), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an Id and a model property inherited from a base type are the row's own")]
    public void Inherited_members_are_the_rows_members()
    {
        var built = Over(
            "public class WaBase { public Guid Id { get; init; } public Guid OrgId { get; init; } "
            + "public int ProjectId { get; init; } }\npublic sealed class WaDerived : WaBase { }",
            "WaDerived");

        Assert.Empty(ModelMcpRun.Ids(built));
        Assert.Contains("__v.OrgId", built.Tools, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a model token the method takes that the row carries as no property of the model's id type "
        + "is refused naming the token")]
    [InlineData("public Guid OrgId { get; init; } public long ProjectId { get; init; }", "projectId", "ProjectId", "int")]
    [InlineData("public Guid OrgId { get; init; } public int? ProjectId { get; init; }", "projectId", "ProjectId", "int")]
    [InlineData("public Guid OrgId { get; init; }", "projectId", "ProjectId", "int")]
    [InlineData("public string OrgId { get; init; } public int ProjectId { get; init; }", "orgId", "OrgId", "System.Guid")]
    [InlineData("public Guid OrgId { get; init; } public int ProjectId { set { } }", "projectId", "ProjectId", "int")]
    public void A_model_token_the_row_cannot_carry_is_refused(string members, string token, string property, string type)
    {
        var built = Over("public sealed class WaPartial { public Guid Id { get; init; } " + members + " }", "WaPartial");

        Assert.Contains(
            $"takes the model token '{token}', so StampFrom must land on a type with a public property '{property}' of type {type}",
            Refused(built), StringComparison.Ordinal);
    }
}
