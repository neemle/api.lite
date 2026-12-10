using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.McpToolFixture;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): the [McpTool] declarations whose reading takes a branch the other McpTool fixtures
// do not: a System.Text.Json context that registers something else, that is written with a lookalike attribute, or
// that names the type's property; an enveloped answer written through that context; a strict numeric of either
// kind; a denial row declared with a null entity; a dotted slot nothing reads; the return types that are not a Task
// of an Outcome. A refusal row names the sentence, an emission row reads the generated wrapper.
[Trait("Layer", "Unit")]
public sealed class McpToolDeclarationArmTests
{
    private const string Stj = "stj";
    private const string Registered = "[System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]";
    private const string Lookalike =
        "namespace System.Text.Json.Serialization { public sealed class JsonSerializableAttribute : Attribute { } }\n";

    private static string Generated(string source, params (string Key, string Value)[] properties)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "McpDeclarationArms", source, GeneratorCompileHarness.FrameworkReferences());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var run = GeneratorCompileHarness.Run(
            compilation, new BuildProperties(properties.ToDictionary(p => "build_property." + p.Key, p => p.Value)),
            new McpToolGenerator());
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        Assert.Empty(run.Diagnostics.Where(d => d.Id.StartsWith("APILITE", StringComparison.Ordinal)));
        return GeneratorCompileHarness.Flat(run.Text("ApiLite.McpTools.g.cs"));
    }

    private static void Refused(string source, string sentence, params (string Key, string Value)[] properties)
    {
        var reported = Assert.Single(Run(source, properties));
        Assert.Equal("APILITE007", reported.Id);
        Assert.Contains(sentence, reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a context that registers an array or another type is no context for the type")]
    public void A_context_registering_something_else_is_refused()
    {
        var source = NoModel(Source(Named())).Replace(
            Registered,
            "[System.Obsolete][System.Text.Json.Serialization.JsonSerializable(typeof(Thing[]))]"
            + "[System.Text.Json.Serialization.JsonSerializable(typeof(Payload))]",
            StringComparison.Ordinal);

        Refused(source, "does not register MatrixFixture.Thing", ("ApiLiteJson", Stj));
    }

    [Fact(DisplayName = "a registration attribute that carries no type is no registration")]
    public void A_registration_without_a_type_is_refused()
    {
        var source = NoModel(Source(Named()))
            .Replace("namespace Neemle.JsonLite", Lookalike + "namespace Neemle.JsonLite", StringComparison.Ordinal)
            .Replace(
            Registered, "[System.Text.Json.Serialization.JsonSerializable]", StringComparison.Ordinal);

        Refused(source, "does not register MatrixFixture.Thing", ("ApiLiteJson", Stj));
    }

    [Fact(DisplayName = "an enveloped answer is written through the context's property for it, by the name it gives")]
    public void An_enveloped_answer_uses_the_named_property_of_the_context()
    {
        const string Envelope = """
            [McpEnvelope] public sealed record EnvBody(string Name);
            public static class EnvView { public static string Render(EnvBody value) => ""; }
            [System.Text.Json.Serialization.JsonSerializable(typeof(EnvBody), TypeInfoPropertyName = "EnvInfo")]
            public sealed class EnvJson { }
            """;

        var text = Generated(
            NoModel(Source(
                Named(("View", "typeof(EnvView)"), ("Serialized", "typeof(EnvJson)")), "Guid id",
                "Neemle.ApiLite.Outcome<EnvBody>", second: Envelope)),
            ("ApiLiteJson", Stj));

        Assert.Contains("EnvJson.Default.EnvInfo", text, StringComparison.Ordinal);
    }

    private const string StrictReaders = """
        public static bool TryStrictNumericDouble(object a, string name, out double? value, out string error)
        { value = null; error = ""; return true; }
        public static bool TryStrictNumericInteger(object a, string name, out int? value, out string error)
        { value = null; error = ""; return true; }
        public static string Echo(
        """;

    private static string WithStrict(string parameters) =>
        NoModel(Source(
                Named(), parameters,
                args: ArgsBlock.Replace("public static string Echo(", StrictReaders, StringComparison.Ordinal)))
            .Replace(
                "public enum OutcomeErrorKind",
                "public readonly struct StrictNumeric<T> { }\n public enum OutcomeErrorKind",
                StringComparison.Ordinal);

    [Fact(DisplayName = "a strict numeric of either kind has its reader, and a bound with none is refused")]
    public void Strict_numerics_are_read_by_kind()
    {
        var text = Generated(WithStrict(
            "Guid id, Neemle.ApiLite.StrictNumeric<double> ratio, Neemle.ApiLite.StrictNumeric<int> count"));
        Assert.Contains("TryStrictNumericDouble", text, StringComparison.Ordinal);
        Assert.Contains("TryStrictNumericInteger", text, StringComparison.Ordinal);
        Assert.Contains("\"number\"", text, StringComparison.Ordinal);

        Refused(WithStrict("Guid id, Neemle.ApiLite.StrictNumeric<long> big"), "has no strict numeric reader");
    }

    [Fact(DisplayName = "a denial row declared with a null entity beside a real one still answers for the real one")]
    public void A_null_denial_entity_is_skipped()
    {
        var text = Generated(NoModel(Source(
            Named(("AuditDenial", "\"thing read\""), ("DenialTenant", "\"id\"")), "Guid id",
            host: "[McpDenialRows(null, \"thing\")] public void AuditDenial(object token, Guid tenantId, "
                + "string entity) { }")));

        Assert.Contains("AuditDenial(__pat, __uid, __b0, \"thing\", \"read\", [])", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an alias under a dotted slot of a parameter that is no shape is read as that parameter's")]
    public void A_dotted_alias_slot_names_its_parameter()
    {
        Assert.Empty(Run(NoModel(Source(Named(("Arguments", "new[] { \"id.sub = other\" }")), "Guid id"))));
    }

    [Theory(DisplayName = "an action whose return type is no Task of an Outcome is refused, whatever it is instead")]
    [InlineData("string[]")]
    [InlineData("System.Collections.Generic.Dictionary<string, int>")]
    [InlineData("Task<int[]>")]
    [InlineData("Task<System.Collections.Generic.Dictionary<string, int>>")]
    public void A_return_type_that_is_no_outcome_is_refused(string returnType)
    {
        Refused(NoModel(Source(Named(), "Guid id", returnType: returnType)), "does not return Task<Outcome<T>>");
    }
}
