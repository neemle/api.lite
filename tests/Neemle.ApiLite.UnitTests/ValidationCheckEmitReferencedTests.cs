using System.Reflection;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationCheckEmitReferencedTests
{
    private const string Library = """
        using System;
        using Neemle.ApiLite.Validation;
        namespace Lib;
        public static class Rules
        {
            public static int Calls;
            public static bool No(string? v) { Calls++; return false; }
            public static bool Any(object? v) { Calls++; return v is not null; }
            [Obsolete("old")] public static bool Old(string? v) { Calls++; return false; }
            [Obsolete] public static string? OldText(string? v) { Calls++; return "old text"; }
        }
        public class RemoteBase
        {
            [Check(typeof(Rules), "No")] public string? A { get; set; }
            [Check("Own")] public string? B { get; set; }
            public static bool Own(string? v) { Rules.Calls++; return false; }
        }
        public class RemoteGeneric<T> { [Check(typeof(Rules), "Any")] public T? V { get; set; } }
        """;

    private const string Consumer = """
        using System;
        using Neemle.ApiLite.Validation;
        namespace Probe;
        public sealed class Heir : Lib.RemoteBase { }
        public sealed class OfGuid : Lib.RemoteGeneric<Guid> { }
        public sealed class OfText : Lib.RemoteGeneric<string> { }
        public sealed class OldBool { [Check(typeof(Lib.Rules), "Old")] public string? V { get; set; } }
        public sealed class OldText { [Check(typeof(Lib.Rules), "OldText")] public string? V { get; set; } }
        """;

    private sealed record Built(Assembly Library, Assembly Consumer, string Generated, Diagnostic[] Findings);

    private static readonly Lazy<Built> Both = new(() =>
    {
        var references = GeneratorCompileHarness.PlatformReferences();
        var library = GeneratorCompileHarness.Compile(
            "EmitLib_" + Guid.NewGuid().ToString("N"), Library, references, uniqueName: false);
        using var stream = new MemoryStream();
        Assert.True(library.Emit(stream).Success);
        var image = stream.ToArray();
        var consumer = GeneratorCompileHarness.Compile(
            "EmitUse_" + Guid.NewGuid().ToString("N"), Consumer,
            [.. references, MetadataReference.CreateFromImage(image)]);
        var run = GeneratorCompileHarness.Run(consumer, new ValidationGenerator());
        Assert.Empty(run.Diagnostics);
        var findings = run.Output.GetDiagnostics()
            .Where(d => d.Severity is DiagnosticSeverity.Warning or DiagnosticSeverity.Error
                && d.Location.SourceTree?.FilePath.EndsWith("ApiLite.Validators.g.cs", Ordinal) == true)
            .ToArray();
        var loaded = Assembly.Load(image);
        ResolveEventHandler resolve = (_, e) => e.Name!.StartsWith(loaded.GetName().Name!, Ordinal) ? loaded : null;
        AppDomain.CurrentDomain.AssemblyResolve += resolve;
        return new Built(
            loaded, GeneratorCompileHarness.EmitAndLoad(run), run.Text("ApiLite.Validators.g.cs"), findings);
    });

    private static string? Validate(string type, string member, object? value)
    {
        var clr = Both.Value.Consumer.GetType("Probe." + type)!;
        var body = Activator.CreateInstance(clr)!;
        clr.GetProperty(member)!.SetValue(body, value);
        var validation = Both.Value.Consumer.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!;
        return (string?)validation.GetMethod("Validate", [clr])!.Invoke(null, [body]);
    }

    private static int Calls() =>
        (int)Both.Value.Library.GetType("Lib.Rules")!.GetField("Calls")!.GetValue(null)!;

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] a rule written in a referenced assembly on a member the heir inherits "
                        + "is called on the holder of that assembly, in declaration order, one call each")]
    public void A_rule_of_a_referenced_base_is_called()
    {
        var before = Calls();

        Assert.Equal("A is not valid", Validate("Heir", "A", "x"));
        Assert.Equal(before + 1, Calls());
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] a method named by the base without a holder is called on the base, "
                        + "not on the heir")]
    public void The_base_is_the_holder_of_its_own_method()
    {
        var text = GeneratedText.Compact(Both.Value.Generated);

        Assert.Contains("global::Lib.RemoteBase.Own(d.B!)", text, Ordinal);
        Assert.Contains("global::Lib.Rules.No(d.A!)", text, Ordinal);
        Assert.DoesNotContain("Probe.Heir.Own", text, Ordinal);
    }

    [Theory(DisplayName = "[UC-025] [SEC][UC-028] a generic body of a referenced assembly is called at the closed type "
                          + "that inherits it, with a value of that type")]
    [InlineData("OfGuid", "00000000-0000-0000-0000-000000000000", null)]
    [InlineData("OfGuid", "0b4f8c55-2d1c-4c7a-9a35-6f2f9d2a7e11", null)]
    [InlineData("OfText", null, "V is not valid")]
    [InlineData("OfText", "x", null)]
    public void A_referenced_generic_body_is_called_at_the_closed_type(string type, string? value, string? answer)
    {
        object? typed = type == "OfGuid" ? Guid.Parse(value!) : value;
        var before = Calls();

        Assert.Equal(answer, Validate(type, "V", typed));
        Assert.Equal(before + 1, Calls());
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] obsolete methods of a referenced assembly, with and without a message, "
                        + "are called and the generated file builds without a warning")]
    public void An_obsolete_method_of_a_referenced_assembly_builds_clean()
    {
        Assert.Empty(Both.Value.Findings);
        Assert.Equal("V is not valid", Validate("OldBool", "V", "x"));
        Assert.Equal("old text", Validate("OldText", "V", "x"));
    }
}
