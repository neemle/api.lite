using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Xml.Linq;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace Neemle.ApiLite.Tests;

public class ApiLiteBindingsTests
{
    private const string OptionPrefix = "build_property.ApiLite";

    private static readonly (string Key, string Today)[] Defaults =
    [
        ("ApiHelpers", "Neemle.ApiLite.ApiHelpers"),
        ("TenantAccess", "Neemle.ApiLite.ITenantAccess"),
        ("AdmissionStage", "Neemle.ApiLite.IAdmissionStage"),
        ("RequestFacts", "Neemle.ApiLite.RequestFacts"),
        ("Outcome", "Neemle.ApiLite.Outcome<T>"),
        ("McpWire", "Neemle.ApiLite.McpWire"),
        ("McpArgs", "Neemle.ApiLite.McpArgs"),
        ("McpArgumentValidation", "Neemle.ApiLite.McpArgumentValidation"),
        ("Clearable", "Neemle.ApiLite.Clearable<T>"),
        ("StrictNumeric", "Neemle.ApiLite.StrictNumeric<T>"),
        ("ResolvableKinds", "Neemle.ApiLite.ResolvableKinds"),
        ("McpToolSpec", "Neemle.ApiLite.McpToolSpec"),
        ("McpToolArgumentSpec", "Neemle.ApiLite.McpToolArgumentSpec"),
        ("OutcomeErrorKind", "Neemle.ApiLite.OutcomeErrorKind"),
        ("ActorEnter", ""),
        ("UniqueViolationCatch", ""),
        ("TenantRouteToken", "tenantId"),
        ("ScopeRouteToken", "scopeId"),
        ("Json", "jsonlite"),
    ];

