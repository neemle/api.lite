using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Validation;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationMessageEmitTests
{
    private const string Fixture = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Probe;

        public sealed class Custom
        {
            [Required(ErrorMessage = "Give {Name} as {Field}", Code = "need-name")] public string Name { get; set; } = "n";
            [Email(ErrorMessage = "{Name} ({Field}) is no address", Code = "no-mail")] public string Mail { get; set; } = "a@b";
            [MinLength(5, ErrorMessage = "{Field} needs {Min} or more, {Name}", Code = "too-short")] public string Short { get; set; } = "abcde";
            [MaxLength(3, ErrorMessage = "{Field} holds {Max} at most, {{{Name}}}", Code = "too-long")] public string Long { get; set; } = "ab";
            [Required(ErrorMessage = "{Name} is {Field}")] public string UserEmailAddress { get; set; } = "u";
        }

        public class Base
        {
            [Required(ErrorMessage = "{Name} is needed ({Field})", Code = "base-need")] public virtual string Title { get; set; } = "t";
            [MinLength(2, ErrorMessage = "{Name} has to reach {Min}")] public virtual string Note { get; set; } = "nn";
        }

        public class Mid : Base
        {
            [MaxLength(4, ErrorMessage = "{Name} is capped at {Max}")] public override string Title { get; set; } = "t";
        }

        public sealed class Leaf : Mid
        {
            public override string Title { get; set; } = "t";
            public override string Note { get; set; } = "nn";
        }

        public sealed class Fallback
        {
            [Required(ErrorMessage = "{Bogus} gone")] public string ReqUnknown { get; set; } = "x";
            [Required(ErrorMessage = "{Min} gone")] public string ReqMin { get; set; } = "x";
            [Required(ErrorMessage = "{Name gone")] public string ReqOpen { get; set; } = "x";
            [Required(ErrorMessage = "{Values} {Pattern}")] public string ReqValues { get; set; } = "x";
            [Required(ErrorMessage = null)] public string ReqNull { get; set; } = "x";
            [Email(ErrorMessage = "{Max} no")] public string MailMax { get; set; } = "a@b";
            [Email(ErrorMessage = "no} way")] public string MailClose { get; set; } = "a@b";
            [MinLength(4, ErrorMessage = "{Max} no")] public string ShortMax { get; set; } = "abcd";
            [MinLength(4, ErrorMessage = "{} no")] public string ShortEmpty { get; set; } = "abcd";
            [MaxLength(3, ErrorMessage = "{Min} no")] public string LongMin { get; set; } = "ab";
            [MaxLength(3, ErrorMessage = "{Name:x} no")] public string LongFormat { get; set; } = "ab";
        }

        public sealed class Coded
        {
            [Required(Code = "need")] public string A { get; set; } = "a";
            [Email(Code = "mail")] public string B { get; set; } = "a@b";
            [MinLength(2, Code = "short")] public string C { get; set; } = "ab";
            [MaxLength(2, Code = "long", ErrorMessage = "{Name} is long")] public string D { get; set; } = "ab";
        }

        public sealed class Uncoded
        {
            [Required] public string A { get; set; } = "a";
            [Email] public string B { get; set; } = "a@b";
            [MinLength(2)] public string C { get; set; } = "ab";
            [MaxLength(2, ErrorMessage = "{Name} is long")] public string D { get; set; } = "ab";
        }

        [ApiController("probe")]
        public sealed class ProbeController
        {
            [Post("custom")]
            public Task<Outcome<Custom>> One(Custom body) => Task.FromResult(Outcome<Custom>.Ok(body));

            [Post("leaf")]
            public Task<Outcome<Leaf>> Two(Leaf body) => Task.FromResult(Outcome<Leaf>.Ok(body));
        }
        """;

    private static readonly BuildProperties JsonLite = new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["build_property.ApiLiteJson"] = "jsonlite",
    });

    private static readonly Lazy<GeneratorCompileHarness.Outcome> Run = new(() => GeneratorCompileHarness.Run(
        GeneratorCompileHarness.Compile("ValidationMessageEmit", Fixture, GeneratorCompileHarness.PlatformReferences()),
        JsonLite, new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator(), new OpenApiGenerator()));

    private static readonly Lazy<Assembly> Built = new(() =>
    {
        EndpointRuntimeHarness.AssertNoErrors("generator", Run.Value.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(Run.Value);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    private static string? Validate(string type, string member, object? value)
    {
        var model = Built.Value.GetType("Probe." + type)!;
        var instance = Activator.CreateInstance(model)!;
        model.GetProperty(member)!.SetValue(instance, value);
        var validator = Built.Value.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!;
        return (string?)validator.GetMethod("Validate", [model])!.Invoke(null, [instance]);
    }

    private static IPropertySymbol Property(string type, string member) =>
        Run.Value.Output.GetTypeByMetadataName("Probe." + type)!.GetMembers(member).OfType<IPropertySymbol>().Single();

    public static TheoryData<string, object?, string> Custom() => new()
    {
        { "Name", "", "Give Name as name" },
        { "Name", null, "Give Name as name" },
        { "Mail", "nobody", "Mail (mail) is no address" },
        { "Short", "abcd", "short needs 5 or more, Short" },
        { "Long", "abcd", "long holds 3 at most, {Long}" },
        { "UserEmailAddress", " ", "UserEmailAddress is userEmailAddress" },
    };

    [Theory(DisplayName = "each of the four kinds answers with the text written on its attribute, with the placeholders filled")]
    [MemberData(nameof(Custom))]
    public void The_validator_answers_with_the_custom_text(string member, object? value, string expected)
    {
        Assert.Equal(expected, Validate("Custom", member, value));
    }

    [Fact(DisplayName = "a body that breaks nothing is accepted whatever the texts say")]
    public void A_valid_body_is_accepted()
    {
        Assert.Null(Validate("Custom", "Name", "fine"));
    }

    [Fact(DisplayName = "{Field} of every member of a validated body is the key of that member in the published OpenAPI schema")]
    public void The_field_is_the_key_of_the_published_schema()
    {
        var document = JsonDocument.Parse(SecOpenApi.Document(Built.Value));
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        foreach (var type in new[] { "Custom", "Leaf" })
        {
            var keys = schemas.GetProperty(type).GetProperty("properties").EnumerateObject().Select(p => p.Name).ToArray();
            var members = Run.Value.Output.GetTypeByMetadataName("Probe." + type)!.GetMembers()
                .OfType<IPropertySymbol>().Where(p => !p.IsImplicitlyDeclared).ToArray();

            Assert.NotEmpty(members);
            foreach (var member in members)
            {
                var key = Assert.Single(keys, k => string.Equals(k, member.Name, StringComparison.OrdinalIgnoreCase));
                var rules = ValidationRules.Read(member, true);
                Assert.NotEmpty(rules);
                Assert.All(rules, rule => Assert.Equal(key, rule.Wire));
            }
        }
    }

    [Theory(DisplayName = "the Field a message shows is the key the schema publishes for that member")]
    [InlineData("Name", "")]
    [InlineData("Mail", "nobody")]
    [InlineData("Short", "a")]
    [InlineData("Long", "abcd")]
    [InlineData("UserEmailAddress", "")]
    public void The_message_shows_the_published_key(string member, string value)
    {
        var document = JsonDocument.Parse(SecOpenApi.Document(Built.Value));
        var key = document.RootElement.GetProperty("components").GetProperty("schemas").GetProperty("Custom")
            .GetProperty("properties").EnumerateObject().Select(p => p.Name)
            .Single(k => string.Equals(k, member, StringComparison.OrdinalIgnoreCase));

        Assert.Contains(key, Validate("Custom", member, value), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a rule inherited through an override answers with the text of the attribute that declares it, named after the overriding property")]
    public void An_inherited_rule_uses_the_message_of_its_own_attribute()
    {
        Assert.Equal("Title is needed (title)", Validate("Leaf", "Title", ""));
        Assert.Equal("Title is capped at 4", Validate("Leaf", "Title", "toolong"));
        Assert.Equal("Note has to reach 2", Validate("Leaf", "Note", "n"));
        Assert.Null(Validate("Leaf", "Title", "fine"));
    }

    [Fact(DisplayName = "the reader gives each rule of an override chain the template and the code of its own attribute")]
    public void The_reader_keeps_the_texts_of_each_attribute()
    {
        var rules = ValidationRules.Read(Property("Leaf", "Title"), true);

        Assert.Equal(["maxLength", "required"], rules.Select(r => r.Kind));
        Assert.Equal(["{Name} is capped at {Max}", "{Name} is needed ({Field})"], rules.Select(r => r.Template));
        Assert.Equal(["maxLength", "base-need"], rules.Select(r => r.Code));
        Assert.Equal(["Title", "Title"], rules.Select(r => r.Member));
    }

    public static TheoryData<string, string, string> Reader() => new()
    {
        { "Name", "Give {Name} as {Field}", "need-name" },
        { "Mail", "{Name} ({Field}) is no address", "no-mail" },
        { "Short", "{Field} needs {Min} or more, {Name}", "too-short" },
        { "Long", "{Field} holds {Max} at most, {{{Name}}}", "too-long" },
    };

    [Theory(DisplayName = "the reader takes the template and the code from the named arguments of the attribute")]
    [MemberData(nameof(Reader))]
    public void The_reader_takes_the_named_arguments(string member, string template, string code)
    {
        var rule = Assert.Single(ValidationRules.Read(Property("Custom", member), true));

        Assert.Equal(template, rule.Template);
        Assert.Equal(code, rule.Code);
    }

    public static TheoryData<string, string> Fallbacks() => new()
    {
        { "ReqUnknown", "ReqUnknown is required" },
        { "ReqMin", "ReqMin is required" },
        { "ReqOpen", "ReqOpen is required" },
        { "ReqValues", "ReqValues is required" },
        { "ReqNull", "ReqNull is required" },
    };

    [Theory(DisplayName = "a custom text that does not read for its kind falls back to the default text of the kind and the build goes on")]
    [MemberData(nameof(Fallbacks))]
    public void A_text_that_does_not_read_falls_back_to_the_default(string member, string expected)
    {
        Assert.Empty(Run.Value.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Equal(expected, Validate("Fallback", member, ""));
        Assert.Equal(ValidationKinds.Required.Template, Assert.Single(ValidationRules.Read(Property("Fallback", member), true)).Template);
    }

    [Theory(DisplayName = "a placeholder the kind does not take, a lone brace, an empty pair and a format specifier fall back to the default text")]
    [InlineData("MailMax", "nobody", "MailMax must be a valid email")]
    [InlineData("MailClose", "nobody", "MailClose must be a valid email")]
    [InlineData("ShortMax", "a", "ShortMax must be at least 4 characters")]
    [InlineData("ShortEmpty", "a", "ShortEmpty must be at least 4 characters")]
    [InlineData("LongMin", "abcd", "LongMin must be at most 3 characters")]
    [InlineData("LongFormat", "abcd", "LongFormat must be at most 3 characters")]
    public void A_text_of_another_kind_falls_back_to_the_default(string member, string value, string expected)
    {
        Assert.Equal(expected, Validate("Fallback", member, value));
    }

    [Fact(DisplayName = "the code is kept on the rule and changes no byte of the generated validator")]
    public void The_code_is_stored_and_not_emitted()
    {
        Assert.Equal(
            ["need", "mail", "short", "long"],
            Properties("Coded").Select(p => Assert.Single(ValidationRules.Read(p, true)).Code));
        Assert.Equal(
            ["required", "email", "minLength", "maxLength"],
            Properties("Uncoded").Select(p => Assert.Single(ValidationRules.Read(p, true)).Code));
        Assert.Equal(Overload("Uncoded").Replace("Uncoded", "Coded"), Overload("Coded"));
    }

    private static IEnumerable<IPropertySymbol> Properties(string type) =>
        Run.Value.Output.GetTypeByMetadataName("Probe." + type)!.GetMembers().OfType<IPropertySymbol>();

    private static string Overload(string type)
    {
        var text = Run.Value.Text("ApiLite.Validators.g.cs");
        var start = text.IndexOf("Validate(global::Probe." + type + " d)", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = text.IndexOf("return null;", start, StringComparison.Ordinal);
        Assert.True(end > start);
        return text[start..end];
    }

    public static TheoryData<string, string, string> Hostile() => new()
    {
        { "Short", "{0}", "short needs 5 or more, Short" },
        { "Short", "{N}", "short needs 5 or more, Short" },
        { "Long", "{Name}{Name}", "long holds 3 at most, {Long}" },
        { "Long", "{0}{1}{Field}", "long holds 3 at most, {Long}" },
        { "Mail", "{Name}", "Mail (mail) is no address" },
        { "Mail", "{0}{Field}", "Mail (mail) is no address" },
    };

    [Theory(DisplayName = "[SEC][UC-024] a request value that holds a placeholder appears nowhere in the refusal, which is the build-time text")]
    [MemberData(nameof(Hostile))]
    public void A_request_value_is_never_part_of_the_message(string member, string value, string expected)
    {
        var refusal = Validate("Custom", member, value);

        Assert.Equal(expected, refusal);
        Assert.DoesNotContain(value, refusal!, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-024] the same refusal comes whatever the request value is: no part of the message depends on it")]
    public void The_refusal_does_not_depend_on_the_value()
    {
        var answers = new[] { "", "a", "ab", "abc", "abcd" }.Select(v => Validate("Custom", "Short", v)).ToArray();

        Assert.Equal(5, answers.Length);
        Assert.All(answers, answer => Assert.Equal("short needs 5 or more, Short", answer));
    }

    [Fact(DisplayName = "the named properties of the four attributes hold what is written on them and default to null")]
    public void The_attributes_hold_a_message_and_a_code()
    {
        Assert.Null(new RequiredAttribute().ErrorMessage);
        Assert.Null(new EmailAttribute().Code);
        Assert.Null(new MinLengthAttribute(1).ErrorMessage);
        Assert.Null(new MaxLengthAttribute(1).Code);
        var required = new RequiredAttribute { ErrorMessage = "r", Code = "rc" };
        var email = new EmailAttribute { ErrorMessage = "e", Code = "ec" };
        var min = new MinLengthAttribute(1) { ErrorMessage = "m", Code = "mc" };
        var max = new MaxLengthAttribute(1) { ErrorMessage = "x", Code = "xc" };

        Assert.Equal(("r", "rc"), (required.ErrorMessage, required.Code));
        Assert.Equal(("e", "ec"), (email.ErrorMessage, email.Code));
        Assert.Equal(("m", "mc"), (min.ErrorMessage, min.Code));
        Assert.Equal(("x", "xc"), (max.ErrorMessage, max.Code));
    }
}
