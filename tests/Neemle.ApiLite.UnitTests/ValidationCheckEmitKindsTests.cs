using System.Reflection;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationCheckEmitKindsTests
{
    private const string Usings =
        "using System;\nusing System.Collections.Generic;\nusing Neemle.ApiLite;\nusing Neemle.ApiLite.Validation;\n"
        + "namespace Probe;\n";

    private const string GeneratedFile = "ApiLite.Validators.g.cs";

    private sealed record Built(Assembly Assembly, string Generated, Diagnostic[] Findings);

    private static Built Build(string declarations)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "CheckKinds_" + Guid.NewGuid().ToString("N"), Usings + declarations,
            GeneratorCompileHarness.PlatformReferences());
        var run = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
        Assert.Empty(run.Diagnostics);
        var findings = run.Output.GetDiagnostics()
            .Where(d => d.Severity is DiagnosticSeverity.Warning or DiagnosticSeverity.Error
                && d.Location.SourceTree?.FilePath.EndsWith(GeneratedFile, Ordinal) == true)
            .ToArray();
        var broken = findings.Any(f => f.Severity == DiagnosticSeverity.Error);
        return new Built(
            broken ? null! : GeneratorCompileHarness.EmitAndLoad(run), run.Text(GeneratedFile), findings);
    }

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
        return (string?)validate.Invoke(null, [body]);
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

    private const string Twice = """
        public static class Rules
        {
            public static int Calls;
            public static bool No(string? v) { Calls++; return false; }
        }
        public sealed class Repeated
        {
            [Check(typeof(Rules), nameof(Rules.No))]
            [Check(typeof(Rules), nameof(Rules.No))] public string? V { get; set; }
        }
        public sealed class Distinct
        {
            [Check(typeof(Rules), nameof(Rules.No))]
            [Check(typeof(Rules), nameof(Rules.No), ErrorMessage = "{Name} again")] public string? V { get; set; }
        }
        """;

    [Fact(DisplayName = "[UC-025] the same check written twice is one rule and one call; a second text makes a "
                        + "second rule, and the first refusal ends the evaluation")]
    public void A_repeated_attribute_is_one_rule()
    {
        var built = Build(Twice);
        Set(built.Assembly, "Rules", "Calls", 0);

        Assert.Equal("V is not valid", Validate(built.Assembly, "Repeated", "x"));
        Assert.Equal(1, Field(built.Assembly, "Rules", "Calls"));
        Set(built.Assembly, "Rules", "Calls", 0);
        Assert.Equal("V is not valid", Validate(built.Assembly, "Distinct", "x"));
        Assert.Equal(1, Field(built.Assembly, "Rules", "Calls"));
    }
}
