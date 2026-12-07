using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.McpToolFixture;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): every way an [McpTool] declaration is refused with APILITE007, one declaration to a
// row. A row changes ONE thing in a declaration that is otherwise accepted (the default row compiles clean and is
// asserted to), and names the sentence of the refusal it expects, so a refusal that fires on the wrong declaration, or
// not at all, or with another wording, fails its row. The declaration is written against stubs of the runtime types the
// generator reads by name, as the other MCP fixtures are, so the row is the whole input.
[Trait("Layer", "Unit")]
public sealed class McpToolRefusalMatrixTests
{
    private static void Refused(string source, string sentence)
    {
        var reported = Assert.Single(Run(source));
        Assert.Equal("APILITE007", reported.Id);
        Assert.Contains(sentence, reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the declaration every row changes one thing of is accepted whole")]
    public void The_baseline_is_accepted()
    {
        Assert.Empty(Run(Source(Named())));
    }

    private const string Denial = "[McpDenialRows(\"thing\")] ";

    public static TheoryData<string, string, string> Named_rows => new()
    {
        { "no Mask", "Mask = \"\"", "no Mask literal" },
        { "Mask opening a placeholder it never closes", "Mask = \"Thing {id\"", "the Mask cannot be read" },
        { "EntryMask with a placeholder", "EntryMask = \"entry {id}\"", "the EntryMask carries a placeholder" },
        { "EntryMask repeating the Mask", "EntryMask = \"Thing not found\"", "EntryMask repeats the Mask verbatim" },
        { "a published refusal with no wording", "PublishedRefusals = new[] { \"  \" }",
            "declares an entry with no wording" },
        { "a published refusal repeating the Mask", "PublishedRefusals = new[] { \"Thing not found\" }",
            "PublishedRefusals repeats the Mask verbatim" },
        { "a published refusal repeating the EntryMask",
            "EntryMask = \"Entry denied\", PublishedRefusals = new[] { \"Entry denied\" }",
            "PublishedRefusals repeats the EntryMask verbatim" },
        { "a published refusal with a placeholder", "PublishedRefusals = new[] { \"why {id}\" }",
            "which carries a placeholder" },
        { "a published refusal twice", "PublishedRefusals = new[] { \"why\", \"why\" }", "twice" },
        { "no View", "View = null", "no View type" },
        { "a Render the View lacks", "Render = \"Missing\"", "has no static Missing(...)" },
        { "a Structured the View lacks", "Structured = \"Missing\"", "has no static Missing(" },
        { "a StampFrom that does not resolve", "StampFrom = \"Missing\"", "does not resolve" },
        { "a StampFrom landing where no tenant is", "StampFrom = \"Owner\"", "which has no 'TenantId'" },
        { "an Audit with no action", "StampFrom = \".\", Audit = \"thing\"", "is not '<entityType> <action>'" },
        { "an Audit with no StampFrom", "Audit = \"thing read\"", "Audit is declared but StampFrom is not" },
        { "a Mask with a placeholder naming nothing", "Mask = \"Thing {} gone\"", "names no argument" },
        { "a Mask with a placeholder naming one spelling twice", "Mask = \"Thing {id|id} gone\"",
            "names 'id' twice" },
        { "an Arguments entry with no '='", "Arguments = new[] { \"id\" }",
            "is not '<parameter> = <alias> | <alias>'" },
        { "an Arguments entry naming no parameter", "Arguments = new[] { \"nope = x\" }",
            "names parameter 'nope', which the action does not declare" },
        { "an AliasHints entry with no '='", "AliasHints = new[] { \"id\" }",
            "is not '<argument> = <published hint>'" },
        { "an AliasHints entry naming no argument", "AliasHints = new[] { \" = hint\" }", "names no argument" },
        { "an AliasHints entry with no hint", "AliasHints = new[] { \"id = \" }", "declares an EMPTY hint" },
        { "an AliasHints entry twice",
            "Arguments = new[] { \"id = id | other\" }, AliasHints = new[] { \"other = a\", \"other = b\" }",
            "AliasHints declares 'other' twice" },
        { "an AliasHints entry for the only spelling", "AliasHints = new[] { \"id = hint\" }",
            "is the ONLY spelling" },
        { "an AliasHints entry for a spelling nothing binds", "AliasHints = new[] { \"nothing = hint\" }",
            "binds no argument from" },
        { "a Required entry with no name", "Required = new[] { \" \" }", "an entry with no argument name" },
        { "a Required entry twice", "Required = new[] { \"title\", \"title\" }", "twice" },
        { "a Required entry the binding already requires", "Required = new[] { \"id\" }",
            "already binds as required" },
        { "a Required entry nothing binds", "Required = new[] { \"nothing\" }", "binds no argument from" },
        { "a group of one spelling", "RequiredGroups = new[] { \"title\" }", "spelling(s)" },
        { "a group naming a spelling twice", "RequiredGroups = new[] { \"title | title\" }", "twice" },
        { "a spelling in two groups", "RequiredGroups = new[] { \"title | a\", \"a | b\" }",
            "in two different groups" },
        { "a spelling in a group and in Required",
            "Required = new[] { \"title\" }, RequiredGroups = new[] { \"title | a\" }",
            "BOTH Required and RequiredGroups" },
        { "a group naming a spelling nothing binds", "RequiredGroups = new[] { \"title | nothing\" }",
            "binds no argument from" },
        { "a group over two parameters", "RequiredGroups = new[] { \"title | id\" }", "DIFFERENT parameters" },
        { "a group leaving a spelling of its parameter out",
            "Arguments = new[] { \"title = title | alias | extra\" }, RequiredGroups = new[] { \"title | alias\" }",
            "is also read from 'extra'" },
        { "a Malformed entry with no '='", "Malformed = new[] { \"id\" }", "is not '<parameter> = <refusal literal>'" },
        { "a Malformed entry naming no parameter", "Malformed = new[] { \"nope = x\" }",
            "names parameter 'nope', which the action does not declare" },
        { "a Malformed entry with no literal", "Malformed = new[] { \"id = \" }", "declares an EMPTY refusal literal" },
        { "a Malformed entry with a placeholder", "Malformed = new[] { \"id = bad {id}\" }", "carries a placeholder" },
        { "a Malformed entry repeating the EntryMask",
            "EntryMask = \"Entry denied\", Malformed = new[] { \"id = Entry denied\" }",
            "repeats the EntryMask verbatim" },
        { "a Malformed entry repeating the Mask", "Malformed = new[] { \"id = Thing not found\" }",
            "repeats the Mask verbatim" },
        { "a Malformed entry repeating a published refusal",
            "PublishedRefusals = new[] { \"why\" }, Malformed = new[] { \"id = why\" }",
            "repeats a PublishedRefusals literal" },
        { "a Malformed entry no binding can return", "Malformed = new[] { \"title = bad\" }",
            "no binding in this wrapper can ever return" },
        { "a Structured that returns a value type", "Structured = \"Count\"", "a value type or void is neither" },
        { "an AuditDenial that is no entity and operation", "AuditDenial = \"thing\", DenialTenant = \"id\"",
            "is not '<entityType> <operation>'" },
        { "an AuditDenial the host cannot record", "AuditDenial = \"thing read\", DenialTenant = \"id\"",
            "declares no 'AuditDenial' member" },
        { "a DenialTenant with no AuditDenial", "DenialTenant = \"id\"", "declared without AuditDenial" },
        { "DenialFacts with no AuditDenial", "DenialFacts = new[] { \"k = title\" }", "declared without AuditDenial" },
    };

    [Theory(DisplayName = "a declaration with one thing wrong is refused with the sentence of that refusal")]
    [MemberData(nameof(Named_rows))]
    public void A_declaration_with_one_fault_is_refused(string label, string overrides, string sentence)
    {
        var named = Named(Parse(overrides));
        Refused(Source(named), sentence);
        Assert.NotEmpty(label);
    }

    private const string DenialMember = "public void AuditDenial(object token, Guid tenantId, string entity) { }";

    // (label, named arguments, parameters, return type, host members, expected id, expected sentence)
    public static TheoryData<string, string, string, string, string, string, string> Shaped_rows => new()
    {
        { "a caller that is both the user and the token", "", "[CurrentUser][CurrentPat] Guid both", "", "",
            "APILITE007", "carries BOTH [CurrentUser] and [CurrentPat]" },
        { "a caller that is no Guid", "", "[CurrentUser] string who", "", "", "APILITE007",
            "MCP carries the caller as a Guid" },
        { "a token of the wrong type", "", "[CurrentPat] string pat", "", "", "APILITE007",
            "the wrapper holds the authenticated token as object" },
        { "a parameter nothing can bind", "", "System.Uri address", "", "", "APILITE007",
            "which is neither an argument this wrapper can bind" },
        { "a body shape with a member nothing can bind", "", "Thing thing", "", "", "APILITE007",
            "whose member 'Owner' is MatrixFixture.Owner" },
        { "a set parameter nothing can read", "", "System.Collections.Generic.List<int> numbers", "", "",
            "APILITE007", "parameter 'numbers' is System.Collections.Generic.List<int>:" },
        { "an answer that is no outcome", "", "Guid id", "string", "", "APILITE007",
            "the action does not return Task<Outcome<T>>" },
        { "an enveloped answer that also names a Structured", "Structured = \"Raw\"", "Guid id",
            "Neemle.ApiLite.Outcome<EmptyEnv>", "", "APILITE007",
            "declared [McpEnvelope] and this tool ALSO names a Structured method" },
        { "an enveloped answer with nothing to describe", "", "Guid id", "Neemle.ApiLite.Outcome<EmptyEnv>", "",
            "APILITE007", "none can be emitted" },
        { "a host that records no denial at all", "AuditDenial = \"thing read\", DenialTenant = \"id\"", "Guid id",
            "", "", "APILITE007", "declares no 'AuditDenial' member" },
        { "a host whose AuditDenial declares no row", "AuditDenial = \"thing read\", DenialTenant = \"id\"",
            "Guid id", "", DenialMember, "APILITE015", "carries no [McpDenialRows]" },
        { "a host whose AuditDenial declares another row", "AuditDenial = \"thing read\", DenialTenant = \"id\"",
            "Guid id", "", "[McpDenialRows(\"other\")] " + DenialMember, "APILITE015",
            "declares a denial-row shape for" },
        { "a denial with no tenant", "AuditDenial = \"thing read\"", "Guid id", "", Denial + DenialMember,
            "APILITE007", "AuditDenial is declared but DenialTenant is not" },
        { "a denial tenant nothing binds", "AuditDenial = \"thing read\", DenialTenant = \"nothing\"", "Guid id",
            "", Denial + DenialMember, "APILITE007", "names 'nothing', which this wrapper binds no argument from" },
        { "a denial tenant that is optional", "AuditDenial = \"thing read\", DenialTenant = \"title\"",
            "Guid id, string? title", "", Denial + DenialMember, "APILITE007", "as an OPTIONAL value" },
        { "a denial fact with no '='",
            "AuditDenial = \"thing read\", DenialTenant = \"id\", DenialFacts = new[] { \"x\" }",
            "Guid id, string? title", "", Denial + DenialMember, "APILITE007",
            "is not '<metadata key> = <parameter>'" },
        { "a denial fact with no key",
            "AuditDenial = \"thing read\", DenialTenant = \"id\", DenialFacts = new[] { \" = title\" }",
            "Guid id, string? title", "", Denial + DenialMember, "APILITE007", "declares an EMPTY metadata key" },
        { "a denial fact nothing binds",
            "AuditDenial = \"thing read\", DenialTenant = \"id\", DenialFacts = new[] { \"k = nothing\" }", "Guid id",
            "", Denial + DenialMember, "APILITE007", "takes 'k' from 'nothing'" },
        { "a denial fact read through a parser",
            "AuditDenial = \"thing read\", DenialTenant = \"id\", DenialFacts = new[] { \"k = id\" }", "Guid id", "",
            Denial + DenialMember, "APILITE007", "which this wrapper binds through GidN" },
        { "a mask echoing what nothing binds", "Mask = \"No {nothing}\"", "Guid? id", "", "", "APILITE007",
            "the Mask echoes 'nothing', which this wrapper binds no argument from" },
        { "a mask echoing what a parser reads", "Mask = \"No {id}\"", "Guid? id", "", "", "APILITE007",
            "which this wrapper binds through GidN" },
    };

    [Theory(DisplayName = "a declaration with one thing wrong in its parameters, answer or host is refused with the "
                          + "sentence of that refusal")]
    [MemberData(nameof(Shaped_rows))]
    public void A_shaped_declaration_is_refused(
        string label, string overrides, string parameters, string ret, string host, string id, string sentence)
    {
        var source = Source(
            Named(Parse(overrides)), parameters, ret.Length > 0 ? ret : "Neemle.ApiLite.Outcome<Thing>", host: host);
        var reported = Assert.Single(Run(source));
        Assert.Equal(id, reported.Id);
        Assert.Contains(sentence, reported.GetMessage(), StringComparison.Ordinal);
        Assert.NotEmpty(label);
    }

    [Theory(DisplayName = "a mask that echoes is refused where a required argument can fail to bind, with the advice "
                          + "that fits how it binds")]
    [InlineData("string title", "Drop the echo from the Mask: this argument binds through")]
    [InlineData("Guid id, string? title", "Declare a Malformed literal for this argument")]
    public void An_echoing_mask_is_refused_at_a_required_argument(string parameters, string advice)
    {
        Refused(Source(Named(("Mask", "\"No {title}\"")), parameters), advice);
    }

    [Fact(DisplayName = "an empty tool name is refused: it would be no dispatch key")]
    public void A_tool_with_no_name_is_refused()
    {
        Refused(Source(Named(), tool: ""), "the tool name is empty");
    }

    [Theory(DisplayName = "with ApiLiteJson=stj a tool names a context that registers its answer")]
    [InlineData("Serialized = null", "no Serialized context")]
    [InlineData("Serialized = typeof(Unregistered)", "does not register")]
    public void The_stj_path_needs_a_registering_context(string overrides, string sentence)
    {
        var reported = Assert.Single(Run(Source(Named(Parse(overrides))), ("ApiLiteJson", "stj")));

        Assert.Equal("APILITE007", reported.Id);
        Assert.Contains(sentence, reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "with ApiLiteJson=stj a Structured that returns a record is refused: no codec writes it")]
    public void The_stj_path_has_no_codec_for_a_typed_structured()
    {
        var reported = Assert.Single(Run(Source(Named(("Structured", "\"Typed\""))), ("ApiLiteJson", "stj")));

        Assert.Contains("with ApiLiteJson=stj there is no such codec", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "with the json.lite path a Structured that returns a record or a string is accepted")]
    public void A_structured_record_or_string_is_accepted()
    {
        Assert.Empty(Run(Source(Named(("Structured", "\"Typed\"")))));
        Assert.Empty(Run(Source(Named(("Structured", "\"Raw\"")))));
    }


    private static void Expect(
        string source, string id, string sentence, params (string Key, string Value)[] properties)
    {
        var reported = Assert.Single(Run(source, properties));
        Assert.Equal(id, reported.Id);
        Assert.Contains(sentence, reported.GetMessage(), StringComparison.Ordinal);
    }

    private const string ArgRecord =
        "private sealed record Arg(string Name, string Type, bool Required, string? Hint = null);\n";

    private const string Typed = "private static readonly (string Name, string Desc, Arg[] Args)[] Tools =\n";

    public static TheoryData<string, string, string> Catalogue_rows => new()
    {
        { "no initializer", ArgRecord + "private static readonly (string Name, string Desc, Arg[] Args)[] Tools;",
            "has no initializer readable in source" },
        { "an initializer that is no collection",
            ArgRecord + Typed + "Make();\nprivate static (string Name, string Desc, Arg[] Args)[] Make() => [];",
            "is not a readable collection" },
        { "an entry that is no triple", "private static readonly object[] Tools = { (\"a\", \"b\") };",
            "is not a 3-tuple" },
        { "a tool name that is no constant",
            ArgRecord + Typed + "{ (Name(), \"d\", []) };\nprivate static string Name() => \"x\";",
            "a tool name that is not a compile-time string" },
        { "a tool twice", ArgRecord + Typed + "{ (\"x\", \"d\", []), (\"x\", \"d\", []) };",
            "declares tool 'x' twice" },
        { "an argument list nothing reads",
            ArgRecord + Typed + "{ (\"x\", \"d\", Args()) };\nprivate static Arg[] Args() => [];",
            "has an argument list this generator cannot read" },
        { "an argument a block-bodied factory makes",
            ArgRecord + Typed + "{ (\"x\", \"d\", [Odd()]) };\n"
            + "private static Arg Odd() { return new Arg(\"a\", \"string\", true); }",
            "declares an argument this generator cannot read" },
        { "an argument with a name that is no constant",
            ArgRecord + Typed + "{ (\"x\", \"d\", [new Arg(Name(), \"string\", true)]) };\n"
            + "private static string Name() => \"a\";",
            "declares an argument this generator cannot read" },
        { "no entry at all", ArgRecord + Typed + "{ };", "is EMPTY" },
        { "an argument that is a name and no declaration",
            ArgRecord + Typed + "{ (\"x\", \"d\", [One]) };\n"
            + "private static readonly Arg One = new(\"a\", \"string\", true);",
            "declares an argument this generator cannot read" },
    };

    [Theory(DisplayName = "a hand-written catalogue the generator cannot read is APILITE009 with the reason it cannot")]
    [MemberData(nameof(Catalogue_rows))]
    public void An_unreadable_catalogue_is_refused(string label, string tools, string sentence)
    {
        Expect(Source(Named(), tools: tools), "APILITE009", sentence);
        Assert.NotEmpty(label);
    }

    private const string ReadEntry = ArgRecord + Typed
        + "{ (\"thing.read\", \"hand-written\", [new Arg(\"id\", \"string\", true)]) };";

    [Fact(DisplayName = "a tool carrying a Description and still entered by hand is declared twice")]
    public void A_tool_declared_twice_is_refused()
    {
        Expect(Source(Named(), tools: ReadEntry), "APILITE009", "is declared TWICE");
    }

    [Fact(DisplayName = "a tool with no Description and no hand-written entry is declared nowhere")]
    public void A_tool_declared_nowhere_is_refused()
    {
        Expect(Source(Named(("Description", null))), "APILITE009", "is declared NOWHERE");
    }

    [Fact(DisplayName = "a Required on a tool that is entered by hand states a fact the register already states")]
    public void A_required_beside_a_hand_written_entry_is_refused()
    {
        Expect(
            Source(Named(("Description", null), ("Required", "new[] { \"title\" }")), tools: ReadEntry),
            "APILITE009", "carries no Description");
    }

    [Fact(DisplayName = "two parameters that bind one argument are refused, since the entry would name it twice")]
    public void Two_parameters_on_one_argument_are_refused()
    {
        Expect(
            Source(Named(("Arguments", "new[] { \"other = id\" }")), "Guid id, string? other"),
            "APILITE009", "two parameters both bind the MCP argument 'id'");
    }

    [Fact(DisplayName = "two actions claiming one tool name are refused and none of them is emitted")]
    public void A_tool_name_claimed_twice_is_refused()
    {
        const string Twin = """
            public sealed class Twin
            {
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("thing.read", Description = "d", Mask = "m", View = typeof(ThingView))]
                public Task<Neemle.ApiLite.Outcome<Thing>> Read([CurrentUser] Guid userId, Guid id) =>
                    throw new NotImplementedException();
            }
            """;

        Expect(Source(Named(), second: Twin), "APILITE010", "thing.read");
    }

    [Fact(DisplayName = "a controller with no public constructor cannot be called by the wrapper")]
    public void A_controller_without_a_public_constructor_is_refused()
    {
        Expect(Source(Named(), ctor: "private ThingController() { }"), "APILITE007", "has no public constructor");
    }

    private const string Admit =
        "public Task<string?> AdmitTenancy(IServiceProvider sp, string rpcId, Guid userId, McpTenancyClass scope, "
        + "string? tenantArg, string? scopeArg, string? kind, string? idValue) => Task.FromResult<string?>(null);\n"
        + "public FixtureHost() { }\n";

    private const string AuditOf = "public Task Audit(object token, Guid tenantId, Guid scopeId, string entityType, "
        + "Guid entityId, string action) => Task.CompletedTask;\n";

    private const string StampOf = "public void Stamp(Guid tenantId, Guid scopeId) { }\n";

    [Fact(DisplayName = "more than one host is refused: the wrappers are parts of exactly one")]
    public void Two_hosts_are_refused()
    {
        Expect(
            Source(Named(), second: "[McpToolHost] public partial class SecondHost { }"), "APILITE007",
            "more than one type carries [McpToolHost]");
    }

    [Fact(DisplayName = "a host with no Audit, no AdmitTenancy, or an Audit that takes nothing, is refused")]
    public void A_host_without_what_the_wrapper_calls_is_refused()
    {
        Expect(Source(Named(), core: Admit + StampOf), "APILITE007", "declares no member named 'Audit'");
        Expect(Source(Named(), core: AuditOf + StampOf + "public FixtureHost() { }"), "APILITE007",
            "declares no member named 'AdmitTenancy'");
        Expect(Source(Named(), core: Admit + StampOf + "public Task Audit() => Task.CompletedTask;"), "APILITE007",
            "takes no parameters");
    }

    [Fact(DisplayName = "a StampFrom on a host with no Stamp is refused")]
    public void A_host_without_a_stamp_is_refused()
    {
        Expect(Source(Named(("StampFrom", "\".\"")), core: Admit + AuditOf), "APILITE007",
            "declares no 'Stamp' member");
    }

    [Fact(DisplayName = "a compilation without the wire, or with a wire missing a member, is refused naming it")]
    public void A_wire_that_is_not_there_is_refused()
    {
        Expect(Source(Named(), wire: ""), "APILITE007", "the compilation does not reference Neemle.ApiLite.McpWire");
        Expect(
            Source(Named(), wire: WireBlock.Replace("ToolText", "ToolTxt", StringComparison.Ordinal)), "APILITE007",
            "declares no member named 'ToolText'");
    }

    [Fact(DisplayName = "a compilation without the argument reader is refused naming it")]
    public void An_argument_reader_that_is_not_there_is_refused()
    {
        Expect(Source(Named(), args: ""), "APILITE007", "the compilation does not reference Neemle.ApiLite.McpArgs");
    }

    [Fact(DisplayName = "an argument helper the reader lacks is refused naming it")]
    public void A_missing_helper_is_refused()
    {
        Expect(
            Source(Named(("Mask", "\"No {title}\"")), "Guid? id, string? title",
                args: ArgsBlock.Replace("Echo", "Other", StringComparison.Ordinal)),
            "APILITE007", "declares no member named 'Echo'");
    }

    [Fact(DisplayName = "a write that audits from a value with no Id is refused, naming the type")]
    public void An_audit_from_a_value_with_no_id_is_refused()
    {
        Expect(
            Source(
                Named(("StampFrom", "\".\""), ("Audit", "\"thing read\"")), "Guid id", "Neemle.ApiLite.Outcome<NoId>"),
            "APILITE007", "which has no 'Id'");
    }

    [Fact(DisplayName = "an action that is no Task at all is refused as one that returns no outcome")]
    public void An_action_that_is_no_task_is_refused()
    {
        Expect(Source(Named(), "Guid id", returnType: "string"), "APILITE007", "does not return Task<Outcome<T>>");
        Expect(Source(Named(), "Guid id", returnType: "Task"), "APILITE007", "does not return Task<Outcome<T>>");
    }

    [Fact(DisplayName = "a refusal that quotes a mask spells its control characters as C# does")]
    public void A_quoted_mask_is_escaped()
    {
        const string Weird = "\"a\\\"b\\\\c\\nd\\re\\tf\\u0001g\"";
        var reported = Assert.Single(Run(Source(
            Named(("Mask", Weird), ("PublishedRefusals", "new[] { " + Weird + " }")), "Guid id")));

        Assert.Contains(Weird, reported.GetMessage(), StringComparison.Ordinal);
    }
}
