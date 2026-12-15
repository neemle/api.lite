using System.Reflection;
using System.Reflection.Emit;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Validation;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationCheckHostileNameTests
{
    private const string Usings =
        "using System;\nusing Neemle.ApiLite;\nusing Neemle.ApiLite.Validation;\nnamespace Probe;\n";

    private const string GeneratedFile = "ApiLite.Validators.g.cs";

    private static readonly ConstructorInfo CheckOf = typeof(CheckAttribute).GetConstructor([typeof(string)])!;

    private static byte[] Image(Action<ModuleBuilder> define)
    {
        var assembly = new PersistedAssemblyBuilder(
            new AssemblyName("Hostile_" + Guid.NewGuid().ToString("N")), typeof(object).Assembly);
        define(assembly.DefineDynamicModule("Hostile"));
        using var stream = new MemoryStream();
        assembly.Save(stream);
        return stream.ToArray();
    }

    private static TypeBuilder Holder(ModuleBuilder module, string name, Type? parent = null)
    {
        var type = module.DefineType(
            name, TypeAttributes.Public | TypeAttributes.Class, parent ?? typeof(object));
        type.DefineDefaultConstructor(MethodAttributes.Public);
        return type;
    }

    private static void Predicate(TypeBuilder type, string name, bool answer, bool instance = false)
    {
        var attributes = instance ? MethodAttributes.Public : MethodAttributes.Public | MethodAttributes.Static;
        var il = type.DefineMethod(name, attributes, typeof(bool), [typeof(string)]).GetILGenerator();
        il.Emit(answer ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ret);
    }

    private static void Property(TypeBuilder type, string check)
    {
        const MethodAttributes Accessor =
            MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig;
        var field = type.DefineField("v", typeof(string), FieldAttributes.Private);
        var get = type.DefineMethod("get_V", Accessor, typeof(string), Type.EmptyTypes);
        var read = get.GetILGenerator();
        read.Emit(OpCodes.Ldarg_0);
        read.Emit(OpCodes.Ldfld, field);
        read.Emit(OpCodes.Ret);
        var set = type.DefineMethod("set_V", Accessor, typeof(void), [typeof(string)]);
        var write = set.GetILGenerator();
        write.Emit(OpCodes.Ldarg_0);
        write.Emit(OpCodes.Ldarg_1);
        write.Emit(OpCodes.Stfld, field);
        write.Emit(OpCodes.Ret);
        var property = type.DefineProperty("V", PropertyAttributes.None, typeof(string), null);
        property.SetGetMethod(get);
        property.SetSetMethod(set);
        property.SetCustomAttribute(new CustomAttributeBuilder(CheckOf, [check]));
    }

    private static GeneratorCompileHarness.Outcome Run(string declarations, byte[] image)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Hostile_" + Guid.NewGuid().ToString("N"), Usings + declarations,
            [.. GeneratorCompileHarness.PlatformReferences(), MetadataReference.CreateFromImage(image)]);
        return GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
    }

    private static Diagnostic Refused(GeneratorCompileHarness.Outcome run)
    {
        var refusal = Assert.Single(run.Diagnostics);
        Assert.Equal("APILITE044", refusal.Id);
        Assert.Equal(DiagnosticSeverity.Error, refusal.Severity);
        Assert.Equal("", run.Text(GeneratedFile));
        return refusal;
    }

    [Theory(DisplayName = "[SEC][UC-025] a method name that is no C# identifier is refused with a remedy, and no text "
                          + "of it is written")]
    [InlineData("Ok; Evil()")]
    [InlineData("A.B")]
    [InlineData("a b")]
    [InlineData("1x")]
    [InlineData("Ok\u200B")]
    [InlineData("Ok\"//")]
    [InlineData("a\tb")]
    [InlineData("a\\b")]
    [InlineData("Ok\uD83D\uDE00")]
    [InlineData("a\nERROR: fake line")]
    public void A_name_that_is_no_identifier_is_refused(string name)
    {
        var image = Image(module =>
        {
            var rules = Holder(module, "Lib.Rules");
            Predicate(rules, "Ok", true);
            Predicate(rules, name, false);
            rules.CreateType();
        });
        var literal = string.Concat(name.Select(character => $"\\u{(int)character:x4}"));

        var run = Run(
            $"public sealed class Body {{ [Check(typeof(Lib.Rules), \"{literal}\")] "
            + "public string? V { get; set; } }",
            image);

        var message = Refused(run).GetMessage();
        Assert.Contains(
            "is not a C# identifier, so the generated code cannot call the method by name", message, Ordinal);
        Assert.Contains(
            "Declare 'static bool M(T)' or 'static string? M(T)' in source on a type of this", message, Ordinal);
        Assert.Contains("Check(typeof(YourType), nameof(YourType.Method))", message, Ordinal);
        Assert.DoesNotContain(message, character =>
            char.IsControl(character)
            || char.GetUnicodeCategory(character) == System.Globalization.UnicodeCategory.Format);
    }

    [Theory(DisplayName = "[SEC][UC-025] a holder named by a referenced assembly with a name that is no type name, or "
                          + "nested more than 256 levels, is refused where the attribute is written in that assembly")]
    [InlineData("Lib.Ev il")]
    [InlineData("Lib.Evil;")]
    [InlineData("Lib.Evil\u200B")]
    [InlineData("Li b.Evil")]
    public void A_holder_that_is_no_type_name_is_refused(string holder)
    {
        var image = Image(module =>
        {
            var evil = Holder(module, holder);
            Predicate(evil, "Ok", true);
            Property(evil, "Ok");
            evil.CreateType();
            Holder(module, "Lib.Mid", evil).CreateType();
        });

        var run = Run("public sealed class Heir : Lib.Mid { }", image);

        var message = Refused(run).GetMessage();
        Assert.Contains("is not named by C# identifiers", message, Ordinal);
        Assert.Contains("The attribute is written in the referenced assembly 'Hostile_", message, Ordinal);
        Assert.Contains("so it can only be fixed there", message, Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-025] a name that is no identifier is refused as one even when the method has another "
                        + "fault, so the text of the name is escaped in the one message")]
    public void The_spelling_is_judged_before_the_other_faults()
    {
        var image = Image(module =>
        {
            var rules = Holder(module, "Lib.Rules");
            Predicate(rules, "a\nb", true, instance: true);
            rules.CreateType();
        });

        var run = Run(
            "public sealed class Body { [Check(typeof(Lib.Rules), \"a\\nb\")] public string? V { get; set; } }", image);

        var message = Refused(run).GetMessage();
        Assert.Contains("the method name \"a\\u000ab\" is not a C# identifier", message, Ordinal);
        Assert.DoesNotContain("instance method", message, Ordinal);
        Assert.DoesNotContain('\n', message);
    }

    [Fact(DisplayName = "[SEC][UC-025] a method name that is no identifier, written by a referenced assembly on its "
                        + "own member, is refused with the remedy that it can only be fixed there")]
    public void A_hostile_method_of_a_referenced_attribute_is_fixed_there()
    {
        var image = Image(module =>
        {
            var evil = Holder(module, "Lib.Evil");
            Predicate(evil, "a b", true);
            Property(evil, "a b");
            evil.CreateType();
        });

        var run = Run("public sealed class Heir : Lib.Evil { }", image);

        var message = Refused(run).GetMessage();
        Assert.Contains("the method name \"a b\" is not a C# identifier", message, Ordinal);
        Assert.Contains("The attribute is written in the referenced assembly 'Hostile_", message, Ordinal);
        Assert.DoesNotContain("YourType", message, Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-025] a method of that kind inherited by a holder of this assembly is refused with "
                        + "the remedy of this assembly, and the remedy builds with the reference still present")]
    public void An_inherited_hostile_name_is_refused_and_the_advised_remedy_builds()
    {
        var image = Image(module =>
        {
            var rules = Holder(module, "Lib.Rules");
            Predicate(rules, "a b", true);
            rules.CreateType();
        });

        var refused = Run(
            "public class Mine : Lib.Rules { } "
            + "public sealed class Body { [Check(typeof(Mine), \"a b\")] public string? V { get; set; } }",
            image);
        var remedied = Run(
            "public static class Mine { public static bool Ok(string? v) => true; } "
            + "public sealed class Body { [Check(typeof(Mine), nameof(Mine.Ok))] public string? V { get; set; } }",
            image);

        var message = Refused(refused).GetMessage();
        Assert.Contains("the method name \"a b\" is not a C# identifier", message, Ordinal);
        Assert.Contains("name it with Check(typeof(YourType), nameof(YourType.Method))", message, Ordinal);
        Assert.Empty(remedied.Diagnostics);
        Assert.Empty(remedied.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Contains("global::Probe.Mine.Ok(d.V!)", GeneratedText.Compact(remedied.Text(GeneratedFile)), Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-025] a holder nested deeper than the limit of 256 names is refused, one inside it is "
                        + "called, and the walk stops at the limit")]
    public void A_deep_holder_is_refused_at_the_limit()
    {
        string Space(int depth) => string.Join(".", Enumerable.Repeat("n", depth));
        var image = Image(module =>
        {
            foreach (var depth in new[] { 255, 300 })
            {
                var rules = Holder(module, Space(depth) + ".Rules");
                Predicate(rules, "Ok", true);
                rules.CreateType();
            }
        });

        var accepted = Run(
            $"public sealed class Body {{ [Check(typeof({Space(255)}.Rules), \"Ok\")] "
            + "public string? V { get; set; } }",
            image);
        var refused = Run(
            $"public sealed class Body {{ [Check(typeof({Space(300)}.Rules), \"Ok\")] "
            + "public string? V { get; set; } }",
            image);

        Assert.Empty(accepted.Diagnostics);
        Assert.Contains("Validate(global::Probe.Body d)", GeneratedText.Compact(accepted.Text(GeneratedFile)), Ordinal);
        var message = Refused(refused).GetMessage();
        Assert.Contains("is not named by C# identifiers (or is nested more than 256 levels deep)", message, Ordinal);
        Assert.Contains("n.n....\" is not named", message, Ordinal);
        Assert.DoesNotContain(Space(100), message, Ordinal);
    }

    [Fact(DisplayName = "[UC-025] a name of the same image that is an identifier, a keyword included, resolves "
                        + "and the call runs against the referenced assembly")]
    public void An_identifier_of_the_image_is_called()
    {
        var image = Image(module =>
        {
            var rules = Holder(module, "Lib.Rules");
            Predicate(rules, "Ok", true);
            Predicate(rules, "event", false);
            rules.CreateType();
        });
        var run = Run(
            "public sealed class Body { [Check(typeof(Lib.Rules), \"Ok\")] [Check(typeof(Lib.Rules), \"event\")] "
            + "public string? V { get; set; } }",
            image);

        Assert.Empty(run.Diagnostics);
        Assert.Equal("V is not valid", Validated(run, image));
    }

    private static string? Validated(GeneratorCompileHarness.Outcome run, byte[] image)
    {
        var loaded = Assembly.Load(image);
        ResolveEventHandler resolve = (_, e) => e.Name!.StartsWith(loaded.GetName().Name!, Ordinal) ? loaded : null;
        AppDomain.CurrentDomain.AssemblyResolve += resolve;
        try
        {
            var body = GeneratorCompileHarness.EmitAndLoad(run);
            var type = body.GetType("Probe.Body")!;
            var validation = body.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!;
            return (string?)validation.GetMethod("Validate", [type])!.Invoke(null, [Activator.CreateInstance(type)!]);
        }
        finally
        {
            AppDomain.CurrentDomain.AssemblyResolve -= resolve;
        }
    }
}
