using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class ValidationNestedFixture
{
    internal const string Generated = "ApiLite.Validators.g.cs";

    internal const string Usings =
        "using System;\nusing System.Collections.Generic;\nusing Neemle.ApiLite;\nusing Neemle.ApiLite.Validation;\n"
        + "namespace Probe;\n";

    internal const string Self = """
        public sealed class A { [Required] public string? Name { get; set; } [Valid] public A? Next { get; set; } }
        """;

    internal static (Built Built, Assembly Assembly) Loaded(string declarations)
    {
        var built = ValidationWatchdog.RunWithWatchdog(() => Build(declarations));
        return (built, ValidationWatchdog.RunWithWatchdog(built.Load));
    }

    internal static GeneratorDriver ValidationDriver() => CSharpGeneratorDriver.Create(
        [new ValidationGenerator().AsSourceGenerator()],
        optionsProvider: BuildProperties.None,
        driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, true));

    internal static void AllAreCycles(IEnumerable<Diagnostic> found) =>
        Assert.All(found, d => Assert.Equal("APILITE045", d.Id));

    internal sealed record Built(CSharpCompilation Source, GeneratorCompileHarness.Outcome Run)
    {
        internal string Text => Run.Text(Generated);

        internal Assembly Load() => GeneratorCompileHarness.EmitAndLoad(Run);

        internal Diagnostic[] Findings(string id) => [.. Run.Diagnostics.Where(d => d.Id == id)];
    }

    internal static Built Build(string declarations)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Nested_" + Guid.NewGuid().ToString("N"), Usings + declarations,
            GeneratorCompileHarness.PlatformReferences());
        return new Built(compilation, GeneratorCompileHarness.Run(compilation, new ValidationGenerator()));
    }

    internal static object New(Assembly assembly, string type, params (string Member, object? Value)[] values)
    {
        var clr = assembly.GetType("Probe." + type)!;
        var made = Activator.CreateInstance(clr)!;
        foreach (var (member, value) in values) clr.GetProperty(member)!.SetValue(made, value);
        return made;
    }

    internal static object Wrap(Assembly assembly, string type, object? inner, bool present = true) =>
        Wrap(assembly.GetType("Probe." + type)!, inner, present);

    internal static object Wrap(Type element, object? inner, bool present = true)
    {
        var closed = typeof(Optional<>).MakeGenericType(element);
        return present ? closed.GetMethod("Of")!.Invoke(null, [inner])! : closed.GetProperty("Absent")!.GetValue(null)!;
    }

    internal static string? One(Assembly assembly, object instance) => Call(assembly, instance, []);

    internal static string? Two(Assembly assembly, object instance, string path) => Call(assembly, instance, [path]);

    private static string? Call(Assembly assembly, object instance, object[] extra)
    {
        var kinds = new[] { instance.GetType() }.Concat(extra.Select(_ => typeof(string))).ToArray();
        var method = assembly.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!.GetMethod("Validate", kinds)!;
        try
        {
            return (string?)method.Invoke(null, [instance, .. extra]);
        }
        catch (TargetInvocationException thrown)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(thrown.InnerException!).Throw();
            throw;
        }
    }

    internal static bool HasTwoArgument(Assembly assembly, string type) =>
        assembly.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!
            .GetMethod("Validate", [assembly.GetType("Probe." + type)!, typeof(string)]) is not null;
}
