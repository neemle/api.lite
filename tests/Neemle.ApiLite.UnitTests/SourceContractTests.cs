using System.Xml.Linq;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class SourceContractTests
{
    private const string PassThroughLocal = "passedThrough";
    private const string PublishedLocal = "publishedEnvelope";
    private const string SiteAnchor = "var verbatim";
    private const string PublishedArmAnchor = "var publishedEnvelope";

    private static string Read(params string[] segments) =>
        File.ReadAllText(LibraryTree.Path(["src", .. segments])).Replace("\r\n", "\n", StringComparison.Ordinal);

    [Fact(DisplayName = "the two ApiParam targets have two different readers, so neither site is checked by the other's rules")]
    public void Each_api_param_target_has_its_own_reader()
    {
        var api = Read("Neemle.ApiLite.Generator", "ApiGenerator.cs");
        var mcp = Read("Neemle.ApiLite.Generator", "McpToolGenerator.cs");

        Assert.Contains("static (n, _) => n is ParameterSyntax", api, StringComparison.Ordinal);
        Assert.Contains("CheckUsage(symbol, declaration.Right)", api, StringComparison.Ordinal);

        Assert.Contains("MemberProse(spc, where, p.Name, shape, field, called)", mcp, StringComparison.Ordinal);
        Assert.Contains("ProseNobodyPublishes", mcp, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the refusal expression is built at one site, and only its published arm carries the envelope")]
    public void The_refusal_expression_has_one_site_and_only_the_published_arm_builds_the_envelope()
    {
        var site = MaskExpressionSite();

        Assert.Contains("BuildToolErrorEnvelope", PublishedArmOf(site), StringComparison.Ordinal);
        Assert.DoesNotContain("BuildToolErrorEnvelope", MaskedArmOf(site), StringComparison.Ordinal);
        Assert.Contains($"[{PassThroughLocal}, .. {PublishedLocal}]", site, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an entry mask takes the masked arm and a published refusal takes the envelope arm")]
    public void An_entry_mask_takes_the_masked_arm_and_a_published_refusal_takes_the_envelope_arm()
    {
        var site = MaskExpressionSite();
        var envelope = PublishedArmOf(site);
        var passThrough = MaskedArmOf(site);

        Assert.Contains("entryMask", passThrough, StringComparison.Ordinal);
        Assert.Contains("verbatim.AddRange(published)", passThrough, StringComparison.Ordinal);

        Assert.Contains("published.Select", envelope, StringComparison.Ordinal);
        Assert.DoesNotContain("entryMask", envelope, StringComparison.Ordinal);
        Assert.DoesNotContain("verbatim", envelope, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the runtime argument reader states no tool default of its own")]
    public void The_runtime_argument_reader_states_no_tool_default()
    {
        var runtime = Read("Neemle.ApiLite.Runtime", "McpArgs.cs");

        Assert.DoesNotContain("Untitled", runtime, StringComparison.Ordinal);
        Assert.DoesNotContain("\"section\"", runtime, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ToolText keeps structuredContent optional and additive")]
    public void ToolText_keeps_structuredContent_optional_and_additive()
    {
        var src = Read("Neemle.ApiLite.Runtime", "McpWire.cs");
        var start = src.IndexOf("public static string ToolText(", StringComparison.Ordinal);
        Assert.True(start >= 0, "ToolText not found");
        var end = src.IndexOf("\n    }", start, StringComparison.Ordinal);
        var body = src[start..end];

        Assert.Contains("string? structuredContentJson = null", body);
        Assert.Contains("if (structuredContentJson is not null)", body);
        Assert.Contains("WritePropertyName(\"structuredContent\")", body);
    }

    [Fact(DisplayName = "BuildToolErrorEnvelope pins the Utf8JsonWriter construction idiom and the four kind values")]
    public void BuildToolErrorEnvelope_pins_the_Utf8JsonWriter_construction_idiom()
    {
        var body = ExtractMember(Read("Neemle.ApiLite.Runtime", "McpWire.cs"), "public static string BuildToolErrorEnvelope(");

        Assert.Contains("OutcomeErrorKind kind, string message", body);

        Assert.Contains("OutcomeErrorKind.Validation => \"validation\"", body);
        Assert.Contains("OutcomeErrorKind.Forbidden => \"forbidden\"", body);
        Assert.Contains("OutcomeErrorKind.NotFound => \"notFound\"", body);
        Assert.Contains("OutcomeErrorKind.Conflict => \"conflict\"", body);
        Assert.Contains("_ => \"validation\",", body);
        Assert.DoesNotContain("not_found", body);

        Assert.Contains("new Utf8JsonWriter(ms)", body);
        Assert.DoesNotContain("$\"", body);
        Assert.DoesNotContain("WriteRawValue(message)", body);
    }

    [Fact(DisplayName = "ToToolResult pins the optional onStructured parameter and wires the error envelope")]
    public void ToToolResult_pins_the_optional_onStructured_param_and_wires_the_error_envelope()
    {
        var src = Read("Neemle.ApiLite.Runtime", "McpWire.cs");
        var start = src.IndexOf("public static string ToToolResult<T>(", StringComparison.Ordinal);
        Assert.True(start >= 0, "ToToolResult<T> not found");
        var end = src.IndexOf(";", start, StringComparison.Ordinal) + 1;
        Assert.True(end > start, "ToToolResult<T> has no statement terminator");
        var decl = Canonical(src[start..end]);

        Assert.Equal(
            Canonical(
                """
                public static string ToToolResult<T>(
                    string id, Outcome<T> outcome, Func<T?, string> onOk, Func<T?, string>? onStructured = null) =>
                    outcome.Error is { } e
                        ? ToolError(id, e.Message, BuildToolErrorEnvelope(e.Kind, e.Message))
                        : ToolText(id, onOk(outcome.Value), onStructured?.Invoke(outcome.Value));
                """),
            decl);
    }

    [Fact(DisplayName = "ToolError keeps structuredContent optional and additive")]
    public void ToolError_keeps_structuredContent_optional_and_additive()
    {
        var body = ExtractMember(Read("Neemle.ApiLite.Runtime", "McpWire.cs"), "public static string ToolError(");

        Assert.Contains("string? structuredContentJson = null", body);
        Assert.Contains("if (structuredContentJson is not null)", body);
        Assert.Contains("WritePropertyName(\"structuredContent\")", body);
    }

    [Fact(DisplayName = "the pre-dispatch refusal renderer is declared once in the argument checks")]
    public void The_pre_dispatch_refusal_renderer_is_declared_in_the_argument_checks()
    {
        Assert.Contains(
            "public static string RefusedBeforeDispatch(string id, string message) =>",
            Read("Neemle.ApiLite.Runtime", "McpArgumentValidation.cs"), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "TryScalarMap keeps its signature and delegates to the one admission decision")]
    public void The_scalar_entry_point_is_one_delegation()
    {
        var body = Body(Read("Neemle.ApiLite.Runtime", "McpArgs.cs"), "public static bool TryScalarMap(");

        Assert.Contains("allowsStringArrayValues: false", body, StringComparison.Ordinal);
        Assert.Contains("TryConfiguredMap(a, name,", body, StringComparison.Ordinal);
        Assert.DoesNotContain("AdmitMapValue(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("EnumerateObject()", body, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "neither map door keeps a map-value decision of its own")]
    [InlineData("McpArgs.cs", "internal static bool TryConfiguredMapValue(")]
    [InlineData("McpArgumentValidation.cs", "public static string? ValidateMapArguments(")]
    public void Neither_door_holds_its_own_copy_of_the_decision(string file, string signature)
    {
        var body = Body(Read("Neemle.ApiLite.Runtime", file), signature);

        Assert.Equal(1, Occurrences(body, "AdmitMapValue("));
        foreach (var tell in new[]
        {
            "JsonValueKind.True", "JsonValueKind.False", "JsonValueKind.Number", "JsonValueKind.Array",
            "Representable(", "MapValueRefusal(", "MapArrayElementRefusal(", "MapNumberRefusal(",
        })
            Assert.DoesNotContain(tell, body, StringComparison.Ordinal);

        Assert.Equal(1, Occurrences(body, "MapRefusal("));
    }

    [Fact(DisplayName = "the runtime project references no project and links no file")]
    public void The_runtime_project_stands_alone()
    {
        var runtime = XDocument.Load(LibraryTree.Path("src", "Neemle.ApiLite.Runtime", "Neemle.ApiLite.Runtime.csproj"));

        Assert.Empty(runtime.Descendants("ProjectReference"));
        Assert.Empty(runtime.Descendants("Compile"));
    }

    private static string Canonical(string source) =>
        System.Text.RegularExpressions.Regex.Replace(
            System.Text.RegularExpressions.Regex.Replace(source, @"\s+", " "),
            @"(?<![A-Za-z0-9_])\s|\s(?![A-Za-z0-9_])", "");

    private static string ExtractMember(string src, string signature)
    {
        var start = src.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{signature} not found");
        var end = src.IndexOf("\n    }", start, StringComparison.Ordinal);
        Assert.True(end > start, $"could not bound the member body for {signature}");
        return src[start..end];
    }

    private static string PublishedArmOf(string site) =>
        site[site.IndexOf(PublishedArmAnchor, StringComparison.Ordinal)..];

    private static string MaskedArmOf(string site) =>
        site[..site.IndexOf(PublishedArmAnchor, StringComparison.Ordinal)];

    private static string MaskExpressionSite()
    {
        var src = Read("Neemle.ApiLite.Generator", "McpToolGenerator.cs");

        var start = src.IndexOf(SiteAnchor, StringComparison.Ordinal);
        Assert.True(
            start >= 0,
            $"the MCP generator no longer builds the wrapper's refusal expression under the name '{SiteAnchor}'. "
                + "Every generated wrapper is rendered from that one site, so re-point these pins rather than dropping them.");

        var end = src.IndexOf("\n\n", start, StringComparison.Ordinal);
        Assert.True(end > start, "could not bound the refusal-expression site in the MCP generator");

        var site = src[start..end];
        Assert.Contains(PublishedArmAnchor, site, StringComparison.Ordinal);
        Assert.Contains("var maskExpr", site, StringComparison.Ordinal);
        return site;
    }

    private static int Occurrences(string haystack, string needle)
    {
        var found = 0;
        for (var at = haystack.IndexOf(needle, StringComparison.Ordinal); at >= 0;
             at = haystack.IndexOf(needle, at + needle.Length, StringComparison.Ordinal))
            found++;
        return found;
    }

    private static string Body(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0,
            $"'{signature}' is not in that source at all, so every assertion over its body would be vacuous");

        var next = -1;
        foreach (var boundary in new[] { "\n    public ", "\n    private ", "\n    internal " })
        {
            var at = source.IndexOf(boundary, start + signature.Length, StringComparison.Ordinal);
            if (at >= 0 && (next < 0 || at < next)) next = at;
        }

        var body = next < 0 ? source[start..] : source[start..next];
        Assert.Contains("\n", body, StringComparison.Ordinal);
        return body;
    }
}