    private static string Fixture(string name)
    {
        var assembly = typeof(ApiLiteBindingsTests).Assembly;
        using var stream = assembly.GetManifestResourceStream("bindings." + name + ".fixture")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string Value(ApiLiteBindings b, string key) =>
        (string)typeof(ApiLiteBindings).GetProperty(key)!.GetValue(b)!;

    [Fact(DisplayName = "the binding table's defaults are exactly today's strings, and every string key is pinned")]
    public void Defaults_are_todays_strings_and_every_key_is_pinned()
    {
        foreach (var (key, today) in Defaults)
            Assert.Equal(today, Value(ApiLiteBindings.Default, key));

        var declared = typeof(ApiLiteBindings)
            .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Where(p => p.PropertyType == typeof(string) && p.CanWrite)
            .Select(p => p.Name)
            .Order(StringComparer.Ordinal);
        Assert.Equal(Defaults.Select(d => d.Key).Order(StringComparer.Ordinal), declared);
    }

    [Fact(DisplayName = "an absent, blank or default-valued option reads as the default; 'none' switches the two ORM fragments off")]
    public void The_reader_falls_back_to_the_default_and_none_switches_a_fragment_off()
    {
        Assert.Equal(ApiLiteBindings.Default, ApiLiteBindings.From(new Options(new())));

        var blanks = Defaults.ToDictionary(d => OptionPrefix + d.Key, _ => "   ");
        Assert.Equal(ApiLiteBindings.Default, ApiLiteBindings.From(new Options(blanks)));

        var same = Defaults.ToDictionary(d => OptionPrefix + d.Key, d => d.Today);
        Assert.Equal(ApiLiteBindings.Default, ApiLiteBindings.From(new Options(same)));

        var off = ApiLiteBindings.From(new Options(new()
        {
            [OptionPrefix + "ActorEnter"] = "none",
            [OptionPrefix + "UniqueViolationCatch"] = "none",
        }));
        Assert.Equal("", off.ActorEnter);
        Assert.Equal("", off.UniqueViolationCatch);

        var typed = ApiLiteBindings.From(new Options(new() { [OptionPrefix + "McpWire"] = " Alt.Wire " }));
        Assert.Equal("Alt.Wire", typed.McpWire);
        Assert.Equal("global::Alt.Wire", typed.WireRef);
        Assert.Equal("Neemle.ApiLite.McpArgs", typed.McpArgs);
    }

    public static TheoryData<string> EveryKey => new(Defaults.Select(d => d.Key));

    [Theory(DisplayName = "every binding key is read from its own option, and from no other option")]
    [MemberData(nameof(EveryKey))]
    public void Each_key_is_read_from_its_own_option_only(string key)
    {
        var replacement = "Alt.Reader_" + key;
        var read = ApiLiteBindings.From(new Options(new() { [OptionPrefix + key] = replacement }));
        foreach (var (other, today) in Defaults)
            Assert.Equal(other == key ? replacement : today, Value(read, other));
    }

    private static XDocument PackageAsset(string name) =>
        XDocument.Load(LibraryTree.Path("src", "Neemle.ApiLite", "assets", name));

    [Fact(DisplayName = "the package's build assets declare exactly the binding keys as compiler-visible properties")]
    public void The_compiler_visible_properties_are_exactly_the_binding_keys()
    {
        var expected = Defaults.Select(d => "ApiLite" + d.Key).Append("ApiLitePreCompile")
            .Order(StringComparer.Ordinal).ToArray();
        var declared = PackageAsset("Neemle.ApiLite.props").Descendants("CompilerVisibleProperty")
            .Select(e => (string)e.Attribute("Include")!).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(expected, declared);
    }

    [Fact(DisplayName = "the pre-compile target forwards each binding key to the runner from its own build property")]
    public void The_precompile_target_forwards_every_binding_key_from_its_own_property()
    {
        var forwarded = PackageAsset("Neemle.ApiLite.targets").Descendants("_ApiLiteOption")
            .Select(e => (string)e.Attribute("Include")!).Where(f => f.StartsWith("ApiLite", StringComparison.Ordinal)).ToArray();
        Assert.Equal(Defaults.Count(), forwarded.Length);
        foreach (var (key, _) in Defaults)
        {
            var line = Assert.Single(forwarded, f => f.StartsWith("ApiLite" + key + "=", StringComparison.Ordinal));
            Assert.Contains("$(ApiLite" + key + ")", line, StringComparison.Ordinal);
        }
    }

    private static readonly string[] JsonLiteEmitterProperties =
        ["JsonLiteRootAttributes", "JsonLiteNaming", "JsonLiteEnumStyle", "JsonLiteNameAttributes", "JsonLiteIgnoreAttributes", "JsonLiteStringEnumAttributes"];

    [Fact(DisplayName = "the pre-compile target forwards every json.lite emitter build property to the runner from its own property, so a pre-compiled build plans the same codecs as the in-compiler one")]
    public void The_precompile_target_forwards_the_json_lite_emitter_properties()
    {
        var forwarded = PackageAsset("Neemle.ApiLite.targets").Descendants("_ApiLiteOption")
            .Select(e => (string)e.Attribute("Include")!).Where(f => f.StartsWith("JsonLite", StringComparison.Ordinal)).ToArray();
        Assert.Equal(JsonLiteEmitterProperties.Length, forwarded.Length);
        foreach (var key in JsonLiteEmitterProperties)
        {
            var line = Assert.Single(forwarded, f => f.StartsWith(key + "=", StringComparison.Ordinal));
            Assert.Contains("$(" + key + ")", line, StringComparison.Ordinal);
        }
    }

    private static readonly string EndpointsSource = Fixture("Endpoints");

    private sealed class Options(Dictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value) =>
            values.TryGetValue(key, out value);
    }

