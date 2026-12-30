using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-198: the classification rows of the removed tenancy declaration (its classification and declaration-member
// tests), over the declared [McpAccess]. A refused declaration is reported once, by id,
// naming the tool, as an error, and the tool is not emitted; a correct one of each class builds clean and is emitted.
// The words are the neutral ones of the declared form (Unscoped, Model, Arg); ModelMcpShapeTests pins the same texts
// with no tool-omission line, which is what the theory below adds.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class PortedAccessClassificationTests
{
    private const string Where = "Mm.T.X ([McpTool(\"t.x\")]): ";

    private const string Sentence =
        "Bound needs Model and Arg, the declared model and the argument that carries its id";

    internal static string Tool(string attributes, string parameters) =>
        "[Authorize]\npublic class T\n{\n" + attributes + "\n[McpTool(\"t.x\", Description = \"d\", Mask = \"Masked\", "
        + ModelMcpRun.Tool + ")]\npublic Task<Outcome<Thing>> X(" + parameters + ") => Act.Run();\n}\n";

    internal static ModelMcpRun.Built Compile(string attributes, string parameters, string before = "") =>
        ModelMcpRun.Compile(ModelMcpHosts.Source(before + Tool(attributes, parameters)));

    private static readonly GeneratorCompileHarness.Uncompilable NoAccessClass = new(
        "two rows write [McpAccess] without a class it can bind",
        "CS7036 There is no argument given that corresponds to the required parameter 'access' of 'McpAccessAttribute.",
        "CS1503 Argument 1: cannot convert from '<null>' to 'Neemle.ApiLite.McpAccessClass'");

    [Theory(DisplayName = "[APIL-198] a refused declaration is reported once, by id, as an error naming the tool, "
        + "with the reason of the declared form, and the tool is not emitted")]
    [InlineData("APILITE023",
        "[McpAccess(McpAccessClass.Resolved, Model = \"tenantId\", Kind = \"note\", IdArg = \"id\")]", "Guid id",
        "Resolved kind 'note' is not in ResolvableKinds (")]
    [InlineData("APILITE024",
        "[McpAccess(McpAccessClass.Resolved, Model = \"tenantId\", Kind = ResolvableKinds.Parcel, IdArg = \"missing\")]",
        "Guid id", "Resolved IdArg 'missing' is not a declared argument. Declared: id.")]
    [InlineData("APILITE024",
        "[McpAccess(McpAccessClass.Resolved, Model = \"tenantId\", Kind = ResolvableKinds.Parcel, IdArg = \"missing\")]",
        "Guid id, string scopeId", "Resolved IdArg 'missing' is not a declared argument. Declared: id, scopeId.")]
    [InlineData("APILITE025", "[McpAccess(McpAccessClass.Unscoped, Reason = \"\")]", "Guid id",
        "an unscoped declaration needs a non-blank Reason stating why no model applies")]
    [InlineData("APILITE025", "[McpAccess(McpAccessClass.Unscoped, Reason = \"   \")]", "Guid id",
        "an unscoped declaration needs a non-blank Reason stating why no model applies")]
    [InlineData("APILITE025", "[McpAccess(McpAccessClass.Unscoped)]", "Guid id",
        "an unscoped declaration needs a non-blank Reason stating why no model applies")]
    [InlineData("APILITE026", "[McpAccess(McpAccessClass.Bound)]", "Guid id, string scopeId", Sentence)]
    [InlineData("APILITE026",
        "[McpAccess(McpAccessClass.Resolved, Model = \"tenantId\", Kind = ResolvableKinds.Parcel, IdArg = \"id\", "
        + "Arg = \"scopeId\")]", "Guid id, string scopeId, string ws", "Resolved carries no Arg")]
    [InlineData("APILITE026",
        "[McpAccess(McpAccessClass.Resolved, Model = \"tenantId\", Kind = ResolvableKinds.Parcel, IdArg = \"id\", "
        + "Arg = \"ws\")]", "Guid id, string scopeId, string ws", "Resolved carries no Arg")]
    [InlineData("APILITE026", "[McpAccess(McpAccessClass.Unscoped, Reason = \"user-level\", Arg = \"scopeId\")]",
        "Guid id, string scopeId, string ws", "Unscoped carries no Model, Arg, Kind or IdArg")]
    [InlineData("APILITE026", "[McpAccess(McpAccessClass.Unscoped, Reason = \"user-level\", Arg = \"ws\")]",
        "Guid id, string scopeId, string ws", "Unscoped carries no Model, Arg, Kind or IdArg")]
    [InlineData("APILITE027", "[McpAccess(McpAccessClass.Bound, Model = \"scopeId\", Arg = \"missing\")]",
        "Guid id, string ws", "Arg 'missing' is not a declared argument. Declared: id, ws.")]
    [InlineData("APILITE027", "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"missing\")]",
        "Guid id, string ws", "Arg 'missing' is not a declared argument. Declared: id, ws.")]
    [InlineData("APILITE027",
        "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"ws\")]"
        + "[McpAccess(McpAccessClass.Bound, Model = \"scopeId\", Arg = \"missing\")]",
        "Guid id, string ws", "Arg 'missing' is not a declared argument. Declared: id, ws.")]
    [InlineData("APILITE028", "[McpAccess(McpAccessClass.Bound, Model = \"scopeId\", Arg = \"scopeId\")]",
        "Guid id, string? scopeId", "every model argument (scopeId) is optional, so a call can carry none of them")]
    [InlineData("APILITE026", "[McpAccess()]", "Guid id", "the class is not Bound, Resolved or Unscoped")]
    [InlineData("APILITE026", "[McpAccess(null)]", "Guid id", "the class is not Bound, Resolved or Unscoped")]
    public void A_refused_declaration_is_reported_once_names_the_tool_and_emits_nothing(
        string id, string attributes, string parameters, string reason)
    {
        var built = ModelMcpRun.Compile(ModelMcpHosts.Source(Tool(attributes, parameters)), NoAccessClass);

        var reported = Assert.Single(built.Diagnostics, d => d.Id == id);
        Assert.Equal(DiagnosticSeverity.Error, reported.Severity);
        Assert.StartsWith(
            Where + reason, reported.GetMessage(System.Globalization.CultureInfo.InvariantCulture),
            StringComparison.Ordinal);
        Assert.Equal([id], ModelMcpRun.Ids(built));
        Assert.DoesNotContain("t.x", built.Tools, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[APIL-198] each of the three classes, correctly declared, builds clean and emits the tool")]
    [InlineData("[McpAccess(McpAccessClass.Unscoped, Reason = \"user-level tool\")]", "Guid id")]
    [InlineData("[McpAccess(McpAccessClass.Bound, Model = \"scopeId\", Arg = \"scopeId\")]", "Guid id, Guid scopeId")]
    [InlineData(
        "[McpAccess(McpAccessClass.Resolved, Model = \"tenantId\", Kind = ResolvableKinds.Parcel, IdArg = \"id\")]",
        "Guid id")]
    public void A_correctly_declared_tool_is_emitted(string attributes, string parameters)
    {
        var built = Compile(attributes, parameters);

        Assert.DoesNotContain(built.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Empty(ModelMcpRun.Ids(built));
        Assert.Contains("XTool", built.Tools, StringComparison.Ordinal);
        Assert.Contains("t.x", built.Tools, StringComparison.Ordinal);
    }

    private static string Flat(ModelMcpRun.Built built) =>
        GeneratorCompileHarness.Unspaced(ModelMcpRun.Wrapper(built, "t.x"));

    [Fact(DisplayName = "[APIL-198] a Bound declaration is honoured when its argument is renamed: the Reach question "
        + "is asked about the renamed argument, once")]
    public void A_bound_tool_whose_argument_is_renamed_is_honoured()
    {
        var built = Compile("[McpAccess(McpAccessClass.Bound, Model = \"scopeId\", Arg = \"ws\")]", "Guid id, Guid ws");

        Assert.DoesNotContain(built.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("XTool", built.Tools, StringComparison.Ordinal);
        var text = Flat(built);
        Assert.Contains("McpArgs.GidN(__a,\"ws\")", text, StringComparison.Ordinal);
        Assert.Single(text.Split(".CanAccessScope(__uid,__m0.Value)").Skip(1));
        Assert.DoesNotContain("CanAccessTenant", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-198] a Bound declaration is honoured when its argument is a member of a body: the "
        + "Reach question is asked about that member, once, and the body is built")]
    public void A_bound_tool_whose_argument_is_nested_in_a_body_is_honoured()
    {
        var built = Compile(
            "[McpAccess(McpAccessClass.Bound, Model = \"scopeId\", Arg = \"scopeId\", "
            + "AbsentReason = \"nothing is read without it\")]", "ThingBody body",
            "public sealed record ThingBody(string? Name, string? ScopeId);\n");

        Assert.DoesNotContain(built.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("XTool", built.Tools, StringComparison.Ordinal);
        var text = Flat(built);
        Assert.Contains("McpArgs.Str(__a,\"scopeId\")", text, StringComparison.Ordinal);
        Assert.Single(text.Split(".CanAccessScope(__uid,__m0.Value)").Skip(1));
        Assert.Contains("ThingBody(", text, StringComparison.Ordinal);
    }

    private const string Kinds = """
        namespace Neemle.ApiLite
        {
            public static class ResolvableKinds
            {
                public const string Parcel = "parcel";
                public const string Page = "page";
                public static readonly string NotAConstant = "batch";
            }
        }
        """;

    [Fact(DisplayName = "[APIL-198] only a compile-time constant of the resolvable kinds counts as a covered kind: the "
        + "static field is not one")]
    public void A_non_constant_field_is_not_a_covered_kind()
    {
        var declared = GeneratorCompileHarness.Compile("KindsConstants", Kinds, FrameworkOnly);

        var read = McpToolGenerator.CoveredKinds(declared, ApiLiteBindings.Default);

        Assert.Equal(["page", "parcel"], read.Order(StringComparer.Ordinal));
    }

    [Fact(DisplayName = "the covered kinds the generator reads are exactly the ones ResolvableKinds declares")]
    public void The_generator_reads_the_covered_kinds_from_the_bound_declaration()
    {
        var declared = GeneratorCompileHarness.Compile(
            "KindsDeclaration",
            "class Marker { }",
            [.. GeneratorCompileHarness.FrameworkReferences(),
                TestMetadataCache.FromFile(typeof(Neemle.ApiLite.ResolvableKinds).Assembly.Location)]);

        var read = McpToolGenerator.CoveredKinds(declared, ApiLiteBindings.Default);

        var expected = typeof(Neemle.ApiLite.ResolvableKinds)
            .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!);
        Assert.Equal(expected.Order(StringComparer.Ordinal), read.Order(StringComparer.Ordinal));
        Assert.NotEmpty(read);
    }

    [Fact(DisplayName = "a compilation that cannot see ResolvableKinds covers no kind")]
    public void Without_the_declaration_no_resolved_kind_is_covered()
    {
        var bare = GeneratorCompileHarness.Compile("NoKindsDeclaration", "class Marker { }", FrameworkOnly);

        Assert.Empty(McpToolGenerator.CoveredKinds(bare, ApiLiteBindings.Default));
    }

    private static readonly MetadataReference[] FrameworkOnly =
        GeneratorCompileHarness.FrameworkReferences(systemTextJson: false);
}
