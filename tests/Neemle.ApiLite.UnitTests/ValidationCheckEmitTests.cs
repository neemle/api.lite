using System.Reflection;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationCheckEmitTests
{
    private const string Usings =
        "using System;\nusing System.Collections.Generic;\nusing Neemle.ApiLite;\nusing Neemle.ApiLite.Validation;\n"
        + "namespace Probe;\n";

    private const string GeneratedFile = "ApiLite.Validators.g.cs";

    private sealed record Built(Assembly Assembly, string Generated, Diagnostic[] Findings);

    private static Built Build(string declarations, params MetadataReference[] more)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "CheckEmit_" + Guid.NewGuid().ToString("N"), Usings + declarations,
            [.. GeneratorCompileHarness.PlatformReferences(), .. more]);
        var run = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
        Assert.Empty(run.Diagnostics);
        var findings = FindingsIn(run);
        var broken = findings.Any(f => f.Severity == DiagnosticSeverity.Error);
        return new Built(
            broken ? null! : GeneratorCompileHarness.EmitAndLoad(run), run.Text(GeneratedFile), findings);
    }

    private static Diagnostic[] FindingsIn(GeneratorCompileHarness.Outcome run) => [.. run.Output.GetDiagnostics()
        .Where(d => d.Severity is DiagnosticSeverity.Warning or DiagnosticSeverity.Error
            && d.Location.SourceTree?.FilePath.EndsWith(GeneratedFile, Ordinal) == true)];

    private static object? Field(Assembly assembly, string type, string name) =>
        assembly.GetType("Probe." + type)!.GetField(name)!.GetValue(null);

    private static void Set(Assembly assembly, string type, string name, object? value) =>
        assembly.GetType("Probe." + type)!.GetField(name)!.SetValue(null, value);

    private static string? Validate(Assembly assembly, string type, object? value, string member = "V")
    {
        var clr = assembly.GetType("Probe." + type)!;
        var body = Activator.CreateInstance(clr)!;
        clr.GetProperty(member)!.SetValue(body, value);
        var validate = assembly.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!.GetMethod("Validate", [clr])!;
        try
        {
            return (string?)validate.Invoke(null, [body]);
        }
        catch (TargetInvocationException thrown)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(thrown.InnerException!).Throw();
            throw;
        }
    }

    private const string Table = """
        public static class Rules
        {
            public static int Calls;
            public static object? Seen;
            public static bool Held(object? v) { Calls++; Seen = v; return v is not null and not "bad" and not -1; }
        }
        public sealed class Text { [Check(typeof(Rules), nameof(Rules.Held))] public string? V { get; set; } }
        public sealed class Num { [Check(typeof(Rules), nameof(Rules.Held))] public int? V { get; set; } }
        public sealed class Opt { [Check(typeof(Rules), nameof(Rules.Held))] public Optional<string> V { get; set; } }
        public sealed class OptNum { [Check(typeof(Rules), nameof(Rules.Held))] public Optional<int?> V { get; set; } }
        public sealed class Clr { [Check(typeof(Rules), nameof(Rules.Held))] public Clearable<int> V { get; set; } }
        """;

    private static readonly Lazy<Built> TableBuilt = new(() => Build(Table));

    private static object? Held(string shape, string state) => (shape, state) switch
    {
        ("Text", "invalid") => "bad",
        ("Text", "valid") => "ok",
        ("Num", "invalid") => -1,
        ("Num", "valid") => 5,
        ("Text" or "Num", _) => null,
        ("Opt", "absent") => Optional<string>.Absent,
        ("Opt", "null") => Optional<string>.Of(null),
        ("Opt", "invalid") => Optional<string>.Of("bad"),
        ("Opt", _) => Optional<string>.Of("ok"),
        ("OptNum", "absent") => Optional<int?>.Absent,
        ("OptNum", "null") => Optional<int?>.Of(null),
        ("OptNum", "invalid") => Optional<int?>.Of(-1),
        ("OptNum", _) => Optional<int?>.Of(5),
        (_, "absent") => Clearable<int>.Unchanged,
        (_, "null") => Clearable<int>.Cleared,
        (_, "invalid") => Clearable<int>.Of(-1),
        _ => Clearable<int>.Of(5),
    };

    [Theory(DisplayName = "[UC-025] the method is called on a present value only: every plain value, null included, "
                          + "and a wrapper's inner value when it holds one that is not null (the decision table)")]
    [InlineData("Text", "absent", true, null, "V is not valid")]
    [InlineData("Text", "null", true, null, "V is not valid")]
    [InlineData("Text", "invalid", true, "bad", "V is not valid")]
    [InlineData("Text", "valid", true, "ok", null)]
    [InlineData("Num", "null", true, null, "V is not valid")]
    [InlineData("Num", "invalid", true, -1, "V is not valid")]
    [InlineData("Num", "valid", true, 5, null)]
    [InlineData("Opt", "absent", false, null, null)]
    [InlineData("Opt", "null", false, null, null)]
    [InlineData("Opt", "invalid", true, "bad", "V is not valid")]
    [InlineData("Opt", "valid", true, "ok", null)]
    [InlineData("OptNum", "absent", false, null, null)]
    [InlineData("OptNum", "null", false, null, null)]
    [InlineData("OptNum", "invalid", true, -1, "V is not valid")]
    [InlineData("OptNum", "valid", true, 5, null)]
    [InlineData("Clr", "absent", false, null, null)]
    [InlineData("Clr", "null", false, null, null)]
    [InlineData("Clr", "invalid", true, -1, "V is not valid")]
    [InlineData("Clr", "valid", true, 5, null)]
    public void The_decision_table(string shape, string state, bool called, object? seen, string? answer)
    {
        var assembly = TableBuilt.Value.Assembly;
        Set(assembly, "Rules", "Calls", 0);
        Set(assembly, "Rules", "Seen", null);

        var refused = Validate(assembly, shape, Held(shape, state));

        Assert.Equal(answer, refused);
        Assert.Equal(called ? 1 : 0, Field(assembly, "Rules", "Calls"));
        Assert.Equal(seen, Field(assembly, "Rules", "Seen"));
    }

    [Fact(DisplayName = "[UC-025] the table's validators compile without a warning, a nullable one included")]
    public void The_table_compiles_clean() => Assert.Empty(TableBuilt.Value.Findings);

    private const string Forms = """
        public static class Rules
        {
            public static int Calls;
            public static int Effects;
            public static bool Yes(string? v) { Calls++; return true; }
            public static bool No(string? v) { Calls++; return false; }
            public static bool Bump(string? v) { Calls++; Effects++; return Effects > 0; }
            public static string? Accept(string? v) { Calls++; return null; }
            public static string? Refuse(string? v) { Calls++; return "not today"; }
            public static string? Empty(string? v) { Calls++; return ""; }
            public static string? Quote(string? v) { Calls++; return "say \"no\"\nand \\ stop\u0001"; }
        }
        public sealed class BoolYes { [Check(typeof(Rules), nameof(Rules.Yes))] public string? V { get; set; } }
        public sealed class BoolNo { [Check(typeof(Rules), nameof(Rules.No))] public string? V { get; set; } }
        public sealed class Effect { [Check(typeof(Rules), nameof(Rules.Bump))] public string? V { get; set; } }
        public sealed class TextAccept { [Check(typeof(Rules), nameof(Rules.Accept))] public string? V { get; set; } }
        public sealed class TextRefuse { [Check(typeof(Rules), nameof(Rules.Refuse))] public string? V { get; set; } }
        public sealed class TextEmpty { [Check(typeof(Rules), nameof(Rules.Empty))] public string? V { get; set; } }
        public sealed class TextQuote { [Check(typeof(Rules), nameof(Rules.Quote))] public string? V { get; set; } }
        public sealed class Own
        {
            [Check(nameof(Mine), ErrorMessage = "{Name} / {Field} is off")] public string? ContactMail { get; set; }
            public static bool Mine(string? v) => false;
        }
        public sealed class Plain
        {
            [Check(nameof(Mine))] public string? Other { get; set; }
            public static bool Mine(string? v) => false;
        }
        """;

    private static readonly Lazy<Built> FormsBuilt = new(() => Build(Forms));

    [Theory(DisplayName = "[UC-025] the bool form refuses with the message of the rule when it returns false, and the "
                          + "string? form with the text it returns when that is not null, an empty text included")]
    [InlineData("BoolYes", null)]
    [InlineData("BoolNo", "V is not valid")]
    [InlineData("TextAccept", null)]
    [InlineData("TextRefuse", "not today")]
    [InlineData("TextEmpty", "")]
    [InlineData("TextQuote", "say \"no\"\nand \\ stop\u0001")]
    public void Both_forms_refuse_with_their_text(string type, string? answer)
    {
        var assembly = FormsBuilt.Value.Assembly;
        Set(assembly, "Rules", "Calls", 0);

        Assert.Equal(answer, Validate(assembly, type, "x"));
        Assert.Equal(1, Field(assembly, "Rules", "Calls"));
    }

    [Theory(DisplayName = "[SEC][UC-025] the method is invoked exactly once per evaluation, for a refusal and for an "
                          + "acceptance, and a side effect of it is not run twice")]
    [InlineData("BoolYes")]
    [InlineData("BoolNo")]
    [InlineData("TextAccept")]
    [InlineData("TextRefuse")]
    [InlineData("Effect")]
    public void The_method_is_invoked_once(string type)
    {
        var assembly = FormsBuilt.Value.Assembly;
        Set(assembly, "Rules", "Calls", 0);
        Set(assembly, "Rules", "Effects", 0);

        Validate(assembly, type, "x");

        Assert.Equal(1, Field(assembly, "Rules", "Calls"));
        Assert.Equal(type == "Effect" ? 1 : 0, Field(assembly, "Rules", "Effects"));
    }

    [Fact(DisplayName = "[UC-025] an ErrorMessage replaces the default text and reads {Name} and {Field}; without one "
                        + "the text is '{Name} is not valid'")]
    public void The_message_of_the_bool_form_follows_the_precedence()
    {
        var assembly = FormsBuilt.Value.Assembly;

        Assert.Equal("ContactMail / contactMail is off", Validate(assembly, "Own", "x", "ContactMail"));
        Assert.Equal("Other is not valid", Validate(assembly, "Plain", "x", "Other"));
    }

    [Fact(DisplayName = "[UC-025] the validators of both forms compile without a warning")]
    public void The_forms_compile_clean() => Assert.Empty(FormsBuilt.Value.Findings);

    private const string Ordered = """
        public static class Rules
        {
            public static readonly List<string> Calls = new();
            public static bool A(string? v) { Calls.Add("A"); return false; }
            public static bool B(string? v) { Calls.Add("B"); return false; }
            public static string? T(string? v) { Calls.Add("T"); return "from the text"; }
        }
        public sealed class AB
        {
            [Check(typeof(Rules), nameof(Rules.A), ErrorMessage = "first")]
            [Check(typeof(Rules), nameof(Rules.B), ErrorMessage = "second")] public string? V { get; set; }
        }
        public sealed class BA
        {
            [Check(typeof(Rules), nameof(Rules.B), ErrorMessage = "second")]
            [Check(typeof(Rules), nameof(Rules.A), ErrorMessage = "first")] public string? V { get; set; }
        }
        public sealed class TA
        {
            [Check(typeof(Rules), nameof(Rules.T))]
            [Check(typeof(Rules), nameof(Rules.A))] public string? V { get; set; }
        }
        public sealed class RequiredFirst
        {
            [Required] [Check(typeof(Rules), nameof(Rules.A))] public string? V { get; set; }
        }
        public sealed class CheckFirst
        {
            [Check(typeof(Rules), nameof(Rules.A))] [Required] public string? V { get; set; }
        }
        """;

    private static readonly Lazy<Built> OrderedBuilt = new(() => Build(Ordered));

    [Theory(DisplayName = "[UC-025] two checks on a member and a check beside another rule run in declaration order, "
                          + "and the first refusal ends the evaluation")]
    [InlineData("AB", "x", "first", "A")]
    [InlineData("BA", "x", "second", "B")]
    [InlineData("TA", "x", "from the text", "T")]
    [InlineData("RequiredFirst", null, "V is required", "")]
    [InlineData("RequiredFirst", "x", "V is not valid", "A")]
    [InlineData("CheckFirst", null, "V is not valid", "A")]
    [InlineData("CheckFirst", "x", "V is not valid", "A")]
    public void Rules_run_in_declaration_order(string type, string? value, string answer, string called)
    {
        var assembly = OrderedBuilt.Value.Assembly;
        var calls = (List<string>)Field(assembly, "Rules", "Calls")!;
        calls.Clear();

        Assert.Equal(answer, Validate(assembly, type, value));
        Assert.Equal(called, string.Concat(calls));
    }

    private const string Throwing = """
        public static class Rules
        {
            public static bool Boom(string? v) => throw new InvalidOperationException("MARK-BOOL");
            public static string? BoomText(string? v) => throw new InvalidOperationException("MARK-TEXT");
            public static bool Deref(string v) => v.Length > 0;
        }
        public sealed class BoolBody { [Check(typeof(Rules), nameof(Rules.Boom))] public string? V { get; set; } }
        public sealed class TextBody { [Check(typeof(Rules), nameof(Rules.BoomText))] public string? V { get; set; } }
        public sealed class OptBody
        {
            [Check(typeof(Rules), nameof(Rules.Boom))] public Optional<string> V { get; set; }
        }
        public sealed class NullBody { [Check(typeof(Rules), nameof(Rules.Deref))] public string? V { get; set; } }
        public sealed class Guarded
        {
            [Check(typeof(Rules), nameof(Rules.Deref))] public Optional<string> V { get; set; }
        }
        """;

    private static readonly Lazy<Built> ThrowingBuilt = new(() => Build(Throwing));

    [Theory(DisplayName = "[SEC][UC-025] an exception of the method reaches the caller of the validator, neither "
                          + "turned into a valid value nor into a text: both forms, a wrapper, and a method that "
                          + "cannot take null")]
    [InlineData("BoolBody", "x", typeof(InvalidOperationException), "MARK-BOOL")]
    [InlineData("BoolBody", null, typeof(InvalidOperationException), "MARK-BOOL")]
    [InlineData("TextBody", "x", typeof(InvalidOperationException), "MARK-TEXT")]
    [InlineData("NullBody", null, typeof(NullReferenceException), null)]
    public void An_exception_is_not_caught(string type, string? value, Type exception, string? message)
    {
        var thrown = Assert.Throws(exception, () => Validate(ThrowingBuilt.Value.Assembly, type, value));

        if (message is not null) Assert.Equal(message, thrown.Message);
    }

    [Fact(DisplayName = "[SEC][UC-025] a present value of a wrapper reaches the throwing method, an absent one does "
                        + "not")]
    public void A_wrapper_is_guarded_before_the_method_runs()
    {
        var assembly = ThrowingBuilt.Value.Assembly;

        Assert.Null(Validate(assembly, "OptBody", Optional<string>.Absent));
        Assert.Null(Validate(assembly, "OptBody", Optional<string>.Of(null)));
        Assert.Throws<InvalidOperationException>(() => Validate(assembly, "OptBody", Optional<string>.Of("x")));
        Assert.Null(Validate(assembly, "Guarded", Optional<string>.Of(null)));
        Assert.Null(Validate(assembly, "Guarded", Optional<string>.Of("x")));
    }

    [Fact(DisplayName = "[UC-025] the call is a direct static call on the holder by name, the text form keeps its "
                        + "result in one local, and nothing reflective is written")]
    public void The_call_is_direct()
    {
        var text = GeneratedText.Compact(FormsBuilt.Value.Generated);

        Assert.Contains("if(!global::Probe.Rules.No(d.V!)){return \"V is not valid\";}", text, Ordinal);
        Assert.Contains(
            "{var __checkText = global::Probe.Rules.Refuse(d.V!);if(__checkText != null){return __checkText;}}",
            text, Ordinal);
        Assert.Equal(1, text.Split("Rules.Refuse(").Length - 1);
        string[] reflective =
            ["typeof", "GetMethod", "Invoke", "Delegate", "Func<", "Action<", "Reflection", "dynamic"];
        foreach (var word in reflective) Assert.DoesNotContain(word, text, Ordinal);
    }

    [Fact(DisplayName = "[UC-025] every call sits between the pragma that keeps the warnings of an obsolete method "
                        + "out")]
    public void The_call_is_inside_the_obsolete_pragma()
    {
        var text = GeneratedText.Compact(FormsBuilt.Value.Generated);

        Assert.Contains(
            "#pragma warning disable CS0612,CS0618 if(!global::Probe.Rules.No(d.V!)){return \"V is not valid\";}"
            + "#pragma warning restore CS0612,CS0618", text, Ordinal);
    }

    private const string Spelled = """
        public static class Holder
        {
            [Obsolete] public static bool NoMessage(string? v) => true;
            [Obsolete("old")] public static bool WithMessage(string? v) => true;
            public static bool NotNull(string v) => true;
            public static bool Widened(int? v) => true;
            public static bool Comparable(IComparable v) => true;
            public static bool Items(IEnumerable<string> v) => true;
            public static bool Base(object v) => true;
            public static bool @class(string? v) => true;
            public static string? @event(string? v) => null;
        }
        [Obsolete] public static class OldHolder { public static bool Ok(string? v) => true; }
        public sealed class Many
        {
            [Check(typeof(Holder), "NoMessage")] public string? A { get; set; }
            [Check(typeof(Holder), "WithMessage")] public string? B { get; set; }
            [Check(typeof(Holder), "NotNull")] public string? C { get; set; }
            [Check(typeof(Holder), "Widened")] public int D { get; set; }
            [Check(typeof(Holder), "Comparable")] public int E { get; set; }
            [Check(typeof(Holder), "Items")] public List<string>? F { get; set; }
            [Check(typeof(Holder), "Base")] public Dictionary<string, int>? G { get; set; }
            [Check(typeof(Holder), "class")] public string? H { get; set; }
            [Check(typeof(Holder), "@event")] public string? I { get; set; }
            [Check(typeof(OldHolder), "Ok")] public string? J { get; set; }
            [Check(typeof(Holder), "Items")] public string[]? K { get; set; }
        }
        """;

    private static readonly Lazy<Built> SpelledBuilt = new(() => Build(Spelled));

    [Fact(DisplayName = "[UC-025] an obsolete method (with and without a message), an obsolete holder, a "
                        + "parameter that cannot be null, a widened value, an interface or a base type and a "
                        + "keyword name build without a warning in the generated file")]
    public void A_call_builds_without_a_warning() => Assert.Empty(SpelledBuilt.Value.Findings);

    [Fact(DisplayName = "[UC-025] a keyword method name is written with its @ and runs")]
    public void A_keyword_name_is_escaped()
    {
        var text = GeneratedText.Compact(SpelledBuilt.Value.Generated);

        Assert.Contains("global::Probe.Holder.@class(d.H!)", text, Ordinal);
        Assert.Contains("global::Probe.Holder.@event(d.I!)", text, Ordinal);
        Assert.Null(Validate(SpelledBuilt.Value.Assembly, "Many", "x", "H"));
    }

    private const string Kinds = """
        public static class Rules
        {
            public static int Calls;
            public static bool Any(object? v) { Calls++; return v is not null; }
            public static bool OfGuid(Guid v) { Calls++; return v != Guid.Empty; }
        }
        public class Base
        {
            [Check(nameof(Own))] public string? V { get; set; }
            public static bool Own(string? v) => v is not null;
        }
        public sealed class Derived : Base { }
        public class Generic<T> { [Check(typeof(Rules), nameof(Rules.Any))] public T? V { get; set; } }
        public sealed class OfString : Generic<string> { }
        public sealed class OfGuidBody : Generic<Guid> { }
        public class Typed<T> where T : struct { [Check(typeof(Rules), nameof(Rules.OfGuid))] public T V { get; set; } }
        public sealed class TypedGuid : Typed<Guid> { }
        public sealed class Listed { [Check(typeof(Rules), nameof(Rules.Any))] public List<string>? V { get; set; } }
        """;

    [Fact(DisplayName = "[UC-025] a check on a member inherited from a base class, a record property and a collection "
                        + "runs, and a generic body is called at the closed type that inherits it")]
    public void Members_of_other_kinds_are_called()
    {
        var built = Build(Kinds);
        var assembly = built.Assembly;
        Set(assembly, "Rules", "Calls", 0);

        Assert.Equal("V is not valid", Validate(assembly, "Derived", null));
        Assert.Null(Validate(assembly, "Derived", "x"));
        Assert.Equal("V is not valid", Validate(assembly, "OfString", null));
        Assert.Null(Validate(assembly, "OfString", "x"));
        Assert.Null(Validate(assembly, "OfGuidBody", Guid.NewGuid()));
        Assert.Equal("V is not valid", Validate(assembly, "TypedGuid", Guid.Empty));
        Assert.Null(Validate(assembly, "TypedGuid", Guid.NewGuid()));
        Assert.Equal("V is not valid", Validate(assembly, "Listed", null));
        Assert.Null(Validate(assembly, "Listed", new List<string>()));
        Assert.Equal(7, Field(assembly, "Rules", "Calls"));
        Assert.Empty(built.Findings);
    }

    [Fact(DisplayName = "[UC-025] a generic body whose closed type the method does not accept is refused for that "
                        + "type alone, and the closed type it accepts is called")]
    public void A_closed_type_is_judged_alone()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "CheckClosed_" + Guid.NewGuid().ToString("N"),
            Usings + """
                public static class Rules { public static bool OfGuid(Guid v) => true; }
                public class Typed<T> { [Check(typeof(Rules), nameof(Rules.OfGuid))] public T? V { get; set; } }
                public sealed class TypedGuid : Typed<Guid> { }
                public sealed class TypedText : Typed<string> { }
                """,
            GeneratorCompileHarness.PlatformReferences());

        var run = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());

        var refused = Assert.Single(run.Diagnostics);
        Assert.Equal("APILITE044", refused.Id);
        Assert.Contains("does not accept a value of type 'string?'", refused.GetMessage(), Ordinal);
        var text = GeneratedText.Compact(run.Text(GeneratedFile));
        Assert.Contains("Validate(global::Probe.TypedGuid d)", text, Ordinal);
        Assert.DoesNotContain("TypedText", text, Ordinal);
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] a method hidden by a property that cannot be invoked is still the one "
                        + "called (finding F1 of the L14 review: the build is clean, not an error)")]
    public void A_method_hidden_by_a_plain_property_is_still_called()
    {
        var built = Build("""
            public class Origin { public static int Calls; public static bool Ok(string? v) { Calls++; return true; } }
            public class Hider : Origin { public new static string Ok => "x"; }
            public sealed class Body { [Check(typeof(Hider), nameof(Origin.Ok))] public string? V { get; set; } }
            """);

        Assert.Empty(built.Findings);
        Assert.Null(Validate(built.Assembly, "Body", "x"));
        Assert.Equal(1, Field(built.Assembly, "Origin", "Calls"));
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] a method hidden by a delegate property of a derived holder builds and "
                        + "the call binds the property, which is the finding F1 of the L14 review recorded as it is")]
    public void A_method_hidden_by_a_delegate_property_binds_the_property()
    {
        var built = Build("""
            public class Origin { public static int Calls; public static bool Ok(string? v) { Calls++; return true; } }
            public class Hider : Origin { public new static Func<string?, bool> Ok => v => false; }
            public sealed class Body { [Check(typeof(Hider), nameof(Origin.Ok))] public string? V { get; set; } }
            """);

        Assert.Empty(built.Findings);
        Assert.Equal("V is not valid", Validate(built.Assembly, "Body", "x"));
        Assert.Equal(0, Field(built.Assembly, "Origin", "Calls"));
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] an object parameter for a member that cannot be boxed surfaces as an "
                        + "error of the generated file (finding F2 of the L14 review, recorded for the owner)")]
    public void An_unboxable_member_fails_the_build_loudly()
    {
        var built = Build("""
            public static class Rules { public static bool Any(object? v) => v is not null; }
            public ref struct Body { [Check(typeof(Rules), nameof(Rules.Any))] public Span<char> V { get; set; } }
            """);

        var error = Assert.Single(built.Findings);
        Assert.Equal("CS1503", error.Id);
        Assert.Contains("cannot convert from 'System.Span<char>' to 'object?'", error.GetMessage(), Ordinal);
    }
}
