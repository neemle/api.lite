using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-7: a REST body whose type carries Neemle.ApiLite.Validation rules but gets no generated validator (declared in a
// referenced assembly, generic, or nested in a generic type) is reported as APILITE030 at the body parameter, once per
// route, and only then.
[Trait("Layer", "Unit")]
public sealed class UncheckedBodyValidationTests
{
    private const string Id = "APILITE030";
    private const string SourcePath = "/proj/Probe.cs";

    private const string Declarations = """
        public sealed record Plain([property: Required] string Name);
        public sealed record Bare(string Name);
        public sealed record Payload<T>([property: Required] string Name, T Id);
        public sealed record BareGeneric<T>(string Name, T Id);
        public sealed record EmailOnInt<T>([property: Email] int Count, T Id);
        public readonly record struct Rec<T>([property: Required] string Name, T Id);
        public static class Outer<T>
        {
            public sealed record Payload([property: Required] string Name);
            public sealed record Inner<U>([property: Required] string Name, U Id);
        }
        """;

    private const string ContractsSource = """
        using Neemle.ApiLite.Validation;

        namespace Contracts;

        public sealed record Payload([property: Required] string Name);
        public sealed record GenericPayload<T>([property: Required] string Name, T Id);
        public sealed record Bare(string Name);
        """;

    private static MetadataReference[] References() =>
        GeneratorCompileHarness.PlatformReferencesWith(
            [typeof(ApiControllerAttribute).Assembly.Location, typeof(UncheckedBodyValidationTests).Assembly.Location]);

    // The contracts compilation, emitted and referenced as a consumer sees an assembly it does not compile.
    private static MetadataReference Contracts()
    {
        var compilation = GeneratorCompileHarness.Compile("UncheckedContracts", ContractsSource, References());
        using var image = new MemoryStream();
        var emitted = compilation.Emit(image);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        return MetadataReference.CreateFromImage(image.ToArray());
    }

    private static INamedTypeSymbol Symbol(string metadataName, MetadataReference? extra = null)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "UncheckedSymbols",
            $$"""
            using System;
            using Neemle.ApiLite.Validation;

            namespace Probe;

            {{Declarations}}
            """,
            extra is null ? References() : [.. References(), extra]);
        return compilation.GetTypeByMetadataName(metadataName)
            ?? throw new InvalidOperationException(metadataName + " is not in the fixture");
    }

    // A closed type of the fixture: the open definition constructed over System.Guid, and a nested type of that.
    private static (INamedTypeSymbol Payload, INamedTypeSymbol Nested, INamedTypeSymbol NestedGeneric) Constructed()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "UncheckedConstructed",
            $$"""
            using System;
            using Neemle.ApiLite.Validation;

            namespace Probe;

            {{Declarations}}
            """,
            References());
        var guid = compilation.GetTypeByMetadataName("System.Guid")!;
        var payload = compilation.GetTypeByMetadataName("Probe.Payload`1")!.Construct(guid);
        var outer = compilation.GetTypeByMetadataName("Probe.Outer`1")!.Construct(guid);
        var nested = outer.GetTypeMembers("Payload").Single();
        var inner = outer.GetTypeMembers("Inner").Single().Construct(guid);
        return (payload, nested, inner);
    }

    [Fact(DisplayName = "HasRules: true for a type that gets no validator, whatever the reason")]
    public void HasRules_is_not_gated_by_a_validator_being_written()
    {
        var (payload, nested, inner) = Constructed();
        Assert.True(ValidationGenerator.HasRules(payload));
        Assert.True(ValidationGenerator.HasRules(nested));
        Assert.True(ValidationGenerator.HasRules(inner));
        Assert.True(ValidationGenerator.HasRules(Symbol("Probe.Payload`1")));
        Assert.True(ValidationGenerator.HasRules(Symbol("Contracts.Payload", Contracts())));
    }

    [Fact(DisplayName = "HasRules: false for a type with no attribute and for [Email] on an int")]
    public void HasRules_is_false_without_an_effective_rule()
    {
        Assert.False(ValidationGenerator.HasRules(Symbol("Probe.Bare")));
        Assert.False(ValidationGenerator.HasRules(Symbol("Probe.BareGeneric`1")));
        Assert.False(ValidationGenerator.HasRules(Symbol("Probe.EmailOnInt`1")));
        Assert.False(ValidationGenerator.HasRules(Symbol("Contracts.Bare", Contracts())));
    }

    [Fact(DisplayName = "NoValidatorReason: null when a validator is written, else the first cause (own arity first)")]
    public void NoValidatorReason_names_the_first_cause()
    {
        var (payload, nested, inner) = Constructed();
        var contracts = Contracts();

        var plain = Symbol("Probe.Plain");
        Assert.Null(ValidationGenerator.NoValidatorReason(plain));
        Assert.True(ValidationGenerator.HasValidator(plain));

        Assert.Equal("it is generic", ValidationGenerator.NoValidatorReason(payload));
        Assert.Equal("it is generic", ValidationGenerator.NoValidatorReason(Symbol("Probe.Payload`1")));
        Assert.Equal("it is nested in a generic type", ValidationGenerator.NoValidatorReason(nested));
        Assert.Equal("it is generic", ValidationGenerator.NoValidatorReason(inner));

        const string referenced = "it is declared in a referenced assembly";
        Assert.Equal(referenced, ValidationGenerator.NoValidatorReason(Symbol("Contracts.Payload", contracts)));
        var genericContract = Symbol("Contracts.GenericPayload`1", contracts);
        Assert.Equal(referenced, ValidationGenerator.NoValidatorReason(genericContract));
    }

    private static GeneratorCompileHarness.Outcome Generate(
        string bodyType,
        string actionAttributes = "[Post(\"\")]",
        MetadataReference? extra = null,
        bool pragma = false,
        SyntaxTreeOptionsProvider? options = null)
    {
        var guardOpen = pragma ? "#pragma warning disable APILITE030\n" : "";
        var guardClose = pragma ? "#pragma warning restore APILITE030\n" : "";
        var source = $$"""
            using System;
            using System.Text.Json;
            using System.Text.Json.Serialization;
            using System.Text.Json.Serialization.Metadata;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;
            using Neemle.ApiLite.Validation;

            namespace Probe;

            // A local GeneratedValidation, so a missing overload is the only thing a body can lack.
            public sealed record Anchor([property: Required] Guid AnchorId);

            {{Declarations}}

            public sealed class ProbeJson : JsonSerializerContext
            {
                public ProbeJson() : base(null) { }

                public static ProbeJson Default { get; } = new();

                protected override JsonSerializerOptions? GeneratedSerializerOptions => null;

                public override JsonTypeInfo? GetTypeInfo(Type type) => null;

                public JsonTypeInfo<{{bodyType}}> Member => throw new NotSupportedException();
            }

            [ApiController("probe")]
            public sealed class ProbeController
            {
            {{guardOpen}}    {{actionAttributes}}
                public Task<IResult> Create(
                    {{bodyType}} body) =>
                    Task.FromResult<IResult>(Results.NoContent());
            {{guardClose}}
            }
            """;

        var references = extra is null ? References() : [.. References(), extra];
        var compilation = GeneratorCompileHarness.Compile(
            "UncheckedBody",
            [GeneratorCompileHarness.Parse(source, null, SourcePath)],
            references);
        if (options is not null)
            compilation = compilation.WithOptions(compilation.Options.WithSyntaxTreeOptionsProvider(options));
        return GeneratorCompileHarness.Run(compilation, new ApiGenerator(), new ValidationGenerator());
    }

    // What a build shows: the compiler marks a #pragma-suppressed diagnostic IsSuppressed and hides it.
    private static Diagnostic[] Reports(GeneratorCompileHarness.Outcome run) =>
        [.. run.Diagnostics.Where(d => d.Id == Id && !d.IsSuppressed)];

    private static int BodyLine(GeneratorCompileHarness.Outcome run) =>
        run.Output.SyntaxTrees.First(t => t.FilePath == SourcePath).ToString()
            .Split('\n').Select((line, i) => (line, i)).Single(x => x.line.Contains(" body)")).i;

    public static TheoryData<string, string, string> Cases => new()
    {
        { "Payload<Guid>", "Payload<System.Guid>", "it is generic" },
        { "Outer<Guid>.Payload", "Outer<System.Guid>.Payload", "it is nested in a generic type" },
        { "Outer<Guid>.Inner<Guid>", "Outer<System.Guid>.Inner<System.Guid>", "it is generic" },
        { "Rec<Guid>?", "Rec<System.Guid>?", "it is generic" },
    };

    [Theory(DisplayName = "a source generic or nested-generic body reports APILITE030 once, at the parameter")]
    [MemberData(nameof(Cases))]
    public void A_generic_body_reports_once_at_the_parameter(string bodyType, string displayed, string reason)
    {
        var run = Generate(bodyType);

        var report = Assert.Single(Reports(run));
        Assert.Equal(DiagnosticSeverity.Warning, report.Severity);
        Assert.Equal(BodyLine(run), report.Location.GetLineSpan().StartLinePosition.Line);
        Assert.NotNull(report.Location.SourceTree);
        var message = report.GetMessage();
        Assert.Contains("Body parameter 'body' of action 'Create'", message, StringComparison.Ordinal);
        Assert.Contains("(route '/api/v1/probe')", message, StringComparison.Ordinal);
        Assert.Contains($"has type 'Probe.{displayed}'", message, StringComparison.Ordinal);
        Assert.Contains($"are not checked because {reason}: no validator is generated for it.", message,
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a body from a real referenced assembly reports APILITE030 once, at the parameter")]
    public void A_referenced_body_reports_once_at_the_parameter()
    {
        var run = Generate("Contracts.Payload", extra: Contracts());

        var report = Assert.Single(Reports(run));
        Assert.Equal(BodyLine(run), report.Location.GetLineSpan().StartLinePosition.Line);
        Assert.Contains("has type 'Contracts.Payload'", report.GetMessage(), StringComparison.Ordinal);
        Assert.Contains(
            "because it is declared in a referenced assembly", report.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an action with two verbs reports once per route")]
    public void A_double_verb_action_reports_once_per_route()
    {
        var run = Generate("Payload<Guid>", "[Post(\"a\")]\n    [Put(\"b\")]");

        var messages = Reports(run).Select(d => d.GetMessage()).ToArray();
        Assert.Equal(2, messages.Length);
        Assert.Single(messages, m => m.Contains("(route '/api/v1/probe/a')", StringComparison.Ordinal));
        Assert.Single(messages, m => m.Contains("(route '/api/v1/probe/b')", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a #pragma warning disable around the parameter reports nothing; without it one is reported")]
    public void A_pragma_suppresses_the_report()
    {
        Assert.Single(Reports(Generate("Payload<Guid>")));
        var suppressed = Generate("Payload<Guid>", pragma: true);
        Assert.Empty(Reports(suppressed));
        Assert.True(Assert.Single(suppressed.Diagnostics, d => d.Id == Id).IsSuppressed);
    }

    [Fact(DisplayName = ".editorconfig severity none reports nothing, error shows the file is read")]
    public void An_editorconfig_suppresses_the_report()
    {
        Assert.Empty(Reports(Generate("Payload<Guid>", options: new EditorConfig("none"))));

        var error = Assert.Single(Reports(Generate("Payload<Guid>", options: new EditorConfig("error"))));
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
    }

    [Theory(DisplayName = "no false positive: emittable body validated, no effective rule not reported")]
    [InlineData("Plain", true)]
    [InlineData("Bare", false)]
    [InlineData("BareGeneric<Guid>", false)]
    [InlineData("EmailOnInt<Guid>", false)]
    public void A_body_that_is_checked_or_has_no_rule_reports_nothing(string bodyType, bool validated)
    {
        var run = Generate(bodyType);

        Assert.Empty(Reports(run));
        Assert.Equal(validated, run.Text("ApiLite.Endpoints.g.cs").Contains("GeneratedValidation.Validate(")
            && run.Text("ApiLite.Validators.g.cs").Contains("Probe.Plain"));
    }

    [Fact(DisplayName = "no false positive: a referenced body with no attribute reports nothing")]
    public void A_referenced_body_without_attributes_reports_nothing() =>
        Assert.Empty(Reports(Generate("Contracts.Bare", extra: Contracts())));

    private const string UnusableRules = """
        using Neemle.ApiLite.Validation;

        namespace Unusable;

        public sealed record BadPattern([property: Pattern("(?=a)")] string V);
        public sealed record BadText([property: Required(ErrorMessage = "{Nope}")] string V);
        public sealed class PrivateGetter
        {
            [Pattern("(?=a)")] public string? V { private get; set; }
        }
        """;

    private static MetadataReference Unusable()
    {
        var compilation = GeneratorCompileHarness.Compile("UncheckedUnusable", UnusableRules, References());
        using var image = new MemoryStream();
        var emitted = compilation.Emit(image);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        return MetadataReference.CreateFromImage(image.ToArray());
    }

    [Theory(DisplayName = "[SEC] a referenced body whose only rule the validator cannot use reports APILITE030 once")]
    [InlineData("Unusable.BadPattern")]
    [InlineData("Unusable.BadText")]
    [InlineData("Unusable.PrivateGetter")]
    public void A_referenced_body_with_an_unusable_rule_reports(string bodyType)
    {
        var report = Assert.Single(Reports(Generate(bodyType, extra: Unusable())));

        Assert.Contains($"has type '{bodyType}'", report.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC] an MCP tool body from a referenced assembly with a refused pattern reports APILITE030")]
    public void A_referenced_tool_body_with_a_refused_pattern_reports()
    {
        const string source = """
            using System;
            using System.Threading.Tasks;
            using Neemle.ApiLite;

            namespace Probe;

            public sealed class Thing { public string Seen { get; set; } = ""; }
            public static class ThingView { public static string Render(Thing thing) => thing.Seen; }
            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))] public sealed class ThingJson { }

            public sealed class ProbeTools
            {
                [McpTool("probe.create", Description = "d", Mask = "Thing not found or access denied",
                    View = typeof(ThingView), Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> Create(Unusable.BadPattern body) =>
                    Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = body.V }));
            }

            [McpToolHost]
            public partial class ProbeHost
            {
                public ProbeHost() { }

                public Task Audit(
                    object pat, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;
            }
            """;
        var compilation = GeneratorCompileHarness.Compile(
            "UncheckedTool", source, [.. GeneratorCompileHarness.ShippedReferences(), Unusable()]);

        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator(), new ValidationGenerator());

        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("has type 'Unusable.BadPattern'", Assert.Single(Reports(run)).GetMessage(),
            StringComparison.Ordinal);
    }

    // Section 803 provenance: APIL-102, FULL, round 2.
    [Fact(DisplayName = "[SEC] a referenced body whose unreadable rule is inherited reports APILITE030")]
    public void Referenced_body_with_inherited_unreadable_rule_reports()
    {
        const string source = """
            using Neemle.ApiLite.Validation;
            namespace Contracts;
            public class BaseRequest
            {
                [Pattern("^[A-Z]+$")]
                public string? Code { private get; set; }
            }
            public sealed class CreateRequest : BaseRequest { }
            """;

        var contracts = GeneratorCompileHarness.Compile(
            "InheritedContracts", source, References());
        using var image = new MemoryStream();
        var emitted = contracts.Emit(image);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));

        var reference = MetadataReference.CreateFromImage(image.ToArray());
        Assert.Single(Reports(Generate("Contracts.CreateRequest", extra: reference)));
    }

    private const string LibrarySource = """
        using Neemle.ApiLite.Validation;

        namespace Library;

        public class ReferencedBase { [Required] public string? Code { private get; set; } }
        public class MiddleBase : ReferencedBase { }
        public class EveryKindBase
        {
            [Required] public string? Needed { private get; set; }
            [Email] public string? Mail { private get; set; }
            [MinLength(2)] public string? Short { private get; set; }
            [MaxLength(2)] public string? Long { private get; set; }
            [Minimum(1)] public int Low { private get; set; }
            [Maximum(9)] public int High { private get; set; }
            [OneOf("a")] public string? Choice { private get; set; }
            [Pattern("^a$")] public string? Shape { private get; set; }
        }
        public class ShapesBase
        {
            [Required] public string? SetOnly { set { } }
            [Required] public string? Guarded { protected get; set; }
            [Required] public static string? Shared { get; set; }
            [Pattern("(?=a)")] public string? Refused { private get; set; }
            [Required] public string? this[int index] { set { } }
        }
        public class GenericBase<T> { [Required] public T? Value { private get; set; } }
        public class VirtualBase { [Required] protected virtual string? Code { get; set; } }
        public class OverridingBase : VirtualBase { protected override string? Code { get; set; } }
        public class ReadableBase { [Required] public string? Code { get; set; } }
        public class UnruledBase
        {
            public string? Code { private get; set; }
            [Email] public int Number { private get; set; }
        }
        """;

    private static GeneratorCompileHarness.Outcome Inheriting(string declarations)
    {
        var library = GeneratorCompileHarness.Compile("InheritedLibrary", LibrarySource, References());
        using var image = new MemoryStream();
        var emitted = library.Emit(image);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        var source = $$"""
            using System.Threading.Tasks;
            using Library;
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;
            using Neemle.ApiLite.Validation;
            namespace Probe;
            {{declarations}}
            [ApiController("probe")]
            public sealed class ProbeController
            {
                [Post("")]
                public Task<IResult> Create(HostRequest body) => Task.FromResult<IResult>(Results.NoContent());
            }
            """;
        var compilation = GeneratorCompileHarness.Compile(
            "InheritingHost",
            [GeneratorCompileHarness.Parse(source, null, SourcePath)],
            [.. References(), MetadataReference.CreateFromImage(image.ToArray())]);
        return GeneratorCompileHarness.Run(compilation, new ApiGenerator(), new ValidationGenerator());
    }

    [Theory(DisplayName = "[SEC] an unreadable rule inherited from a referenced base is APILITE032, and only that")]
    [InlineData("public sealed class HostRequest : ReferencedBase { }", "ReferencedBase.Code")]
    [InlineData("public sealed class HostRequest : ReferencedBase { [Required] public string? Name { get; set; } }",
        "ReferencedBase.Code")]
    [InlineData("public sealed class HostRequest : MiddleBase { }", "ReferencedBase.Code")]
    [InlineData("public class HostMiddle : ReferencedBase { }\npublic sealed class HostRequest : HostMiddle { }",
        "ReferencedBase.Code,ReferencedBase.Code")]
    [InlineData("public sealed class HostRequest : EveryKindBase { }",
        "EveryKindBase.Choice,EveryKindBase.High,EveryKindBase.Long,EveryKindBase.Low,EveryKindBase.Mail,"
        + "EveryKindBase.Needed,EveryKindBase.Shape,EveryKindBase.Short")]
    [InlineData("public sealed class HostRequest : ShapesBase { }",
        "ShapesBase.Guarded,ShapesBase.Refused,ShapesBase.SetOnly,ShapesBase.Shared,"
        + "ShapesBase.this[]")]
    [InlineData("public sealed class HostRequest : GenericBase<string> { }", "GenericBase<string>.Value")]
    [InlineData("public sealed class HostRequest : OverridingBase { }", "OverridingBase.Code")]
    [InlineData("public sealed class HostRequest : VirtualBase { protected override string? Code "
        + "{ get; set; } }", "Code")]
    [InlineData("public sealed class HostRequest : ReadableBase { }", "")]
    [InlineData("public sealed class HostRequest : UnruledBase { }", "")]
    [InlineData("public sealed class HostRequest : ReferencedBase { public new string? Code { get; set; } }", "")]
    public void An_inherited_unreadable_rule_of_a_referenced_base_reports(string declarations, string members)
    {
        var run = Inheriting(declarations);

        Assert.All(run.Diagnostics, d => Assert.Equal("APILITE032", d.Id));
        Assert.Equal(
            members.Split(',', StringSplitOptions.RemoveEmptyEntries),
            run.Diagnostics.Select(d => d.GetMessage().Split('\'')[1]).Order(StringComparer.Ordinal));
    }

    [Theory(DisplayName = "an inherited skip is at the inheriting type, a source base's at its own declaration")]
    [InlineData("public sealed class HostRequest : ReferencedBase { }", "class HostRequest",
        "it has no getter this assembly can see")]
    [InlineData("public class HostBase\n{\n    [Required] public string? Code { private get; set; }\n}\n"
        + "public sealed class HostRequest : HostBase { }", "[Required]", "its getter is not public or internal")]
    public void An_inherited_skip_is_placed_where_the_host_declares_it(
        string declarations, string marker, string reason)
    {
        var run = Inheriting(declarations);

        var report = Assert.Single(run.Diagnostics);
        var lines = run.Output.SyntaxTrees.First(t => t.FilePath == SourcePath).ToString().Split('\n');
        Assert.Equal("APILITE032", report.Id);
        Assert.Contains($"not checked: {reason}.", report.GetMessage(), StringComparison.Ordinal);
        Assert.Contains(marker, lines[report.Location.GetLineSpan().StartLinePosition.Line], StringComparison.Ordinal);
    }

    private static string[] Requested(string declaration, string bodyType)
    {
        var source = $$"""
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;
            using Neemle.ApiLite.Validation;

            namespace Probe;

            {{declaration}}

            [ApiController("probe")]
            public sealed class ProbeController
            {
                [Post("")]
                public Task<IResult> Create({{bodyType}} body) => Task.FromResult<IResult>(Results.NoContent());
            }
            """;
        var compilation = GeneratorCompileHarness.Compile("UncheckedRequest", source, References());
        var run = GeneratorCompileHarness.Run(compilation, new ApiGenerator(), new ValidationGenerator());
        return [.. run.Diagnostics.Select(d => d.Id).Order(StringComparer.Ordinal)];
    }

    [Theory(DisplayName = "[SEC] a generic body with a [Pattern] on T reports the unchecked body, and a refused "
        + "pattern too")]
    [InlineData("(?=a)", "string", "APILITE030,APILITE043")]
    [InlineData("^a+$", "string", "APILITE030")]
    [InlineData("^a+$", "int", "APILITE030")]
    public void A_generic_body_with_a_pattern_on_the_type_parameter(string pattern, string closedAt, string ids) =>
        Assert.Equal(
            ids.Split(','),
            Requested(
                $"public sealed class Box<T> {{ [Pattern(\"{pattern}\")] public T? V {{ get; set; }} }}",
                $"Box<{closedAt}>"));

    [Fact(DisplayName = "a body with a validator-less refused pattern of its own project reports the error alone")]
    public void An_own_body_with_a_refused_pattern_gets_no_warning() =>
        Assert.Equal(
            ["APILITE043"],
            Requested("public sealed class Own { [Pattern(\"(?=a)\")] public string? V { get; set; } }", "Own"));

    [Fact(DisplayName = "APILITE030 is a Warning, in the ApiLite category, enabled by default, with no help link")]
    public void The_descriptor_is_a_default_warning()
    {
        var run = Generate("Payload<Guid>");
        var report = Assert.Single(Reports(run));
        Assert.Equal("A request body's validation attributes are not checked", report.Descriptor.Title.ToString());
        Assert.Equal("ApiLite", report.Descriptor.Category);
        Assert.Equal(DiagnosticSeverity.Warning, report.Descriptor.DefaultSeverity);
        Assert.True(report.Descriptor.IsEnabledByDefault);
        Assert.Equal("", report.Descriptor.HelpLinkUri);
    }

    [Fact(DisplayName = "AnalyzerReleases.Unshipped.md carries the APILITE029, 030 and 031 rows once each")]
    public void The_release_rows_exist_once_each()
    {
        const string generator = "Neemle.ApiLite.Generator";
        var rows = File.ReadAllLines(LibraryTree.Path("src", generator, "AnalyzerReleases.Unshipped.md"));
        foreach (var id in new[] { "APILITE029", "APILITE030", "APILITE031" })
            Assert.Single(rows, l => l.StartsWith(id + " |", StringComparison.Ordinal));
        Assert.Equal(
            "APILITE030 | ApiLite | Warning | A request body's type has Neemle.ApiLite.Validation rules but gets no "
            + "generated validator (declared in a referenced assembly, generic, private, protected, file-local or "
            + "obsolete as an error, or nested in a generic type or in such a type), so the endpoint accepts it "
            + "unchecked",
            rows.Single(l => l.StartsWith("APILITE030 |", StringComparison.Ordinal)));
        Assert.DoesNotContain(
            File.ReadAllLines(LibraryTree.Path("src", generator, "AnalyzerReleases.Shipped.md")),
            l => l.StartsWith("APILITE030", StringComparison.Ordinal));
    }

    // The severities an .editorconfig gives through dotnet_diagnostic, resolved per source path as the compiler does.
    private sealed class EditorConfig : SyntaxTreeOptionsProvider
    {
        private readonly AnalyzerConfigSet set;

        public EditorConfig(string severity) =>
            set = AnalyzerConfigSet.Create(ImmutableArray.Create(AnalyzerConfig.Parse(
                $"root = true\n\n[*.cs]\ndotnet_diagnostic.{Id}.severity = {severity}\n", "/proj/.editorconfig")));

        public override GeneratedKind IsGenerated(SyntaxTree tree, CancellationToken cancellationToken) =>
            GeneratedKind.Unknown;

        public override bool TryGetDiagnosticValue(
            SyntaxTree tree, string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic severity)
        {
            severity = default;
            return Path.IsPathRooted(tree.FilePath)
                && set.GetOptionsForSourcePath(tree.FilePath).TreeOptions.TryGetValue(diagnosticId, out severity);
        }

        public override bool TryGetGlobalDiagnosticValue(
            string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic severity)
        {
            severity = default;
            return false;
        }
    }
}
