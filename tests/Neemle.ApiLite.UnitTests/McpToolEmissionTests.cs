using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.McpToolFixture;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): what the wrapper of an accepted [McpTool] declaration is written with, one feature
// to a test: an echoing mask, the masks a refusal passes through, a denial that is recorded, the stamp and the audit
// of a write, an actor, a group of spellings, an alias that publishes its own sentence, a refusal in the tool's own
// words, and the binder each parameter type is read through. The text is the generated wrapper, read as written; the
// refusals the same declarations have when one thing is wrong are in McpToolRefusalMatrixTests.
[Trait("Layer", "Unit")]
public sealed class McpToolEmissionTests
{
    private const string Denial = "[McpDenialRows(\"thing\")] ";

    private const string DenialMember = "public void AuditDenial(object token, Guid tenantId, string entity) { }";

    private static string Generated(string source, params (string Key, string Value)[] properties)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "McpEmission", source, GeneratorCompileHarness.FrameworkReferences());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var run = GeneratorCompileHarness.Run(
            compilation, new BuildProperties(properties.ToDictionary(p => "build_property." + p.Key, p => p.Value)),
            new McpToolGenerator());
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        Assert.Empty(run.Diagnostics.Where(d => d.Id.StartsWith("APILITE", StringComparison.Ordinal)));
        return GeneratorCompileHarness.Flat(run.Text("ApiLite.McpTools.g.cs"));
    }

    [Fact(DisplayName = "a mask that echoes an argument writes it through the one runtime helper, among its text")]
    public void An_echoing_mask_is_written_through_the_helper()
    {
        var text = Generated(NoModel(Source(Named(("Mask", "\"No {title} here\"")), "Guid? id, string? title")));

        Assert.Contains("global::Neemle.ApiLite.McpArgs.Echo(__k1)", text);
        Assert.Contains("\"No \" + global::Neemle.ApiLite.McpArgs.Echo(__k1) + \" here\"", text);
    }

    private const string Refusing = "{ return Neemle.ApiLite.Outcome<Thing>.NotFound(\"why\"); }";

    [Fact(DisplayName = "a refusal the tool publishes, and the one its entry depth answers with, pass through the "
                        + "mask as the action wrote them")]
    public void Published_and_entry_refusals_pass_through()
    {
        var text = Generated(NoModel(Source(
            Named(("EntryMask", "\"Entry denied\""), ("PublishedRefusals", "new[] { \"why\" }")), "Guid id",
            body: Refusing, asynchronous: "async ")));

        Assert.Contains("__e.Message is \"Entry denied\" or \"why\"", text);
        Assert.Contains("BuildToolErrorEnvelope(__e.Kind, __e.Message)", text);
    }

    [Fact(DisplayName = "a denied caller is recorded with the entity, operation, tenant and declared facts")]
    public void A_denial_is_recorded()
    {
        var text = Generated(NoModel(Source(
            Named(
                ("AuditDenial", "\"thing read\""), ("DenialTenant", "\"id\""),
                ("DenialFacts", "new[] { \"key = title\" }")),
            "Guid id, string? title", host: Denial + DenialMember)));

        Assert.Contains("AuditDenial(__pat, __uid, __b0, \"thing\", \"read\", [(\"key\", __k1)])", text);
        Assert.Contains("__outcome.Error is { Kind: global::Neemle.ApiLite.OutcomeErrorKind.Forbidden }", text);
    }

    [Fact(DisplayName = "a denial with no fact is recorded with an empty collection")]
    public void A_denial_with_no_fact_has_none()
    {
        var text = Generated(NoModel(Source(
            Named(("AuditDenial", "\"thing read\""), ("DenialTenant", "\"id\"")), "Guid id",
            host: Denial + DenialMember)));

        Assert.Contains("AuditDenial(__pat, __uid, __b0, \"thing\", \"read\", [])", text);
    }

    [Fact(DisplayName = "a write stamps the request log and then records its audit row, both from the OK value")]
    public void A_write_stamps_then_audits()
    {
        var text = Generated(NoModel(Source(Named(("StampFrom", "\".\""), ("Audit", "\"thing read\"")), "Guid id")));

        Assert.Contains("Stamp(__v.TenantId, __v.ScopeId)", text);
        Assert.Contains("await Audit(__pat, __v.TenantId, __v.ScopeId, \"thing\", __v.Id, \"read\")", text);
    }

    [Fact(DisplayName = "an actor the build names is entered before the arguments are read")]
    public void An_actor_is_entered()
    {
        var text = Generated(
            NoModel(Source(Named(), "Guid id")), ("ApiLiteActorEnter", "global::Fixture.Actor.EnterUser"));

        Assert.Contains("using var __actor = global::Fixture.Actor.EnterUser(__uid)", text);
    }

    [Fact(DisplayName = "a group of spellings is published with the first of them as its anchor")]
    public void A_group_is_anchored()
    {
        var text = Generated(NoModel(Source(
            Named(
                ("Arguments", "new[] { \"title = title | label\" }"),
                ("RequiredGroups", "new[] { \"title | label\" }")),
            "Guid id, string? title")));

        Assert.Contains("GroupRequired: true", text);
    }

    [Fact(DisplayName = "an alias publishes its own sentence and the parameter's [ApiParam] the other spelling's")]
    public void An_alias_publishes_its_own_sentence()
    {
        var text = Generated(NoModel(Source(
            Named(
                ("Arguments", "new[] { \"title = title | label\" }"),
                ("AliasHints", "new[] { \"label = the old name\" }")),
            "Guid id, [ApiParam(\"the title\")] string? title")));

        Assert.Contains("\"the title\"", text);
        Assert.Contains("\"the old name\"", text);
    }

    [Fact(DisplayName = "an unreadable id is refused in the tool's own words, in the text and in the envelope")]
    public void A_malformed_literal_is_the_refusal()
    {
        var text = Generated(NoModel(Source(Named(("Malformed", "new[] { \"id = That id is not a UUID\" }")), "Guid id")));

        Assert.Equal(2, text.Split("\"That id is not a UUID\"").Length - 1);
    }

    [Fact(DisplayName = "each parameter type is read through the one runtime helper that reads it")]
    public void Each_type_has_its_helper()
    {
        var text = Generated(NoModel(Source(
            Named(),
            "int? n, double? d, bool? b, System.Collections.Generic.IReadOnlyList<string>? tags, "
            + "System.Collections.Generic.List<Guid>? ids, DateTime? when, string name, int count")));

        foreach (var helper in new[]
                 { "IntN(", "DblN(", "BoolN(", "TryStrSet(", "TryGuidSetIgnoringUnreadable(", "TryDate(" })
            Assert.Contains("global::Neemle.ApiLite.McpArgs." + helper, text);
    }

    [Theory(DisplayName = "a published refusal is accepted when the body can answer with it, or cannot be read")]
    [InlineData("{ return Neemle.ApiLite.Outcome<Thing>.NotFound(\"gone\"); }", "gone")]
    [InlineData("{ return (Neemle.ApiLite.Outcome<Thing>.NotFound(\"gone\")); }", "gone")]
    [InlineData("{ return id == default ? Neemle.ApiLite.Outcome<Thing>.NotFound(\"a\") : "
        + "Neemle.ApiLite.Outcome<Thing>.Forbidden(\"b\"); }", "b")]
    [InlineData("{ return Neemle.ApiLite.Outcome<Thing>.NotFound(Why()); } private static string Why() => \"gone\";",
        "gone")]
    [InlineData(
        "{ return Neemle.ApiLite.Outcome<Thing>.NotFound(id == default ? \"gone\" : (\"other\")); }", "other")]
    [InlineData("{ return Neemle.ApiLite.Outcome<Thing>.NotFound(await Task.FromResult(\"x\")); }", "anything")]
    [InlineData(
        "{ return await Task.FromResult(Neemle.ApiLite.Outcome<Thing>.NotFound(\"gone\")); }", "anything")]
    [InlineData("{ return Neemle.ApiLite.Outcome<Thing>.Fail(\"gone\"); }", "anything")]
    [InlineData(
        "{ Func<int> f = () => { return 1; }; return Neemle.ApiLite.Outcome<Thing>.NotFound(\"gone\"); }", "gone")]
    public void A_published_refusal_the_body_can_answer_with_is_accepted(string body, string published)
    {
        Generated(NoModel(Source(
            Named(("PublishedRefusals", $"new[] {{ \"{published}\" }}")), "Guid id", body: body,
            asynchronous: "async ")));
    }

    [Theory(DisplayName = "a published refusal the body cannot answer with is refused, whatever else it answers with")]
    [InlineData("{ return Neemle.ApiLite.Outcome<Thing>.NotFound(\"gone\"); }")]
    [InlineData("{ return Neemle.ApiLite.Outcome<Thing>.Ok(default!); }")]
    [InlineData("{ return id == default ? Neemle.ApiLite.Outcome<Thing>.NotFound(\"a\") : "
        + "Neemle.ApiLite.Outcome<Thing>.Forbidden(\"b\"); }")]
    public void A_published_refusal_the_body_cannot_answer_with_is_refused(string body)
    {
        var reported = Assert.Single(Run(NoModel(Source(
            Named(("PublishedRefusals", "new[] { \"unreachable\" }")), "Guid id", body: body, asynchronous: "async "))));

        Assert.Equal("APILITE007", reported.Id);
        Assert.Contains("which this action cannot answer with", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a body shape with a rule is checked by its generated validator before the action is called")]
    public void A_body_with_rules_is_validated()
    {
        var text = Generated(NoModel(Source(Named(), "Guid id, Checked body")));

        Assert.Contains("global::Neemle.ApiLite.Validation.GeneratedValidation.Validate(__body", text);
        Assert.Contains("__verr", text);
        Assert.Contains("#pragma warning disable CS0436", text);
        Assert.Contains("#pragma warning restore CS0436", text);
    }

    [Fact(DisplayName = "a catalogue written with array expressions of either spelling is read as a collection")]
    public void An_array_catalogue_is_read()
    {
        const string Tools = """
            private sealed record Arg(string Name, string Type, bool Required, string? Hint = null);
            private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
            {
                ("one.tool", "d", new[] { new Arg("id", "string", true) }),
                ("two.tool", "d", new Arg[] { new Arg("id", "string", true) }),
            };
            """;

        Generated(NoModel(Source(Named(), "Guid id", tools: Tools)));
    }
}
