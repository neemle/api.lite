using System.Collections;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Validation;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationItemsTests
{
    private const string SourcePath = "/proj/Probe.cs";

    private const string Usings =
        "using System;\nusing System.Collections.Generic;\nusing System.Collections.Immutable;\n"
        + "using Neemle.ApiLite;\nusing Neemle.ApiLite.Validation;\nnamespace Probe;\n";

    private const string Validators = "Neemle.ApiLite.Validation.GeneratedValidation";

    private const string Taken = "T[], List<T>, IReadOnlyList<T> and IReadOnlyCollection<T>";

    private const string TypeAdvice = "Give the member a type the attribute takes, or remove the attribute.";

    private const string ArgumentAdvice = "Change what the attribute is written with, or remove the attribute.";

    private const string Few = "V must have at least 2 items";

    private const string Many = "V must have at most 3 items";

    internal static GeneratorCompileHarness.Outcome Generate(
        string declarations, GeneratorCompileHarness.Uncompilable? doesNotCompile = null)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationItems_" + Guid.NewGuid().ToString("N"),
            [GeneratorCompileHarness.Parse(Usings + declarations, path: SourcePath)],
            GeneratorCompileHarness.PlatformReferences(), doesNotCompile: doesNotCompile);
        return GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
    }

    internal static (Assembly Assembly, string Generated) Build(string declarations)
    {
        var outcome = Generate(declarations);
        Assert.Empty(outcome.Diagnostics);
        return (GeneratorCompileHarness.EmitAndLoad(outcome),
            GeneratorCompileHarness.Flat(outcome.Text("ApiLite.Validators.g.cs")));
    }

    internal static string? Validate(Assembly assembly, string typeName, object? value)
    {
        var type = assembly.GetType("Probe." + typeName)!;
        var body = Activator.CreateInstance(type)!;
        type.GetProperty("V")!.SetValue(body, value);
        var validate = assembly.GetType(Validators)!.GetMethod("Validate", [type])!;
        return (string?)validate.Invoke(null, [body]);
    }

    internal static int[] Items(int count) => [.. Enumerable.Range(0, count)];

    private static string[] Messages(GeneratorCompileHarness.Outcome outcome) =>
        [.. outcome.Diagnostics.Select(d => d.Id + " " + d.GetMessage()).Order(StringComparer.Ordinal)];

    private static string At(GeneratorCompileHarness.Outcome outcome, Diagnostic diagnostic) => outcome.Output
        .SyntaxTrees.Single(tree => tree.FilePath == SourcePath).GetText().ToString(diagnostic.Location.SourceSpan);

    private const string Accepted = """
        public sealed class Arr { [MinItems(2), MaxItems(3)] public int[]? V { get; set; } }
        public sealed class Listed { [MinItems(2), MaxItems(3)] public List<int>? V { get; set; } }
        public sealed class ReadList { [MinItems(2), MaxItems(3)] public IReadOnlyList<int>? V { get; set; } }
        public sealed class ReadBag { [MinItems(2), MaxItems(3)] public IReadOnlyCollection<int>? V { get; set; } }
        public sealed class Bare { [MinItems(2), MaxItems(3)] public int[] V { get; set; } = []; }
        """;

    private static readonly Lazy<(Assembly Assembly, string Generated)> Shapes = new(() => Build(Accepted));

    public static TheoryData<string, int, string?> Bounds()
    {
        var rows = new TheoryData<string, int, string?>();
        foreach (var type in new[] { "Arr", "Listed", "ReadList", "ReadBag", "Bare" })
        {
            rows.Add(type, 0, Few);
            rows.Add(type, 1, Few);
            rows.Add(type, 2, null);
            rows.Add(type, 3, null);
            rows.Add(type, 4, Many);
        }

        return rows;
    }

    [Theory(DisplayName = "[UC-025] each accepted type is checked at n-1, n and n+1 of both bounds, and empty")]
    [MemberData(nameof(Bounds))]
    public void Each_accepted_type_is_checked_at_its_bounds(string type, int count, string? expected)
    {
        object value = type == "Listed" ? Items(count).ToList() : Items(count);

        Assert.Equal(expected, Validate(Shapes.Value.Assembly, type, value));
    }

    [Theory(DisplayName = "[UC-025] a null collection passes on each accepted type")]
    [InlineData("Arr")]
    [InlineData("Listed")]
    [InlineData("ReadList")]
    [InlineData("ReadBag")]
    [InlineData("Bare")]
    public void A_null_collection_passes(string type) =>
        Assert.Null(Validate(Shapes.Value.Assembly, type, null));

    [Fact(DisplayName = "[SEC][UC-025] the emitted check reads Length or Count and never walks the collection")]
    public void The_emitted_check_reads_the_size_only()
    {
        var generated = Shapes.Value.Generated;

        Assert.Contains("if (d.V?.Length < 2)", generated, Ordinal);
        Assert.Contains("if (d.V?.Length > 3)", generated, Ordinal);
        Assert.Contains("if (d.V?.Count < 2)", generated, Ordinal);
        Assert.Contains("if (d.V?.Count > 3)", generated, Ordinal);
        foreach (var forbidden in new[] { "Linq", "Enumerable", "foreach", "GetEnumerator", "typeof(",
                     "System.Reflection", "dynamic", "(object)" })
            Assert.DoesNotContain(forbidden, generated, Ordinal);
    }

    private sealed class Unwalkable(int count) : IReadOnlyList<int>
    {
        public int Count => count;

        public int this[int index] => throw new InvalidOperationException("indexed");

        public IEnumerator<int> GetEnumerator() => throw new InvalidOperationException("enumerated");

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Theory(DisplayName = "[SEC][UC-025] a collection that cannot be walked is judged by its Count alone")]
    [InlineData("ReadList", 1, Few)]
    [InlineData("ReadList", 2, null)]
    [InlineData("ReadList", 4, Many)]
    [InlineData("ReadBag", 1, Few)]
    [InlineData("ReadBag", 3, null)]
    [InlineData("ReadBag", int.MaxValue, Many)]
    public void A_collection_that_cannot_be_walked_is_judged_by_count(string type, int count, string? expected) =>
        Assert.Equal(expected, Validate(Shapes.Value.Assembly, type, new Unwalkable(count)));

    [Fact(DisplayName = "[UC-025] each bound stands alone, zero is a bound, and equal bounds are one size")]
    public void Each_bound_stands_alone()
    {
        var (assembly, _) = Build("""
            public sealed class Least { [MinItems(1)] public List<string>? V { get; set; } }
            public sealed class Most { [MaxItems(0)] public List<string>? V { get; set; } }
            public sealed class Zero { [MinItems(0)] public string[]? V { get; set; } }
            public sealed class Exact { [MinItems(2), MaxItems(2)] public int[]? V { get; set; } }
            """);

        Assert.Equal("V must have at least 1 items", Validate(assembly, "Least", new List<string>()));
        Assert.Null(Validate(assembly, "Least", new List<string> { "a" }));
        Assert.Null(Validate(assembly, "Most", new List<string>()));
        Assert.Equal("V must have at most 0 items", Validate(assembly, "Most", new List<string> { "a" }));
        Assert.Null(Validate(assembly, "Zero", System.Array.Empty<string>()));
        Assert.Equal("V must have at least 2 items", Validate(assembly, "Exact", Items(1)));
        Assert.Null(Validate(assembly, "Exact", Items(2)));
        Assert.Equal("V must have at most 2 items", Validate(assembly, "Exact", Items(3)));
    }

    [Fact(DisplayName = "[UC-025] the registry holds the two rows: tokens, codes, templates, strictness, keywords")]
    public void The_registry_rows()
    {
        var least = ValidationKinds.MinItems;
        var most = ValidationKinds.MaxItems;

        Assert.Equal(13, ValidationKinds.All.Count);
        Assert.Equal([least, most], ValidationKinds.All.Skip(8).Take(2));
        Assert.Equal(
            ("Neemle.ApiLite.Validation.MinItemsAttribute", "minItems", "minItems",
                "{Name} must have at least {Min} items", true),
            (least.MetadataName, least.Kind, least.Code, least.Template, least.Strict));
        Assert.Equal(
            ("Neemle.ApiLite.Validation.MaxItemsAttribute", "maxItems", "maxItems",
                "{Name} must have at most {Max} items", true),
            (most.MetadataName, most.Kind, most.Code, most.Template, most.Strict));
        Assert.Equal(("minItems", "maxItems"), (least.SchemaKeyword, most.SchemaKeyword));
        Assert.Equal(TemplatePlaceholder.Name | TemplatePlaceholder.Field | TemplatePlaceholder.Min, least.Allowed);
        Assert.Equal(TemplatePlaceholder.Name | TemplatePlaceholder.Field | TemplatePlaceholder.Max, most.Allowed);
        Assert.Equal((Taken, Taken), (least.AcceptedTypes, most.AcceptedTypes));
        Assert.True(least.SeesInner);
        Assert.True(most.SeesInner);
    }

    [Theory(DisplayName = "[UC-025] each attribute takes one int and has a settable ErrorMessage and Code")]
    [InlineData(typeof(MinItemsAttribute))]
    [InlineData(typeof(MaxItemsAttribute))]
    public void The_attribute_surface(Type attribute)
    {
        var constructor = Assert.Single(attribute.GetConstructors());
        var made = constructor.Invoke([3]);
        attribute.GetProperty("ErrorMessage")!.SetValue(made, "text");
        attribute.GetProperty("Code")!.SetValue(made, "code");

        Assert.Equal(typeof(int), Assert.Single(constructor.GetParameters()).ParameterType);
        Assert.Equal("text", attribute.GetProperty("ErrorMessage")!.GetValue(made));
        Assert.Equal("code", attribute.GetProperty("Code")!.GetValue(made));
        Assert.True(attribute.IsSealed);
        Assert.Equal(
            AttributeTargets.Property | AttributeTargets.Parameter,
            attribute.GetCustomAttribute<AttributeUsageAttribute>()!.ValidOn);
    }

    [Fact(DisplayName = "[UC-025] the two attributes are constructed and read in the unit stage")]
    public void The_two_attributes_are_constructed_directly()
    {
        var least = new MinItemsAttribute(1) { ErrorMessage = "few", Code = "a" };
        var most = new MaxItemsAttribute(2) { ErrorMessage = "many", Code = "b" };

        Assert.Equal(("few", "a", "many", "b"), (least.ErrorMessage, least.Code, most.ErrorMessage, most.Code));
    }

    [Theory(DisplayName = "[SEC][UC-025] a member of any other type is one Error per attribute and has no rule")]
    [InlineData("string")]
    [InlineData("string?")]
    [InlineData("Dictionary<string, int>")]
    [InlineData("IReadOnlyDictionary<string, int>")]
    [InlineData("IDictionary<string, int>")]
    [InlineData("IEnumerable<int>")]
    [InlineData("ICollection<int>")]
    [InlineData("IList<int>")]
    [InlineData("HashSet<int>")]
    [InlineData("ImmutableArray<int>")]
    [InlineData("IAsyncEnumerable<int>")]
    [InlineData("int[,]")]
    [InlineData("int")]
    [InlineData("int?")]
    [InlineData("object")]
    [InlineData("Derived")]
    [InlineData("Clearable<int>")]
    [InlineData("Optional<string>")]
    [InlineData("Optional<HashSet<int>>")]
    public void Any_other_type_is_refused(string type)
    {
        var outcome = Generate($$"""
            public sealed class Derived : List<int> { }
            public sealed class Body { [MinItems(1), MaxItems(2)] public {{type}} V { get; set; } = default!; }
            """);

        var messages = Messages(outcome);

        Assert.Equal(2, messages.Length);
        Assert.All(messages, m => Assert.StartsWith("APILITE042 ", m, Ordinal));
        Assert.All(messages, m => Assert.Contains("it takes " + Taken + ". The rule is not emitted. " + TypeAdvice,
            m, Ordinal));
        Assert.Contains(messages, m => m.Contains("The [MinItems] on 'V'", Ordinal));
        Assert.Contains(messages, m => m.Contains("The [MaxItems] on 'V'", Ordinal));
        Assert.Empty(outcome.Text("ApiLite.Validators.g.cs"));
    }

    [Theory(DisplayName = "[SEC][UC-025] a negative bound is one Error naming the bound")]
    [InlineData("MinItems(-1)", "MinItems", "-1")]
    [InlineData("MaxItems(-1)", "MaxItems", "-1")]
    [InlineData("MinItems(int.MinValue)", "MinItems", "-2147483648")]
    [InlineData("MaxItems(int.MinValue)", "MaxItems", "-2147483648")]
    public void A_negative_bound_is_refused(string written, string attribute, string bound)
    {
        var outcome = Generate($$"""public sealed class Body { [{{written}}] public List<int>? V { get; set; } }""");

        var diagnostic = Assert.Single(outcome.Diagnostics);
        Assert.Equal(("APILITE042", DiagnosticSeverity.Error), (diagnostic.Id, diagnostic.Severity));
        Assert.Equal(
            $"The [{attribute}] on 'V' cannot check a member of type 'List<int>?': it takes a bound of 0 or more "
            + $"({bound} is not). The rule is not emitted. {ArgumentAdvice}",
            diagnostic.GetMessage());
        Assert.Equal(written, At(outcome, diagnostic));
    }

    [Theory(DisplayName = "[SEC][UC-025] a MinItems above the MaxItems of the same member is one Error at MaxItems")]
    [InlineData("int[]")]
    [InlineData("List<int>")]
    [InlineData("IReadOnlyList<int>")]
    [InlineData("IReadOnlyCollection<int>")]
    [InlineData("Optional<List<int>>")]
    public void Min_above_max_is_refused(string type)
    {
        var outcome = Generate(
            $$"""
            public sealed class Body { [MinItems(3), MaxItems(2)] public {{type}} V { get; set; } = default!; }
            """);

        var diagnostic = Assert.Single(outcome.Diagnostics);
        Assert.Equal("APILITE042", diagnostic.Id);
        Assert.Contains("bounds that leave a size to accept (the minimum 3 and the maximum 2 leave none)",
            diagnostic.GetMessage(), Ordinal);
        Assert.Equal("MaxItems(2)", At(outcome, diagnostic));
    }

    [Fact(DisplayName = "[UC-025] a pair split between a virtual member and its override is judged once")]
    public void A_split_pair_is_judged_once()
    {
        var outcome = Generate("""
            public class Base { [MinItems(3)] public virtual List<int> V { get; set; } = []; }
            public class Heir : Base { [MaxItems(2)] public override List<int> V { get; set; } = []; }
            public class Under { [MaxItems(2)] public virtual List<int> W { get; set; } = []; }
            public class Over : Under { [MinItems(3)] public override List<int> W { get; set; } = []; }
            """);

        var messages = Messages(outcome);

        Assert.Equal(2, messages.Length);
        Assert.Single(messages, m => m.Contains("[MaxItems] on 'V'", Ordinal));
        Assert.Single(messages, m => m.Contains("[MaxItems] on 'Under.W'", Ordinal));
    }

    [Theory(DisplayName = "[SEC][UC-025] a bad bound on a generic base is reported once, where it is written")]
    [InlineData("[MinItems(-1)]", "List<T>", "MinItems(-1)")]
    [InlineData("[MaxItems(-1)]", "T[]", "MaxItems(-1)")]
    [InlineData("[MinItems(3), MaxItems(2)]", "IReadOnlyList<T>", "MaxItems(2)")]
    [InlineData("[MinItems(1, ErrorMessage = \"{No}\")]", "List<T>", "MinItems(1, ErrorMessage = \"{No}\")")]
    public void A_bad_bound_on_a_generic_base_is_reported_once(string attributes, string type, string at)
    {
        var outcome = Generate($$"""
            public class Box<T> { {{attributes}} public {{type}} V { get; set; } = default!; }
            public sealed class Ints : Box<int> { }
            public sealed class Texts : Box<string> { }
            """);

        var diagnostic = Assert.Single(outcome.Diagnostics);
        Assert.Equal(at, At(outcome, diagnostic));
    }

    [Fact(DisplayName = "[UC-025] a member typed by a type parameter is judged and checked where it is closed")]
    public void A_type_parameter_is_judged_where_it_is_closed()
    {
        var (assembly, generated) = Build("""
            public class Box<T> { [MinItems(2)] public T V { get; set; } = default!; }
            public sealed class Arrays : Box<int[]> { }
            public sealed class Lists : Box<List<int>> { }
            """);

        Assert.Equal(Few, Validate(assembly, "Arrays", Items(1)));
        Assert.Null(Validate(assembly, "Arrays", Items(2)));
        Assert.Equal(Few, Validate(assembly, "Lists", Items(1).ToList()));
        Assert.Contains("d.V?.Length < 2", generated, Ordinal);
        Assert.Contains("d.V?.Count < 2", generated, Ordinal);

        var refused = Generate("""
            public class Box<T> { [MinItems(-1)] public T V { get; set; } = default!; }
            public sealed class Lists : Box<List<int>> { }
            public sealed class Texts : Box<string> { }
            """);

        Assert.Equal(2, refused.Diagnostics.Length);
        Assert.Single(refused.Diagnostics, d => d.GetMessage().Contains("(-1 is not)", Ordinal));
        Assert.Single(refused.Diagnostics, d => d.GetMessage().Contains("it takes " + Taken, Ordinal));
    }

    private static readonly Lazy<(Assembly Assembly, string Generated)> Wrapped = new(() => Build("""
        public sealed class Listed { [MinItems(2), MaxItems(3)] public Optional<List<int>> V { get; set; } }
        public sealed class Arr { [MinItems(2), MaxItems(3)] public Optional<int[]?> V { get; set; } }
        """));

    [Theory(DisplayName = "[UC-025] on an Optional the size is checked only when a value is held")]
    [InlineData(-2, null)]
    [InlineData(-1, null)]
    [InlineData(0, Few)]
    [InlineData(1, Few)]
    [InlineData(2, null)]
    [InlineData(3, null)]
    [InlineData(4, Many)]
    public void An_optional_is_checked_when_held(int count, string? expected)
    {
        var listed = count switch
        {
            -2 => default,
            -1 => new Optional<List<int>>(true, null!),
            _ => new Optional<List<int>>(true, Items(count).ToList()),
        };
        var array = count switch
        {
            -2 => default,
            -1 => new Optional<int[]?>(true, null),
            _ => new Optional<int[]?>(true, Items(count)),
        };

        Assert.Equal(expected, Validate(Wrapped.Value.Assembly, "Listed", listed));
        Assert.Equal(expected, Validate(Wrapped.Value.Assembly, "Arr", array));
    }

    [Fact(DisplayName = "[UC-025] a custom text takes Name, Field and its own bound, in declaration order")]
    public void A_custom_text_is_folded()
    {
        var (assembly, _) = Build("""
            public sealed class Body
            {
                [MinItems(2, ErrorMessage = "{Name}/{Field} needs {Min} {{x}}", Code = "few"),
                 MaxItems(3, ErrorMessage = "{Field}: at most {Max}")]
                public int[]? V { get; set; }
            }
            """);

        Assert.Equal("V/v needs 2 {x}", Validate(assembly, "Body", Items(1)));
        Assert.Equal("v: at most 3", Validate(assembly, "Body", Items(4)));
    }

    [Theory(DisplayName = "[SEC][UC-025] a placeholder of the other bound is APILITE041")]
    [InlineData("MinItems(1, ErrorMessage = \"{Max}\")")]
    [InlineData("MaxItems(1, ErrorMessage = \"{Min}\")")]
    public void A_placeholder_of_the_other_bound_is_refused(string written)
    {
        var outcome = Generate($$"""public sealed class Body { [{{written}}] public int[]? V { get; set; } }""");

        Assert.Equal("APILITE041", Assert.Single(outcome.Diagnostics).Id);
    }

    [Fact(DisplayName = "[SEC][UC-025] a size attribute on a constructor parameter is APILITE049")]
    public void A_constructor_parameter_is_reported()
    {
        var outcome = Generate("public sealed record Body([MinItems(1)] List<int> A, [MaxItems(1)] int[] B);");

        Assert.Equal(["APILITE049", "APILITE049"], outcome.Diagnostics.Select(d => d.Id));
    }

    [Fact(DisplayName = "[UC-025] the validators compile without a warning, plain, annotated, wrapped and required")]
    public void The_validators_compile_without_a_warning()
    {
        var outcome = Generate(Accepted + """

            public sealed class Held { [MinItems(1)] public Optional<List<int>?> V { get; set; } }
            public sealed class Kept { [MaxItems(1)] public Optional<IReadOnlyList<string>> V { get; set; } }
            public sealed class Must { [Required, MinItems(1)] public List<int> V { get; set; } = []; }
            """);

        Assert.Empty(outcome.Diagnostics);
        Assert.Empty(outcome.Output.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning));
    }

    private static readonly GeneratorCompileHarness.Uncompilable UnboundCount = new(
        "the rows write a count attribute the compiler cannot bind",
        "CS1503 Argument 1: cannot convert from '<null>' to 'int'",
        "CS1503 Argument 1: cannot convert from 'int[]' to 'int'",
        "CS1503 Argument 1: cannot convert from 'string' to 'int'",
        "CS7036 There is no argument given that corresponds to the required parameter 'count' of 'MinItemsAttribute.");

    [Theory(DisplayName = "[SEC][UC-025] a bound the compiler could not bind reads as zero and breaks no generator")]
    [InlineData("MinItems")]
    [InlineData("MinItems()")]
    [InlineData("MinItems(\"x\")")]
    [InlineData("MinItems(null)")]
    [InlineData("MinItems(new[] { 1 })")]
    public void An_unbound_bound_is_zero(string written)
    {
        var outcome = Generate(
            $$"""public sealed class Body { [{{written}}] public int[]? V { get; set; } }""", UnboundCount);
        var property = outcome.Output.GetTypeByMetadataName("Probe.Body")!.GetMembers("V").OfType<IPropertySymbol>();

        Assert.Empty(outcome.Diagnostics);
        Assert.Equal(["0", "Length"], Assert.Single(ValidationRules.Read(property.Single(), true)).Args);
        Assert.Contains(outcome.Output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact(DisplayName = "[UC-025] the rule carries the bound, the size member and the code")]
    public void The_reader_gives_the_rule()
    {
        var outcome = Generate("""
            public sealed class Body { [MinItems(2), MaxItems(3, Code = "c")] public int[] V { get; set; } = []; }
            public sealed class Listed { [MinItems(2)] public List<int> V { get; set; } = []; }
            """);
        var body = outcome.Output.GetTypeByMetadataName("Probe.Body")!;
        var listed = outcome.Output.GetTypeByMetadataName("Probe.Listed")!;

        Assert.Equal(
            [
                new ValidationRule("minItems", "V", "v", ["2", "Length"], "{Name} must have at least {Min} items",
                    "minItems"),
                new ValidationRule("maxItems", "V", "v", ["3", "Length"], "{Name} must have at most {Max} items", "c"),
            ],
            ValidationRules.Read(body.GetMembers("V").OfType<IPropertySymbol>().Single(), true));
        Assert.Equal(
            ["2", "Count"],
            ValidationRules.Read(listed.GetMembers("V").OfType<IPropertySymbol>().Single(), true)[0].Args);
    }
}