    private sealed class Provider(AnalyzerConfigOptions global) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions => global;

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => global;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => global;
    }

    private sealed record Emitted(string Text, ImmutableArray<Diagnostic> Diagnostics);

    private static Dictionary<string, string> Set(params (string Key, string Value)[] pairs) =>
        pairs.ToDictionary(p => OptionPrefix + p.Key, p => p.Value);

    private static Emitted Generate(
        string source, IIncrementalGenerator generator, string hint, Dictionary<string, string>? options = null)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Bnd", source, GeneratorCompileHarness.ShippedReferences(), uniqueName: false);
        var driver = CSharpGeneratorDriver.Create(
            new[] { generator.AsSourceGenerator() }, null, null, new Provider(new Options(options ?? new())));
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        var text = string.Concat(output.SyntaxTrees
            .Where(t => t.FilePath.EndsWith(hint, StringComparison.Ordinal))
            .Select(t => t.ToString()));
        return new Emitted(text, diagnostics);
    }

    private static readonly (string Key, string Value)[] Hooks =
    [
        ("ActorEnter", "global::SampleOrm.DbActor.EnterUser"),
        ("UniqueViolationCatch", "catch (global::Npgsql.PostgresException __pg) when (__pg.SqlState == \"23505\")"),
    ];

    private static Dictionary<string, string> WithHooks(Dictionary<string, string>? options, bool pinHooks)
    {
        var merged = pinHooks ? Set(Hooks) : new Dictionary<string, string>();
        foreach (var (key, value) in options ?? new()) merged[key] = value;
        return merged;
    }

    private static Emitted Endpoints(Dictionary<string, string>? options = null, bool pinHooks = true) =>
        Generate(EndpointsSource, new ApiGenerator(), "ApiLite.Endpoints.g.cs", WithHooks(options, pinHooks));

    private static void OnlyTokenLinesChange(string baseline, string changed, string defaultToken, string overrideToken)
    {
        Assert.Contains(defaultToken, baseline, StringComparison.Ordinal);
        Assert.DoesNotContain(defaultToken, changed, StringComparison.Ordinal);

        var before = baseline.Split('\n');
        var after = changed.Split('\n');
        Assert.Equal(before.Length, after.Length);
        var differing = 0;
        for (var i = 0; i < before.Length; i++)
        {
            if (before[i] == after[i]) continue;
            differing++;
            Assert.Contains(defaultToken, before[i], StringComparison.Ordinal);
            Assert.Equal(before[i].Replace(defaultToken, overrideToken, StringComparison.Ordinal), after[i]);
        }

        Assert.True(differing > 0, "an override that changes no line is a key nothing reads");
        Assert.Equal(
            before.Count(l => l.Contains(defaultToken, StringComparison.Ordinal)), differing);
    }

    [Fact(DisplayName = "the Endpoints fixture emits cleanly and carries every default token the table binds")]
    public void The_endpoints_fixture_is_non_vacuous()
    {
        var run = Endpoints();
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        foreach (var token in new[]
                 {
                     "global::Neemle.ApiLite.ApiHelpers.Unauthorized()", "global::Neemle.ApiLite.ApiHelpers.Forbidden()",
                     "global::Neemle.ApiLite.ApiHelpers.ToResult(", "global::Neemle.ApiLite.ITenantAccess>", "global::Neemle.ApiLite.IAdmissionStage>",
                     "global::Neemle.ApiLite.RequestFacts.Of(ctx).TenantId!.Value",
                     "global::Neemle.ApiLite.RequestFacts.Of(ctx).ScopeId!.Value",
                     "using var __actor = global::SampleOrm.DbActor.EnterUser(",
                     "catch (global::Npgsql.PostgresException __pg) when (__pg.SqlState == \"23505\")",
                 })
            Assert.Contains(token, run.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "by default the Endpoints output opens no actor scope and catches nothing, and every option set to its default or left blank changes no byte of it")]
    public void Explicit_defaults_and_blank_options_do_not_change_the_endpoints_output()
    {
        var baseline = Endpoints(pinHooks: false).Text;
        Assert.DoesNotContain("__actor", baseline, StringComparison.Ordinal);
        Assert.DoesNotContain("catch (", baseline, StringComparison.Ordinal);
        Assert.Equal(baseline, Endpoints(Defaults.ToDictionary(d => OptionPrefix + d.Key, d => d.Today), pinHooks: false).Text);
        Assert.Equal(baseline, Endpoints(Defaults.ToDictionary(d => OptionPrefix + d.Key, _ => ""), pinHooks: false).Text);
    }

    public static TheoryData<string, string, string> EndpointKeys => new()
    {
        { "ApiHelpers", "Neemle.ApiLite.ApiHelpers", "Alt.Helpers" },
        { "TenantAccess", "Neemle.ApiLite.ITenantAccess", "Alt.Access" },
        { "AdmissionStage", "Neemle.ApiLite.IAdmissionStage", "Alt.Stage" },
        { "RequestFacts", "Neemle.ApiLite.RequestFacts", "Alt.Facts" },
        { "ActorEnter", "SampleOrm.DbActor.EnterUser", "Alt.Actor.Enter" },
    };

    [Theory(DisplayName = "an override of an Endpoints key changes only the lines that carried the default, and each becomes the override")]
    [MemberData(nameof(EndpointKeys))]
    public void An_endpoints_override_changes_only_the_lines_that_carried_the_default(
        string key, string defaultName, string replacement)
    {
        var baseline = Endpoints().Text;
        var overridden = key == "ActorEnter" ? "global::" + replacement : replacement;
        var changed = Endpoints(Set((key, overridden))).Text;
        OnlyTokenLinesChange(baseline, changed, "global::" + defaultName, key == "ActorEnter" ? overridden : "global::" + replacement);
    }

    [Fact(DisplayName = "the unique-violation catch is a configuration point: a replacement edits one line, 'none' removes the catch and the try")]
    public void The_unique_violation_catch_is_replaced_or_removed_and_the_output_stays_valid_syntax()
    {
        var baseline = Endpoints().Text;
        const string defaultCatch = "catch (global::Npgsql.PostgresException __pg) when (__pg.SqlState == \"23505\")";
        const string other = "catch (global::Alt.DbException __e) when (__e.Code == \"dup\")";

        OnlyTokenLinesChange(baseline, Endpoints(Set(("UniqueViolationCatch", other))).Text, defaultCatch, other);

        var removed = Endpoints(Set(("UniqueViolationCatch", "none"))).Text;
        Assert.DoesNotContain("catch (global::Npgsql", removed, StringComparison.Ordinal);
        Assert.DoesNotContain("23505", removed, StringComparison.Ordinal);
        Assert.DoesNotContain("a record with these values already exists", removed, StringComparison.Ordinal);
        Assert.DoesNotContain(CSharpSyntaxTree.ParseText(removed).GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);

        var left = baseline.Split('\n').GroupBy(l => l).ToDictionary(g => g.Key, g => g.Count());
        foreach (var line in removed.Split('\n'))
        {
            Assert.True(left.TryGetValue(line, out var n) && n > 0, "the output without the catch gained a line the default did not have: " + line);
            left[line] = n - 1;
        }
        var dropped = left.SelectMany(kv => Enumerable.Repeat(kv.Key, kv.Value)).ToList();
        Assert.All(dropped.Where(l => l.Trim() is not ("{" or "}" or "")), l =>
            Assert.True(
                l.Trim() == "try" || l.Contains("unique", StringComparison.OrdinalIgnoreCase)
                || l.Contains("unique_violation", StringComparison.Ordinal) || l.Contains(". Any other DB error keeps its normal (500) handling.", StringComparison.Ordinal)
                || l.Contains("catch (global::Npgsql", StringComparison.Ordinal)
                || l.Contains("already exists", StringComparison.Ordinal),
                "a line other than the try and the catch block disappeared: " + l));
    }

    [Fact(DisplayName = "'none' for the actor call removes exactly the lines that carried it from the Endpoints output")]
    public void The_actor_call_can_be_switched_off()
    {
        var baseline = Endpoints().Text;
        var removed = Endpoints(Set(("ActorEnter", "none"))).Text;
        var carried = baseline.Split('\n').Count(l => l.Contains("global::SampleOrm.DbActor.EnterUser", StringComparison.Ordinal));
        Assert.True(carried > 0);
        Assert.DoesNotContain("DbActor", removed, StringComparison.Ordinal);
        Assert.Equal(baseline.Split('\n').Length - carried, removed.Split('\n').Length);
        Assert.Equal(
            baseline.Split('\n').Where(l => !l.Contains("DbActor", StringComparison.Ordinal)),
            removed.Split('\n'));
    }

    [Fact(DisplayName = "the Outcome key decides which return type is the second shape: the default one converts through ToResult, an override moves the conversion")]
    public void The_outcome_key_selects_the_return_type_that_converts_through_ToResult()
    {
        var byDefault = Endpoints().Text;
        Assert.Equal(1, Count(byDefault, "var __o = await __c.Scope("));
        Assert.Equal(1, Count(byDefault, ".ToResult(__o, "));
        Assert.Equal(0, Count(byDefault, ".ToResult(await __c.Tenant("));
        Assert.Contains("var __r = await __c.Tenant(", byDefault, StringComparison.Ordinal);

        var moved = Endpoints(Set(("Outcome", "Alt.Outcome<T>"))).Text;
        Assert.Equal(0, Count(moved, ".ToResult(await __c.Scope("));
        Assert.Equal(1, Count(moved, ".ToResult(await __c.Tenant("));
        Assert.Contains("var __r = await __c.Scope(", moved, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "with ApiLiteJson=stj, APILITE005 names the action whose return type the Outcome key selects; on the json.lite path a missing context is no refusal at all; APILITE002 still refuses both tenant tokens")]
    public void The_outcome_and_tenant_token_refusals_survive_the_binding()
    {
        var noContext = EndpointsSource.Replace(
            "public partial class Ctx : System.Text.Json.Serialization.JsonSerializerContext { }", "", StringComparison.Ordinal);
        Assert.NotEqual(EndpointsSource, noContext);

        var jsonLite = Generate(noContext, new ApiGenerator(), "ApiLite.Endpoints.g.cs").Diagnostics
            .Where(d => d.Id is "APILITE005" or "APILITE001").ToArray();
        Assert.Empty(jsonLite);

        var shipped = Generate(noContext, new ApiGenerator(), "ApiLite.Endpoints.g.cs", Set(("Json", "stj"))).Diagnostics
            .Where(d => d.Id == "APILITE005").ToArray();
        Assert.Single(shipped);
        Assert.Contains("Action 'Scope'", shipped[0].GetMessage(), StringComparison.Ordinal);

        var bound = Generate(noContext, new ApiGenerator(), "ApiLite.Endpoints.g.cs", Set(("Outcome", "Alt.Outcome<T>"), ("Json", "stj")))
            .Diagnostics.Where(d => d.Id == "APILITE005").ToArray();
        Assert.Single(bound);
        Assert.Contains("Action 'Tenant'", bound[0].GetMessage(), StringComparison.Ordinal);

        var both = EndpointsSource.Replace(
            "[Get(\"w/{tenantId}\")]", "[Get(\"x/{tenantId}/{scopeId}\")]", StringComparison.Ordinal);
        var refused = Generate(both, new ApiGenerator(), "ApiLite.Endpoints.g.cs").Diagnostics
            .Where(d => d.Id == "APILITE002").ToArray();
        Assert.Single(refused);
        Assert.Contains("x/{tenantId}/{scopeId}", refused[0].GetMessage(), StringComparison.Ordinal);
    }

    private static int Count(string text, string needle) =>
        text.Split(needle, StringSplitOptions.None).Length - 1;

    private static readonly string McpSource = Fixture("Mcp");

    private static Emitted Mcp(
        Dictionary<string, string>? options = null, string required = "", string argsMembers = "", bool pinHooks = true) =>
        Generate(
            McpSource.Replace("{REQUIRED}", required, StringComparison.Ordinal)
                .Replace("public static class Args { }", "public static class Args { " + argsMembers + " }", StringComparison.Ordinal),
            new McpToolGenerator(), "ApiLite.McpTools.g.cs", WithHooks(options, pinHooks));

    private static string ArgsStubFor(string generated) =>
        string.Concat(System.Text.RegularExpressions.Regex.Matches(generated, @"global::Neemle.ApiLite\.McpArgs\.(\w+)")
            .Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal)
            .Select(name => $"public static object? {name}(params object?[] a) => null; "));

    [Fact(DisplayName = "the MCP fixture emits cleanly and carries every default token the table binds")]
    public void The_mcp_fixture_is_non_vacuous()
    {
        var run = Mcp();
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        foreach (var token in new[]
                 {
                     "global::Neemle.ApiLite.McpWire.ToolError(", "global::Neemle.ApiLite.McpArgs.", "global::Neemle.ApiLite.OutcomeErrorKind.",
                     "global::Neemle.ApiLite.McpToolSpec[]", "global::Neemle.ApiLite.McpToolArgumentSpec[]",
                     "using var __actor = global::SampleOrm.DbActor.EnterUser(__uid);",
                 })
            Assert.Contains(token, run.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "every option set to its default changes no byte of the MCP output")]
    public void Explicit_defaults_do_not_change_the_mcp_output() =>
        Assert.Equal(Mcp(pinHooks: false).Text, Mcp(Defaults.ToDictionary(d => OptionPrefix + d.Key, d => d.Today), pinHooks: false).Text);

    public static TheoryData<string, string, string> McpKeys => new()
    {
        { "McpWire", "Neemle.ApiLite.McpWire", "Alt.Wire" },
        { "McpArgs", "Neemle.ApiLite.McpArgs", "Alt.Args" },
        { "OutcomeErrorKind", "Neemle.ApiLite.OutcomeErrorKind", "Alt.Kind" },
        { "McpToolSpec", "Neemle.ApiLite.McpToolSpec", "Alt.Spec" },
        { "McpToolArgumentSpec", "Neemle.ApiLite.McpToolArgumentSpec", "Alt.ArgSpec" },
        { "ActorEnter", "SampleOrm.DbActor.EnterUser", "Alt.Actor.Enter" },
    };

    [Theory(DisplayName = "an override of an MCP key changes only the lines that carried the default, and each becomes the override")]
    [MemberData(nameof(McpKeys))]
    public void An_mcp_override_changes_only_the_lines_that_carried_the_default(
        string key, string defaultName, string replacement)
    {
        var baseline = Mcp();
        var overridden = key == "ActorEnter" ? "global::" + replacement : replacement;
        var run = Mcp(Set((key, overridden)), "", key == "McpArgs" ? ArgsStubFor(baseline.Text) : "");
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        OnlyTokenLinesChange(baseline.Text, run.Text, "global::" + defaultName, "global::" + replacement);
    }

    [Fact(DisplayName = "'none' for the actor call removes exactly the lines that carried it from the MCP output")]
    public void The_mcp_actor_call_can_be_switched_off()
    {
        var baseline = Mcp().Text;
        var removed = Mcp(Set(("ActorEnter", "none"))).Text;
        Assert.Contains("DbActor", baseline, StringComparison.Ordinal);
        Assert.DoesNotContain("DbActor", removed, StringComparison.Ordinal);
        Assert.Equal(
            baseline.Split('\n').Where(l => !l.Contains("DbActor", StringComparison.Ordinal)),
            removed.Split('\n'));
    }

    [Fact(DisplayName = "the validation type named in a refusal sentence is the bound one")]
    public void The_validation_key_names_the_type_in_the_refusal_prose()
    {
        const string empty = ", Required = [\" \"]";
        var byDefault = Mcp(null, empty).Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.Contains(byDefault, d => d.GetMessage().Contains("Neemle.ApiLite.McpArgumentValidation refuses the absence", StringComparison.Ordinal));

        var bound = Mcp(Set(("McpArgumentValidation", "Alt.Validation")), empty).Diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.Contains(bound, d => d.GetMessage().Contains("Alt.Validation refuses the absence", StringComparison.Ordinal));
        Assert.DoesNotContain(bound, d => d.GetMessage().Contains("Neemle.ApiLite.McpArgumentValidation", StringComparison.Ordinal));
    }

    private static readonly string ProbeSource = Fixture("Probe");

    private static (CSharpCompilation Compilation, INamedTypeSymbol Probe) Probe()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Probe_" + Guid.NewGuid().ToString("N"), ProbeSource, GeneratorCompileHarness.ShippedReferences(), uniqueName: false);
        return (compilation, compilation.GetTypeByMetadataName("Probe.P")!);
    }

    private static ITypeSymbol ParameterType(INamedTypeSymbol probe, string name) =>
        probe.GetMembers("Args").OfType<IMethodSymbol>().Single().Parameters.Single(p => p.Name == name).Type;

    [Fact(DisplayName = "the Clearable and StrictNumeric keys decide which parameter types bind as one MCP argument")]
    public void The_clearable_and_strict_numeric_keys_decide_the_binding()
    {
        var (_, probe) = Probe();
        var shipped = new McpToolGenerator(ApiLiteBindings.Default);
        Assert.True(shipped.BindsOneArgument(ParameterType(probe, "clearable")));
        Assert.True(shipped.BindsOneArgument(ParameterType(probe, "numeric")));
        Assert.False(shipped.BindsOneArgument(ParameterType(probe, "altClearable")));
        Assert.False(shipped.BindsOneArgument(ParameterType(probe, "altNumeric")));

        var bound = new McpToolGenerator(ApiLiteBindings.Default with
        {
            Clearable = "Alt.Clearable<T>",
            StrictNumeric = "Alt.StrictNumeric<T>",
        });
        Assert.True(bound.BindsOneArgument(ParameterType(probe, "altClearable")));
        Assert.True(bound.BindsOneArgument(ParameterType(probe, "altNumeric")));
        Assert.False(bound.BindsOneArgument(ParameterType(probe, "clearable")));
        Assert.False(bound.BindsOneArgument(ParameterType(probe, "numeric")));
    }

    [Fact(DisplayName = "the Outcome key decides which generic is the MCP action's second return shape, in both generators")]
    public void The_outcome_key_decides_the_return_shape()
    {
        var (_, probe) = Probe();
        var shipped = probe.GetMembers("Shipped").OfType<IMethodSymbol>().Single().ReturnType;
        var bound = probe.GetMembers("Bound").OfType<IMethodSymbol>().Single().ReturnType;
        var alt = new McpToolGenerator(ApiLiteBindings.Default with { Outcome = "Alt.Outcome<T>" });

        Assert.Equal("Probe.R", new McpToolGenerator(ApiLiteBindings.Default).OutcomeOk(shipped)?.ToDisplayString());
        Assert.Null(new McpToolGenerator(ApiLiteBindings.Default).OutcomeOk(bound));
        Assert.Equal("Probe.R", alt.OutcomeOk(bound)?.ToDisplayString());
        Assert.Null(alt.OutcomeOk(shipped));

        Assert.Equal("Neemle.ApiLite.Outcome<T>", ApiGenerator.OutcomeCarrier(shipped));
        Assert.Equal("Alt.Outcome<T>", ApiGenerator.OutcomeCarrier(bound));
    }

    [Fact(DisplayName = "the ResolvableKinds key decides which type's constants are the covered kinds")]
    public void The_scope_of_kinds_key_decides_the_covered_kinds()
    {
        var (compilation, _) = Probe();
        Assert.Empty(McpToolGenerator.CoveredKinds(compilation, ApiLiteBindings.Default with { ResolvableKinds = "Alt.Missing" }));
        Assert.Equal(
            ["one"],
            McpToolGenerator.CoveredKinds(compilation, ApiLiteBindings.Default with { ResolvableKinds = "Alt.Kinds" }).ToArray());
        Assert.NotEmpty(McpToolGenerator.CoveredKinds(compilation, ApiLiteBindings.Default));
    }
}
