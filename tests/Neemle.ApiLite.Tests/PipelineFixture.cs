using System.Collections;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;

namespace Neemle.ApiLite.Tests;

// APIL-60 (increment 2, round C1): what the pipeline tests share. A fixture every pipeline of the generators reads,
// the six read stages by name, a driver that tracks steps, and the walk over a run's steps.
internal static class PipelineFixture
{
    // One source for all six pipelines: a controller with a body that carries a rule (controller, OpenAPI, registration
    // and validation reads), an [ApiParam] on a parameter that is no published action (the declaration read finds a
    // problem), and a [McpSchemaConst] property whose value disagrees with the attribute (the constant read states it).
    internal const string Source = """
        using Neemle.ApiLite;
        using System.Threading.Tasks;
        namespace Wire;
        public sealed record Body([property: Neemle.ApiLite.Validation.Required] string Name);
        [ApiController("probe")]
        public sealed class ProbeController
        {
            [Post("")]
            public Task<Outcome<Body>> Echo(Body body) => Task.FromResult(Outcome<Body>.Ok(body));
            [Get("ping")]
            public Task Ping() => Task.CompletedTask;
            public void Hidden([ApiParam("unused")] string value) { }
        }
        public sealed class Payload
        {
            [McpSchemaConst("schema")]
            public string Kind => "wire";
        }
        """;

    // The pipelines: the generator that holds it and the tracked step that reads declarations in it.
    internal static readonly (string Name, Func<IIncrementalGenerator> Generator, string Step)[] Pipelines =
    [
        ("ApiGenerator controllers", () => new ApiGenerator(), ApiGenerator.ReadStep),
        ("ApiGenerator parameter declarations", () => new ApiGenerator(), ApiGenerator.ParameterStep),
        ("OpenApiGenerator", () => new OpenApiGenerator(), OpenApiGenerator.ReadStep),
        ("RegistrationGenerator", () => new RegistrationGenerator(), RegistrationGenerator.ReadStep),
        ("ValidationGenerator", () => new ValidationGenerator(), ValidationGenerator.ReadStep),
        ("McpToolGenerator constants", () => new McpToolGenerator(), McpToolGenerator.ConstantStep),
    ];

    public static IEnumerable<object[]> PipelineRows() => Pipelines.Select((p, i) => new object[] { i });

    internal static readonly BuildProperties StoodDown = new(new Dictionary<string, string>
    {
        ["build_property.ApiLitePreCompile"] = "true",
    });

    internal static CSharpCompilation Compile(string source, string name) =>
        GeneratorCompileHarness.Compile(name, source, GeneratorCompileHarness.ShippedReferences());

    internal static GeneratorDriver Driver(IIncrementalGenerator generator, BuildProperties properties) =>
        CSharpGeneratorDriver.Create(
            new[] { generator.AsSourceGenerator() },
            optionsProvider: properties,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, true));

    // Every step reachable from the output steps of the last run, through each step's inputs.
    internal static List<IncrementalGeneratorRunStep> AllSteps(GeneratorDriver driver)
    {
        var pending = new Stack<IncrementalGeneratorRunStep>(
            driver.GetRunResult().Results.Single().TrackedOutputSteps.Values.SelectMany(s => s));
        var seen = new HashSet<IncrementalGeneratorRunStep>();
        var steps = new List<IncrementalGeneratorRunStep>();
        while (pending.TryPop(out var step))
        {
            if (!seen.Add(step)) continue;
            steps.Add(step);
            foreach (var input in step.Inputs) pending.Push(input.Source);
        }
        return steps;
    }

    // The outputs of the tracked steps with this name in the last run (none when the step left no entry).
    internal static List<(object? Value, IncrementalStepRunReason Reason)> Read(GeneratorDriver driver, string step) =>
        driver.GetRunResult().Results.Single().TrackedSteps.TryGetValue(step, out var steps)
            ? [.. steps.SelectMany(s => s.Outputs)]
            : [];

    internal static string[] Sources(GeneratorDriver driver) =>
        driver.GetRunResult().Results.SelectMany(r => r.GeneratedSources)
            .Select(s => s.HintName + "\n" + s.SourceText)
            .Order(StringComparer.Ordinal).ToArray();

    // The first thing in a pipeline value that no pipeline value may hold, or null. A syntax node or a compilation may
    // be the first stage's value, a collection of those, or the pair a later stage is handed (what Combine builds): the
    // value, or reached from the root through collections and value tuples only. Anywhere else, in a model, a symbol, a
    // semantic model, a compilation, a generator syntax context or a syntax node is a retained reference into a
    // compilation.
    internal static string? Retained(object? value) => Retained(value, true, 0, new HashSet<object>(ReferenceEqualityComparer.Instance));

    private static string? Retained(object? value, bool onPairPath, int depth, HashSet<object> seen)
    {
        if (value is null || depth > 6) return null;
        var type = value.GetType();
        if (type.IsPrimitive || type.IsEnum || value is string || value is Type || value is Location) return null;
        if (value is ISymbol || value is SemanticModel || value is GeneratorAttributeSyntaxContext)
            return type.Name;
        if (value is Compilation or SyntaxNode or SyntaxTree) return onPairPath ? null : type.Name;
        if (!type.IsValueType && !seen.Add(value)) return null;

        var pair = onPairPath && type.IsGenericType && type.FullName!.StartsWith("System.ValueTuple", StringComparison.Ordinal);
        if (value is IEnumerable items)
        {
            // A default ImmutableArray refuses to enumerate: it holds nothing.
            try
            {
                foreach (var item in items)
                    if (Retained(item, onPairPath && IsFrameworkItem(item), depth + 1, seen) is { } found) return found;
            }
            catch (InvalidOperationException)
            {
            }
            return null;
        }
        if (type.Namespace is null || !(type.Namespace.StartsWith("Neemle", StringComparison.Ordinal) || pair || IsNullable(type)
            || type.FullName!.StartsWith("System.ValueTuple", StringComparison.Ordinal)))
            return null;
        foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            if (Retained(field.GetValue(value), pair, depth + 1, seen) is { } found)
                return found;
        return null;
    }

    // An item of a root collection that is a node, a compilation or a pair: what the framework's own stages collect.
    private static bool IsFrameworkItem(object? item) =>
        item is SyntaxNode or Compilation or SyntaxTree
        || item?.GetType().FullName!.StartsWith("System.ValueTuple", StringComparison.Ordinal) == true;

    private static bool IsNullable(Type type) => Nullable.GetUnderlyingType(type) is not null;
}
