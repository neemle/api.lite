using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite;
using Xunit;
using static Neemle.ApiLite.Tests.GeneratedText;

namespace Neemle.ApiLite.Tests;

public class McpCatalogueBindingSeamTests
{
    private const string Diagnostic = "APILITE009";

    private const string Unemittable = "APILITE007";

    private const string LegalCatalogue =
        """("thing.read", "read one thing", [Opt("id", "thing UUID"), Opt("thingId", "alias for id")]),""";

    private const string RequiredCatalogue =
        """("thing.read", "read one thing", [Req("id", "thing UUID")]),""";

    private const string LegalArguments = "\"id = id | thingId\"";

    private const string Mask = "Thing not found or access denied";

    private const string OwnLiteral = "Invalid id: expected a UUID";

    private const string OwnLiteralEntry = "\"id = " + OwnLiteral + "\"";

    private const string Wire = "global::Neemle.ApiLite.McpWire";

    [Fact(DisplayName = "the fixture this seam is measured on is real code, not unresolved symbols")]
    public void The_fixture_compiles_on_its_own()
    {
        var errors = Compile(Source("thing.read", LegalArguments, LegalCatalogue))
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToList();

        Assert.True(errors.Count == 0,
            "the fixture must compile before a generator verdict on it means anything: "
            + string.Join(" | ", errors.Select(e => e.ToString())));
    }

    [Fact(DisplayName = "an [McpTool] whose bindings the catalogue declares emits a wrapper and no APILITE009")]
    public void The_agreeing_shape_emits_a_wrapper()
    {
        var (diagnostics, generated) = Run(Source("thing.read", LegalArguments, LegalCatalogue));

        Assert.DoesNotContain(diagnostics, d => d.Id == Diagnostic);
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("ThingReadTool", generated);
    }

    [Fact(DisplayName = "an alias the catalogue does not declare fails the build BY NAME")]
    public void An_undeclared_alias_is_refused()
    {
        var (diagnostics, generated) = Run(
            Source("thing.read", "\"id = id | thingIdent\"", LegalCatalogue));

        var reported = Only(diagnostics);
        Assert.Contains("thingIdent", reported.GetMessage());
        Assert.Contains("thing.read", reported.GetMessage());
        Assert.Equal("", generated);
    }

    [Fact(DisplayName = "a bound PARAMETER name the catalogue does not declare fails the build BY NAME")]
    public void An_undeclared_parameter_name_is_refused()
    {
        var (diagnostics, _) = Run(Source(
            "thing.read",
            null,
            """("thing.read", "read one thing", [Opt("thingId", "thing UUID")]),"""));

        var reported = Only(diagnostics);
        Assert.Contains("'id'", reported.GetMessage());
        Assert.Contains("thingId", reported.GetMessage());
    }

    [Fact(DisplayName = "a REQUIRED catalogue argument the wrapper never binds fails the build BY NAME")]
    public void An_unbound_required_argument_is_refused()
    {
        var (diagnostics, generated) = Run(Source(
            "thing.read",
            "\"id = thingId\"",
            """("thing.read", "read one thing", [Req("id", "thing UUID"), Opt("thingId", "alias for id")]),"""));

        var reported = Only(diagnostics);
        Assert.Contains("'id' REQUIRED", reported.GetMessage());
        Assert.Contains("thing.read", reported.GetMessage());
        Assert.Equal("", generated);
    }

    [Fact(DisplayName = "a tool name the catalogue does not carry fails the build BY NAME")]
    public void An_undeclared_tool_name_is_refused()
    {
        var (diagnostics, _) = Run(Source("thing.readx", LegalArguments, LegalCatalogue));

        var reported = Only(diagnostics);
        Assert.Contains("thing.readx", reported.GetMessage());
    }

