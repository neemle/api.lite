using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationRuleModelTests
{
    private const string Namespace = "Neemle.ApiLite.Validation.";

    private const string Source = """
        using System;
        using Neemle.ApiLite.Validation;
        namespace Probe;

        public enum State { Ready }

        public sealed class PatternAttribute(string value) : Attribute { public string Value { get; } = value; }

        public sealed class Body
        {
            [Required] public string Name { get; set; } = "";
            [Required] public int Count { get; set; }
            [Required] public Guid? Owner { get; set; }
            [Required] public State? Choice { get; set; }
            [Email] public string Mail { get; set; } = "";
            [MinLength(7)] public string Short { get; set; } = "";
            [MaxLength(40)] public string Long { get; set; } = "";
            [Pattern("ab")] public string Code { get; set; } = "";
            [MinLength("x")] public string Broken { get; set; } = "";
            [Required, Email, MaxLength(5)] public string Triple { get; set; } = "";
        }

        public sealed class Mismatched
        {
            [Email] public int Number { get; set; }
            [MinLength(2)] public int Small { get; set; }
            [MaxLength(3)] public long Big { get; set; }
            [Required] public object Loose { get; set; } = "";
            [Required] public State Plain { get; set; }
            [Required] public Guid[] Many { get; set; } = [];
            [Required] public char? Letter { get; set; }
            [Required] public TimeSpan? Span { get; set; }
        }

        public class First { [Email] public virtual string Value { get; set; } = ""; }
        public class Second : First { [MinLength(1)] public override string Value { get; set; } = ""; }
        public class Third : Second { [MaxLength(5)] public override string Value { get; set; } = ""; }
        public class Bare : Third { public override string Value { get; set; } = ""; }
        """;

    private static readonly GeneratorCompileHarness.Uncompilable BrokenLength = new(
        "property Broken writes a length the compiler cannot bind",
        "CS1503 Argument 1: cannot convert from 'string' to 'int'");

    private static CSharpCompilation Compile() =>
        GeneratorCompileHarness.Compile(
            "ValidationRuleModel", Source, GeneratorCompileHarness.ShippedReferences(), doesNotCompile: BrokenLength);

    private static INamedTypeSymbol Type(Compilation compilation, string name) =>
        compilation.GetTypeByMetadataName("Probe." + name)!;

    private static IPropertySymbol Property(Compilation compilation, string type, string name) =>
        Type(compilation, type).GetMembers(name).OfType<IPropertySymbol>().Single();

    private static string[] Kinds(IEnumerable<ValidationRule> rules) => [.. rules.Select(r => r.Kind)];

    private const string RequiredText = "{Name} is required";
    private const string MinText = "{Name} must be at least {Min} characters";

    public static TheoryData<string, string, string, string, string[]> Rows() => new()
    {
        { "Name", "name", "required", RequiredText, [ValidationKinds.ShapeText] },
        { "Count", "count", "required", RequiredText, [ValidationKinds.ShapeValue] },
        { "Owner", "owner", "required", RequiredText, [ValidationKinds.ShapeNullableValue] },
        { "Choice", "choice", "required", RequiredText, [ValidationKinds.ShapeNullOnly] },
        { "Mail", "mail", "email", "{Name} must be a valid email", [] },
        { "Short", "short", "minLength", MinText, ["7"] },
        { "Long", "long", "maxLength", "{Name} must be at most {Max} characters", ["40"] },
        { "Broken", "broken", "minLength", MinText, ["0"] },
    };

    [Theory(DisplayName = "the reader gives one rule per attribute: kind, member, wire, arguments, template, code")]
    [MemberData(nameof(Rows))]
    public void The_reader_gives_the_rule_of_each_kind(
        string member, string wire, string kind, string template, string[] args)
    {
        var rule = Assert.Single(ValidationRules.Read(Property(Compile(), "Body", member), true));

        Assert.Equal(new ValidationRule(kind, member, wire, [.. args], template, kind), rule);
    }

    private const string Foreign = """
        using System.ComponentModel.DataAnnotations;
        namespace Probe;
        public sealed class Alien
        {
            [Required, MinLength(2), MaxLength(9)] public string Name { get; set; } = "";
        }
        """;

    [Fact(DisplayName = "Required, MinLength and MaxLength of another namespace give no rule")]
    public void A_foreign_attribute_of_the_same_simple_name_gives_no_rule()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationRuleForeign", Foreign, GeneratorCompileHarness.ShippedReferences());
        var property = Property(compilation, "Alien", "Name");

        Assert.Equal(
            ["System.ComponentModel.DataAnnotations.RequiredAttribute",
             "System.ComponentModel.DataAnnotations.MinLengthAttribute",
             "System.ComponentModel.DataAnnotations.MaxLengthAttribute"],
            property.GetAttributes().Select(a => a.AttributeClass!.ToDisplayString()));
        Assert.Empty(ValidationRules.Read(property, true));
        Assert.False(ValidationGenerator.HasRules(Type(compilation, "Alien")));
    }

    [Fact(DisplayName = "attributes of one property come out in the order they are declared")]
    public void The_attributes_of_a_property_keep_their_declared_order()
    {
        var rules = ValidationRules.Read(Property(Compile(), "Body", "Triple"), true);

        Assert.Equal(["required", "email", "maxLength"], Kinds(rules));
        Assert.Equal(["Triple", "Triple", "Triple"], rules.Select(r => r.Member));
    }

    [Fact(DisplayName = "an attribute on a property it does not fit gives no rule, and the type has no rules")]
    public void A_mismatched_pair_gives_no_rule()
    {
        var compilation = Compile();
        var type = Type(compilation, "Mismatched");

        foreach (var property in type.GetMembers().OfType<IPropertySymbol>())
            Assert.Empty(ValidationRules.Read(property, true));
        Assert.False(ValidationGenerator.HasRules(type));
        Assert.True(ValidationGenerator.HasRules(Type(compilation, "Body")));
    }

    [Fact(DisplayName = "an override gives its own attributes first, then those of each property it overrides")]
    public void An_override_chain_is_read_own_attributes_first()
    {
        var compilation = Compile();

        Assert.Equal(["maxLength", "minLength", "email"], Inherited(compilation, "Third"));
        Assert.Equal(["minLength", "email"], Inherited(compilation, "Second"));
        Assert.Equal(["email"], Inherited(compilation, "First"));
        Assert.Equal(["maxLength", "minLength", "email"], Inherited(compilation, "Bare"));
    }

    [Fact(DisplayName = "without inheritance an override gives only its own attributes")]
    public void An_override_read_without_inheritance_gives_its_own_attributes()
    {
        var compilation = Compile();

        Assert.Equal(["maxLength"], Own(compilation, "Third"));
        Assert.Equal(["minLength"], Own(compilation, "Second"));
        Assert.Equal(["email"], Own(compilation, "First"));
        Assert.Empty(Own(compilation, "Bare"));
    }

    private static string[] Inherited(Compilation compilation, string type) =>
        Kinds(ValidationRules.Read(Property(compilation, type, "Value"), true));

    private static string[] Own(Compilation compilation, string type) =>
        Kinds(ValidationRules.Read(Property(compilation, type, "Value"), false));

    private static ValidationKind Synthetic(bool strict = true, bool accepts = true) => new(
        "Probe.PatternAttribute", "pattern", "pattern", "{Name} does not match", strict,
        _ => accepts, (_, attribute) => [(string)attribute.ConstructorArguments[0].Value!]);

    [Fact(DisplayName = "the reader asks the registry it is given: an injected kind makes a rule, an absent one not")]
    public void The_reader_uses_the_registry_it_is_given()
    {
        var compilation = Compile();
        var code = Property(compilation, "Body", "Code");
        var name = Property(compilation, "Body", "Name");

        var rule = Assert.Single(ValidationRules.Read(code, true, [Synthetic()]));

        Assert.Equal(
            new ValidationRule("pattern", "Code", "code", ["ab"], "{Name} does not match", "pattern"), rule);
        Assert.Empty(ValidationRules.Read(code, true));
        Assert.Empty(ValidationRules.Read(code, true, []));
        Assert.Empty(ValidationRules.Read(name, true, [Synthetic()]));
        Assert.Equal(["required", "email", "maxLength"], Kinds(ValidationRules.Read(
            Property(compilation, "Body", "Triple"), true, [.. ValidationKinds.All, Synthetic()])));
    }

    [Fact(DisplayName = "a kind that does not accept the property type gives no rule")]
    public void A_kind_that_does_not_accept_the_type_gives_no_rule()
    {
        var code = Property(Compile(), "Body", "Code");

        Assert.Empty(ValidationRules.Read(code, true, [Synthetic(accepts: false)]));
    }

    public static TheoryData<int, string, string, string> Registry() => new()
    {
        { 0, Namespace + "RequiredAttribute", "required", "{Name} is required" },
        { 1, Namespace + "EmailAttribute", "email", "{Name} must be a valid email" },
        { 2, Namespace + "MinLengthAttribute", "minLength", "{Name} must be at least {Min} characters" },
        { 3, Namespace + "MaxLengthAttribute", "maxLength", "{Name} must be at most {Max} characters" },
    };

    [Theory(DisplayName = "the registry holds the four attributes in order with their frozen kind, code and template")]
    [MemberData(nameof(Registry))]
    public void The_registry_holds_the_frozen_entries(
        int index, string metadataName, string codeAndKind, string template)
    {
        var entry = ValidationKinds.All[index];

        Assert.Equal(metadataName, entry.MetadataName);
        Assert.Equal(codeAndKind, entry.Kind);
        Assert.Equal(codeAndKind, entry.Code);
        Assert.Equal(template, entry.Template);
        Assert.False(entry.Strict);
    }

    // APIL-95 appended the first strict pair after the four, so indices 0..3 above stay frozen and non-strict.
    [Fact(DisplayName = "the registry holds exactly thirteen entries: the four frozen ones, then [Minimum], [Maximum], "
                        + "[OneOf], [Pattern], [MinItems], [MaxItems], [Check], [Valid], [Url]")]
    public void The_registry_holds_thirteen_entries()
    {
        Assert.Equal(13, ValidationKinds.All.Count);
        Assert.Equal(
            [Namespace + "MinimumAttribute", Namespace + "MaximumAttribute", Namespace + "OneOfAttribute",
                Namespace + "PatternAttribute", Namespace + "MinItemsAttribute", Namespace + "MaxItemsAttribute",
                Namespace + "CheckAttribute", Namespace + "ValidAttribute", Namespace + "UrlAttribute"],
            ValidationKinds.All.Skip(4).Select(kind => kind.MetadataName).ToArray());
        Assert.All(ValidationKinds.All.Take(4), kind => Assert.False(kind.Strict));
        Assert.All(ValidationKinds.All.Skip(4), kind => Assert.True(kind.Strict));
    }

    [Theory(DisplayName = "IsValidationAttribute is true for the four attributes and false for any other")]
    [InlineData("Neemle.ApiLite.Validation.RequiredAttribute", true)]
    [InlineData("Neemle.ApiLite.Validation.EmailAttribute", true)]
    [InlineData("Neemle.ApiLite.Validation.MinLengthAttribute", true)]
    [InlineData("Neemle.ApiLite.Validation.MaxLengthAttribute", true)]
    [InlineData("System.ObsoleteAttribute", false)]
    [InlineData("System.SerializableAttribute", false)]
    [InlineData("System.ComponentModel.DataAnnotations.RequiredAttribute", false)]
    public void Only_the_four_attributes_are_validation_attributes(string metadataName, bool expected)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationKindsPredicate",
            "namespace System.ComponentModel.DataAnnotations { public sealed class RequiredAttribute : Attribute { } }",
            GeneratorCompileHarness.ShippedReferences());

        Assert.Equal(expected, ValidationKinds.IsValidationAttribute(compilation.GetTypeByMetadataName(metadataName)));
    }

    [Fact(DisplayName = "IsValidationAttribute is false for an attribute with no class")]
    public void An_attribute_with_no_class_is_no_validation_attribute()
    {
        Assert.False(ValidationKinds.IsValidationAttribute(null));
    }

    [Fact(DisplayName = "two rules read from two compilations of one source are equal and hash alike")]
    public void Rules_of_two_compilations_are_equal_by_value()
    {
        var first = Read(Compile());
        var second = Read(Compile());

        Assert.Equal(11, first.Count);
        Assert.Equal(first, second);
        Assert.Equal(first.Select(r => r.GetHashCode()), second.Select(r => r.GetHashCode()));
        Assert.All(first.Zip(second), pair => Assert.True(pair.First == pair.Second));
    }

    private static List<ValidationRule> Read(Compilation compilation) =>
    [
        .. Type(compilation, "Body").GetMembers().OfType<IPropertySymbol>()
            .SelectMany(p => ValidationRules.Read(p, true)),
    ];

    [Fact(DisplayName = "rules differ when any one field differs, and a list argument is compared by its elements")]
    public void Rules_differ_by_each_field()
    {
        ValidationRule Rule(params string[] args) => new("k", "M", "m", [.. args], "t", "c");
        var rule = Rule("a", "b", "c");

        Assert.Equal(rule, Rule("a", "b", "c"));
        Assert.Equal(rule.GetHashCode(), Rule("a", "b", "c").GetHashCode());
        Assert.NotEqual(rule, rule with { Kind = "x" });
        Assert.NotEqual(rule, rule with { Member = "X" });
        Assert.NotEqual(rule, rule with { Wire = "x" });
        Assert.NotEqual(rule, rule with { Template = "x" });
        Assert.NotEqual(rule, rule with { Code = "x" });
        Assert.NotEqual(rule, Rule("a", "b", "x"));
        Assert.NotEqual(rule, Rule("a", "b"));
    }

    private static IncrementalStepRunReason[] Reasons(GeneratorDriver driver) =>
        [.. driver.GetRunResult().Results.Single().TrackedSteps[ValidationGenerator.ReadStep]
            .SelectMany(s => s.Outputs).Select(o => o.Reason)];

    [Fact(DisplayName = "an edit that touches no validated type leaves every read output cached or unchanged")]
    public void An_unrelated_edit_leaves_the_read_step_unchanged()
    {
        var before = GeneratorCompileHarness.Parse(Source, path: "Model.cs");
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationRuleIncremental", [before], GeneratorCompileHarness.ShippedReferences(),
            doesNotCompile: BrokenLength);
        var driver = ValidationNestedFixture.ValidationDriver().RunGenerators(compilation);
        var after = GeneratorCompileHarness.Parse(Source + "\npublic sealed class Idle { }\n", path: "Model.cs");

        driver = driver.RunGenerators(GeneratorCompileHarness.Compiles(
            compilation.ReplaceSyntaxTree(before, after), BrokenLength));

        var reasons = Reasons(driver);
        Assert.NotEmpty(reasons);
        Assert.All(reasons, r => Assert.True(
            r is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged, $"read step: {r}"));
    }

    [Fact(DisplayName = "control: an edit to a rule argument shows as a modified read output")]
    public void An_edit_to_a_rule_modifies_the_read_step()
    {
        var before = GeneratorCompileHarness.Parse(Source, path: "Model.cs");
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationRuleIncrementalControl", [before], GeneratorCompileHarness.ShippedReferences(),
            doesNotCompile: BrokenLength);
        var driver = ValidationNestedFixture.ValidationDriver().RunGenerators(compilation);
        var after = GeneratorCompileHarness.Parse(Source.Replace("MinLength(7)", "MinLength(8)"), path: "Model.cs");

        driver = driver.RunGenerators(GeneratorCompileHarness.Compiles(
            compilation.ReplaceSyntaxTree(before, after), BrokenLength));

        Assert.Contains(IncrementalStepRunReason.Modified, Reasons(driver));
    }

    private static string Render(params ValidationRule[] rules) =>
        GeneratorCompileHarness.Flat(ValidationEmit.Render([("V.T", rules)]));

    private static ValidationRule Rule(string kind, string template, params string[] args) =>
        new(kind, "P", "p", [.. args], template, kind);

    [Fact(DisplayName = "the message of a rule is its template with the member and the bound filled in")]
    public void The_message_is_the_resolved_template()
    {
        var text = Render(
            Rule("required", "{Name} must be given", ValidationKinds.ShapeText),
            Rule("email", "{Name}: not an address"),
            Rule("minLength", "{Name} needs {Min} or more", "3"),
            Rule("maxLength", "{{{Name}}} holds {Max} at most", "9"));

        Assert.Contains("return \"P must be given\";", text);
        Assert.Contains("return \"P: not an address\";", text);
        Assert.Contains("return \"P needs 3 or more\";", text);
        Assert.Contains("return \"{P} holds 9 at most\";", text);
    }

    [Theory(DisplayName = "a template the emitter cannot resolve stops the build of the validator")]
    [InlineData("{Unknown} is bad")]
    [InlineData("{Values} is bad")]
    [InlineData("{Name is bad")]
    [InlineData("{} is bad")]
    public void A_template_that_does_not_parse_is_refused(string template)
    {
        var rule = Rule("required", template, ValidationKinds.ShapeText);

        var refusal = Assert.Throws<InvalidOperationException>(() => Render(rule));

        Assert.Contains("required rule of P", refusal.Message);
    }

    public static TheoryData<string, string, string[], string> Checks() => new()
    {
        { "required", "if (string.IsNullOrWhiteSpace(d.P))", [ValidationKinds.ShapeText], "P is required" },
        { "required", "if (d.P == default)", [ValidationKinds.ShapeValue], "P is required" },
        {
            "required", "if (d.P is null || d.P.Value == default)", [ValidationKinds.ShapeNullableValue],
            "P is required"
        },
        { "required", "if (d.P is null)", [ValidationKinds.ShapeNullOnly], "P is required" },
        {
            "email", "if (!string.IsNullOrEmpty(d.P) && !global::Neemle.ApiLite.ValidationFormats.IsEmail(d.P))", [],
            "P must be a valid email"
        },
        { "minLength", "if ((d.P?.Length ?? 0) < 12)", ["12"], "P must be at least 12 characters" },
        { "maxLength", "if ((d.P?.Length ?? 0) > 34)", ["34"], "P must be at most 34 characters" },
    };

    [Theory(DisplayName = "each kind of rule writes its own check with the text of its template")]
    [MemberData(nameof(Checks))]
    public void Each_kind_writes_its_check(string kind, string condition, string[] args, string message)
    {
        var template = ValidationKinds.All.Single(k => k.Kind == kind).Template;

        var text = Render(Rule(kind, template, args));

        Assert.Contains($"{condition} {{ return \"{message}\"; }}", text);
    }

    [Fact(DisplayName = "a rule of a kind the emitter does not know writes no check")]
    public void An_unknown_kind_writes_no_check()
    {
        var text = Render(Rule("pattern", "{Name} no"), Rule("minLength", "{Name} short {Min}", "2"));

        Assert.DoesNotContain("no", text.Replace("global::V.T d", ""));
        Assert.Contains("short 2", text);
    }

    [Fact(DisplayName = "a rule list renders in the order given, one overload per type, in the order given")]
    public void Rules_and_types_render_in_the_order_given()
    {
        var text = GeneratorCompileHarness.Flat(ValidationEmit.Render(
        [
            ("V.Zed", [Rule("maxLength", "{Name} z {Max}", "1"), Rule("minLength", "{Name} y {Min}", "2")]),
            ("V.Ant", [Rule("email", "{Name} x"), Rule("maxLength", "{Name} w {Max}", "3")]),
            ("V.Mid", [Rule("maxLength", "{Name} v {Max}", "4")]),
        ]));

        var order = new[] { "P z 1", "P y 2", "Validate(global::V.Ant d)", "P x", "P w 3", "Validate(global::V.Mid d)" }
            .Select(part => text.IndexOf(part, StringComparison.Ordinal)).ToArray();
        var zed = text.IndexOf("Validate(global::V.Zed d)", StringComparison.Ordinal);
        Assert.True(zed >= 0);
        Assert.True(zed < order[0]);
        Assert.Equal(order.Order(), order);
        Assert.All(order, index => Assert.True(index > 0));
    }

    public static TheoryData<string, int, string> Legacy() => new()
    {
        { "required", 0, "if (string.IsNullOrWhiteSpace(d.P)) { return \"P is required\"; }" },
        { "required-value", 0, "if (d.P == default) { return \"P is required\"; }" },
        { "required-nullable", 0, "if (d.P is null || d.P.Value == default) { return \"P is required\"; }" },
        { "required-null", 0, "if (d.P is null) { return \"P is required\"; }" },
        {
            "email", 0, "if (!string.IsNullOrEmpty(d.P) && !global::Neemle.ApiLite.ValidationFormats.IsEmail(d.P)) "
                        + "{ return \"P must be a valid email\"; }"
        },
        { "min", 21, "if ((d.P?.Length ?? 0) < 21) { return \"P must be at least 21 characters\"; }" },
        { "max", 43, "if ((d.P?.Length ?? 0) > 43) { return \"P must be at most 43 characters\"; }" },
        { "unheard-of", 5, "Validate(global::V.T d) { return null; }" },
    };

    [Theory(DisplayName = "a rule given as a property, a kind token and a number is read as the rule of that kind")]
    [MemberData(nameof(Legacy))]
    public void The_token_form_of_a_rule_writes_the_same_check(string kind, int n, string expected)
    {
        var text = GeneratorCompileHarness.Flat(ValidationEmit.Render([("V.T", [("P", kind, n)])]));

        Assert.Contains(expected, text);
    }

    private const string WireSource = """
        using System.Text.Json.Serialization;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;
        namespace Wire;
        [ApiController("wire")]
        public sealed class WireController
        {
            [Post("")] public Task<Outcome<int>> Go(Body body) => Task.FromResult(Outcome<int>.Ok(1));
        }
        public sealed class Body
        {
            [Required] public string URL { get; set; } = "";
            [Required] public string My_value { get; set; } = "";
            [Required, JsonPropertyName("custom")] public string Renamed { get; set; } = "";
        }
        """;

    private static string[] Quoted(string text, string pattern) =>
        [.. Regex.Matches(text, pattern).Select(m => m.Groups["name"].Value)];

    [Fact(DisplayName = "the OpenAPI schema key is the codec name, and the wire name of a rule stays the camel-cased "
                        + "member name")]
    public void The_wire_name_is_the_openapi_key_where_the_codec_differs()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationRuleWire", WireSource, GeneratorCompileHarness.ShippedReferences());
        var outcome = GeneratorCompileHarness.Run(compilation, new OpenApiGenerator(), new JsonCodecGenerator());
        var schema = outcome.Text("ApiLite.OpenApi.g.cs");
        var codec = GeneratorCompileHarness.Flat(outcome.Text(JsonCodecGenerator.HintName));

        var openApi = Quoted(schema, @"\\""(?<name>\w+)\\"":\{\\""type\\"":\\""string\\""");
        var list = Regex.Match(codec, @"JsonLiteNames\((?<list>[^)]*)\)").Groups["list"].Value;
        var codecNames = Quoted(list, "\"(?<name>\\w+)\"");
        var rules = compilation.GetTypeByMetadataName("Wire.Body")!.GetMembers().OfType<IPropertySymbol>()
            .SelectMany(p => ValidationRules.Read(p, true));

        Assert.Equal(["url", "my_value", "custom"], codecNames);
        Assert.Equal(codecNames, openApi);
        Assert.Equal(["uRL", "my_value", "renamed"], rules.Select(r => r.Wire));
    }

    private const string Repeated = """
        using Neemle.ApiLite.Validation;
        namespace Probe;
        public class A { [Required] public virtual string Title { get; set; } = ""; }
        public class B : A { [Required] public override string Title { get; set; } = ""; }
        public class C : B { [Required] public override string Title { get; set; } = ""; }
        """;

    [Fact(DisplayName = "a rule repeated on an override and on the property it overrides is checked once")]
    public void A_repeated_rule_is_written_once_per_type()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationRuleRepeated", Repeated, GeneratorCompileHarness.ShippedReferences());

        var text = GeneratorCompileHarness.Run(compilation, new ValidationGenerator()).Text("ApiLite.Validators.g.cs");

        Assert.Equal(3, Regex.Count(text, "Title is required"));
    }
}