    [Fact(DisplayName = "a hand-declared tool whose register went missing fails the build BY NAME, rather than "
                        + "being advertised by nothing and checked by nothing")]
    public void A_missing_catalogue_is_refused()
    {
        var (diagnostics, generated) = Run(Source("thing.read", LegalArguments, LegalCatalogue).Replace(
            "private static readonly (string Name, string Desc, Arg[] Args)[] Tools",
            "private static readonly (string Name, string Desc, Arg[] Args)[] Catalogue",
            StringComparison.Ordinal));

        var reported = Only(diagnostics);
        Assert.Contains("'thing.read' is declared NOWHERE", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Equal("", generated);
    }

    [Fact(DisplayName = "a host with NO register at all is the migration's END STATE, not a failure: every tool "
                        + "that carries its own Description still emits")]
    public void A_host_with_no_register_at_all_still_emits_the_described_tools()
    {
        var (diagnostics, generated) = Run(
            Source("thing.read", LegalArguments, null, null, "read one thing"));

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("\"thing.read\" => ThingReadTool(", generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a register that is present but EMPTY is a half-removed one and still fails the build")]
    public void An_empty_register_is_refused()
    {
        var (diagnostics, generated) = Run(Source("thing.read", LegalArguments, ""));

        var reported = Only(diagnostics, "APILITE009");
        Assert.Contains("EMPTY", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Equal("", generated);
    }

    [Fact(DisplayName = "a REQUIRED argument's own malformed literal takes the Validation road, not the Mask")]
    public void A_malformed_required_argument_keeps_its_own_literal_and_kind()
    {
        var (diagnostics, generated) = Run(Source("thing.read", null, RequiredCatalogue, OwnLiteralEntry));

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains(
            Compact($"{Wire}.ToolError(__id, \"{OwnLiteral}\", "), Compact(generated), StringComparison.Ordinal);
        Assert.Contains(
            Compact($"{Wire}.BuildToolErrorEnvelope(global::Neemle.ApiLite.OutcomeErrorKind.Validation, "
                + $"\"{OwnLiteral}\")"),
            Compact(generated), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the wrapper reaches the envelope and the argument readers by their FULLY-QUALIFIED runtime names, so no host member can shadow them")]
    public void The_wrapper_names_the_runtime_library_rather_than_a_host_member()
    {
        var generated = Run(Source("thing.read", LegalArguments, LegalCatalogue)).Generated;

        Assert.Contains($"{Wire}.ToolError(__id,", generated, StringComparison.Ordinal);
        Assert.Contains($"{Wire}.ToolText(__id,", generated, StringComparison.Ordinal);
        Assert.Contains("global::Neemle.ApiLite.McpArgs.GidN(__a,", generated, StringComparison.Ordinal);

        foreach (var unqualified in new[] { " ToolError(", " ToolText(", " BuildToolErrorEnvelope(", " GidN(" })
            Assert.DoesNotContain(unqualified, generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a host that declares its own ToolError does NOT capture the wrapper's envelope call")]
    public void A_host_member_of_the_same_name_does_not_capture_the_call()
    {
        var shadowing = Source("thing.read", LegalArguments, LegalCatalogue).Replace(
            "public FixtureHost() { }",
            "public FixtureHost() { }\n\n                public string ToolError(string id, string message, string? s = null) => \"SHADOW\";",
            StringComparison.Ordinal);

        var (diagnostics, generated) = Run(shadowing);

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains($"{Wire}.ToolError(__id,", generated, StringComparison.Ordinal);
        Assert.DoesNotContain(" ToolError(", generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the per-argument literal replaces ONLY the binding refusal — the masked collapse keeps both of its arms")]
    public void The_masked_collapse_is_untouched_by_a_per_argument_literal()
    {
        var masked = $"{Wire}.ToolError(__id, \"{Mask}\")";

        var withoutOwn = Run(Source("thing.read", null, RequiredCatalogue)).Generated;
        var withOwn = Run(Source("thing.read", null, RequiredCatalogue, OwnLiteralEntry)).Generated;

        Assert.Equal(3, Occurrences(Compact(withoutOwn), Compact(masked)));
        Assert.Equal(2, Occurrences(Compact(withOwn), Compact(masked)));

        Assert.Contains(
            Compact("return __e.Kind is global::Neemle.ApiLite.OutcomeErrorKind.NotFound "
            + "or global::Neemle.ApiLite.OutcomeErrorKind.Forbidden"
            + $" ? {masked}"),
            Compact(withOwn), StringComparison.Ordinal);
        Assert.Matches(
            @"if \(__outcome\.Value is not \{\s*\} __v\)\s*\{\s*return " + System.Text.RegularExpressions.Regex.Escape(masked) + @";\s*\}",
            withOwn);
        Assert.DoesNotContain(Compact($"{masked},"), Compact(withOwn), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a malformed literal on an argument the catalogue calls OPTIONAL is refused — absence would be reported as a typo")]
    public void A_malformed_literal_on_an_optional_argument_is_refused()
    {
        var (diagnostics, generated) = Run(Source("thing.read", null, LegalCatalogue, OwnLiteralEntry));

        var reported = Only(diagnostics);
        Assert.Contains("OPTIONAL", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("'id'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Equal("", generated);
    }

    [Fact(DisplayName = "a malformed literal no binding can ever return is refused rather than emitted and never reached")]
    public void A_malformed_literal_that_no_binding_can_return_is_refused()
    {
        var (diagnostics, generated) = Run(Source(
            "thing.read", null, RequiredCatalogue, "\"userId = Invalid userId: expected a UUID\""));

        var reported = Only(diagnostics, Unemittable);
        Assert.Contains("userId", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Equal("", generated);
    }

    [Fact(DisplayName = "a malformed literal spelled exactly like the Mask is refused — that is the confusion it exists to remove")]
    public void A_malformed_literal_that_repeats_the_mask_is_refused()
    {
        var (diagnostics, generated) = Run(Source(
            "thing.read", null, RequiredCatalogue, $"\"id = {Mask}\""));

        var reported = Only(diagnostics, Unemittable);
        Assert.Contains("Mask", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Equal("", generated);
    }

    [Theory(DisplayName = "a malformed entry that is not '<parameter> = <literal>' is refused BY ENTRY")]
    [InlineData("\"id\"", "id")]
    [InlineData("\"id = \"", "id")]
    [InlineData("\"nothing = Invalid nothing\"", "nothing")]
    public void An_unreadable_malformed_entry_is_refused(string entry, string named)
    {
        var (diagnostics, generated) = Run(Source("thing.read", null, RequiredCatalogue, entry));

        var reported = Only(diagnostics, Unemittable);
        Assert.Contains(named, reported.GetMessage(), StringComparison.Ordinal);
        Assert.Equal("", generated);
    }

    private const string SetCatalogue =
        """("thing.read", "read one thing", [OptSet("id", "thing UUIDs")]),""";

    private static string SetSource(bool hostDeclaresHelper)
    {
        var source = Source("thing.read", null, SetCatalogue)
            .Replace("Guid id)", "System.Collections.Generic.IReadOnlyList<string>? id)", StringComparison.Ordinal);
        return hostDeclaresHelper
            ? source.Replace(
                "public static System.Guid? GidN(object arguments, string name) => null;",
                "public static System.Guid? GidN(object arguments, string name) => null;\n"
                + "                public static bool TryStrSet(object arguments, string name, "
                + "out System.Collections.Generic.List<string>? value, out string error) "
                + "{ value = null; error = \"\"; return true; }",
                StringComparison.Ordinal)
            : source;
    }

    [Fact(DisplayName = "a string-set argument demands a REFUSAL-CARRYING helper by name, and emits nothing while the host has none")]
    public void A_set_argument_demands_a_refusal_carrying_helper()
    {
        var (diagnostics, generated) = Run(SetSource(hostDeclaresHelper: false));

        var reported = Only(diagnostics, Unemittable);
        Assert.Contains("TryStrSet", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Equal("", generated);
    }

    [Fact(DisplayName = "a string-set argument binds through the guard shape, so a malformed set is REFUSED rather than read as 'match every value'")]
    public void A_set_argument_binds_through_the_guard_shape()
    {
        var (diagnostics, generated) = Run(SetSource(hostDeclaresHelper: true));

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Matches(
            @"if \(!global::Neemle\.ApiLite\.McpArgs\.TryStrSet\(__a, ""id"", out var __k0, out var __g0\)\)\s*\{\s*return global::Neemle\.ApiLite\.McpWire\.ToolError\(__id, __g0\);\s*\}",
            generated);

        Assert.DoesNotContain("var __k0 = global::Neemle.ApiLite.McpArgs.TryStrSet(", generated, StringComparison.Ordinal);
        Assert.DoesNotContain($"if (__k0 is not {{ }} __b0) return ToolError(__id, \"{Mask}\");",
            generated, StringComparison.Ordinal);
    }

    private static Diagnostic Only(Diagnostic[] diagnostics) => Only(diagnostics, Diagnostic);

    private static Diagnostic Only(Diagnostic[] diagnostics, string id)
    {
        var reported = diagnostics.Where(d => d.Id == id).ToList();
        Assert.True(reported.Count == 1,
            $"expected exactly one {id}, got {reported.Count}: "
            + string.Join(" | ", diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        Assert.Equal(DiagnosticSeverity.Error, reported[0].Severity);
        return reported[0];
    }

    private static int Occurrences(string haystack, string needle)
    {
        var count = 0;
        for (var i = haystack.IndexOf(needle, StringComparison.Ordinal); i >= 0;
             i = haystack.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    private static (Diagnostic[] Diagnostics, string Generated) Run(string source) =>
        GeneratorCompileHarness.Generate(Compile(source), "ApiLite.McpTools.g.cs", new McpToolGenerator());

    private static CSharpCompilation Compile(string source) =>
        GeneratorCompileHarness.Compile("CatalogueSeam", source, FrameworkOnly);

    private static readonly MetadataReference[] FrameworkOnly = GeneratorCompileHarness.FrameworkReferences(systemTextJson: false);

    private static string Source(string tool, string? arguments, string catalogue) =>
        Source(tool, arguments, catalogue, null);

    private static string Source(string tool, string? arguments, string catalogue, string? malformed) =>
        Source(tool, arguments, catalogue, malformed, null);

    private static string Source(
        string tool, string? arguments, string? catalogue, string? malformed, string? description) =>
        FixtureTemplate
            .Replace("{TOOL}", tool, StringComparison.Ordinal)
            .Replace("{ARGUMENTS}", arguments is null ? "" : $",\n                Arguments = [{arguments}]", StringComparison.Ordinal)
            .Replace("{MALFORMED}", malformed is null ? "" : $",\n                Malformed = [{malformed}]", StringComparison.Ordinal)
            .Replace("{DESCRIPTION}", description is null ? "" : $",\n                Description = \"{description}\"", StringComparison.Ordinal)
            .Replace("{REGISTER}", catalogue is null ? "" : Register(catalogue), StringComparison.Ordinal);

    private static string Register(string catalogue) => """
                private sealed record Arg(string Name, string Type, bool Required, string? Hint = null, bool AcceptsBareString = false);
                private static Arg Req(string n, string? hint = null) => new(n, "string", true, hint);
                private static Arg Opt(string n, string? hint = null) => new(n, "string", false, hint);
                private static Arg OptSet(string n, string? hint = null) => new(n, "array", false, hint, true);

                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    {CATALOGUE}
                };
        """.Replace("{CATALOGUE}", catalogue, StringComparison.Ordinal);

    private const string FixtureTemplate = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Neemle.ApiLite
        {
            public enum McpTenancyClass { Bound, Resolved, TenantFree }

            [AttributeUsage(AttributeTargets.Method)]
            public sealed class McpTenancyAttribute(McpTenancyClass scope) : Attribute
            {
                public McpTenancyClass Scope { get; } = scope;
                public string Kind { get; set; } = "";
                public string IdArg { get; set; } = "";
                public string Reason { get; set; } = "";
            }

            [AttributeUsage(AttributeTargets.Class)]
            public sealed class McpToolHostAttribute : Attribute { }

            [AttributeUsage(AttributeTargets.Method)]
            public sealed class McpToolAttribute : Attribute
            {
                public McpToolAttribute(string tool) { Tool = tool; }
                public string Tool { get; }
                public string Mask { get; set; } = "";
                public string Description { get; set; } = "";
                public Type? View { get; set; }
                public Type? Serialized { get; set; }
                public string Render { get; set; } = "Render";
                public string StampFrom { get; set; } = "";
                public string[] Arguments { get; set; } = new string[0];
                public string[] Malformed { get; set; } = new string[0];
            }

            [AttributeUsage(AttributeTargets.Parameter)]
            public sealed class CurrentUserAttribute : Attribute { }
        }

        namespace System.Text.Json.Serialization
        {
            [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
            public sealed class JsonSerializableAttribute : Attribute
            {
                public JsonSerializableAttribute(Type type) { Registered = type; }
                public Type Registered { get; }
            }
        }

        namespace Neemle.ApiLite
        {
            public sealed class Outcome<T> { }

            public enum OutcomeErrorKind { Validation, Forbidden, NotFound, Conflict }

            public static class McpWire
            {
                public static string ToolError(string id, string message, string? structured = null) => "";
                public static string ToolText(string id, string message, string? structured = null) => "";
                public static string BuildToolErrorEnvelope(OutcomeErrorKind kind, string message) => "";
            }


            // The two records the generated catalogue entry is built from. Declared here, in the fixture,
            // for the same reason McpWire and McpArgs are: what the wrapper compiles against has to be
            // visible in the file that asserts on it, not inherited from whatever the test assembly
            // happens to reference.
            public readonly record struct McpToolArgumentSpec(
                string Name, string Type, bool Required, string? Hint, bool AcceptsBareString = false,
                System.Collections.Generic.IReadOnlyList<string>? SatisfiedBy = null);

            public readonly record struct McpToolSpec(
                string Name, string Description, System.Collections.Generic.IReadOnlyList<McpToolArgumentSpec> Args);
            public static class McpArgs
            {
                public static System.Guid? GidN(object arguments, string name) => null;
            }
        }

        namespace CatalogueFixture
        {
            public sealed class Pat { }

            public sealed record Thing(Guid Id, Guid TenantId, Guid ScopeId);

            public sealed record ThingDetail(Thing Thing);

            public static class ThingView
            {
                public static string Render(Thing thing) => "";
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(ThingDetail))]
            public sealed class ThingJson { }

            public sealed class ThingController
            {
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("{TOOL}",
                    Mask = "Thing not found or access denied",
                    View = typeof(ThingView),
                    Serialized = typeof(ThingJson){ARGUMENTS}{MALFORMED}{DESCRIPTION})]
                public Task<Neemle.ApiLite.Outcome<ThingDetail>> Read([CurrentUser] Guid userId, Guid id) =>
                    Task.FromResult(new Neemle.ApiLite.Outcome<ThingDetail>());
            }

            [McpToolHost]
            public partial class FixtureHost
            {
                public System.Threading.Tasks.Task<string?> AdmitTenancy(System.IServiceProvider sp, string rpcId, System.Guid userId, Neemle.ApiLite.McpTenancyClass scope, string? tenantArg, string? scopeArg, string? kind, string? idValue) =>
                    System.Threading.Tasks.Task.FromResult<string?>(null);

                public FixtureHost() { }

                public System.Threading.Tasks.Task Audit(
                    Pat pat, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                    System.Threading.Tasks.Task.CompletedTask;

        {REGISTER}
            }
        }
        """;
}
