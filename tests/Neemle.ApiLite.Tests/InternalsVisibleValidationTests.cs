using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-49: a contracts assembly that grants InternalsVisibleTo to its consumer exposes its own internal
// Neemle.ApiLite.Validation.GeneratedValidation to the consumer, which generates one too. The call the consumer's
// endpoint makes binds the consumer's own class and the compiler says so with CS0436, which fails a -warnaserror
// build. The generated call is wrapped in #pragma warning disable/restore CS0436.
[Trait("Layer", "Unit")]
public sealed class InternalsVisibleValidationTests
{
    private const string Contracts = """
        using System;
        using System.Runtime.CompilerServices;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        [assembly: InternalsVisibleTo("IvtConsumer")]

        namespace IvtContracts;

        public sealed record ContractBody([property: Required] Guid Id);

        [ApiController("contracts")]
        public sealed class ContractsController
        {
            [Post("one")]
            public Task<Outcome<ContractBody>> One(ContractBody body) =>
                Task.FromResult(Outcome<ContractBody>.Ok(body));
        }
        """;

    private const string Consumer = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace IvtConsumer;

        public sealed record ConsumerBody([property: Required] Guid Id);
        public sealed record PlainBody(string? Note);

        [ApiController("items")]
        public sealed class ItemsController
        {
            [Post("validated")]
            public Task<Outcome<ConsumerBody>> Validated(ConsumerBody body) =>
                Task.FromResult(Outcome<ConsumerBody>.Ok(body));

            [Post("plain")]
            public Task<Outcome<PlainBody>> Plain(PlainBody body) => Task.FromResult(Outcome<PlainBody>.Ok(body));

            [Get("ping")]
            public Task<Outcome<PlainBody>> Ping() => Task.FromResult(Outcome<PlainBody>.Ok(new PlainBody(null)));
        }
        """;

    private const string Disable = "#pragma warning disable CS0436";
    private const string Restore = "#pragma warning restore CS0436";

    private static GeneratorCompileHarness.Outcome Build(
        string name, string source, params MetadataReference[] extra) =>
        GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                name, source, [.. GeneratorCompileHarness.PlatformReferences(), .. extra], uniqueName: false),
            new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator(), new SeenMembersGenerator());

    private static string Action(string endpoints, string route)
    {
        var flat = GeneratorCompileHarness.Flat(endpoints);
        var at = flat.IndexOf("\"/api/v1/items/" + route + "\"", StringComparison.Ordinal);
        Assert.True(at >= 0, "the generated endpoints do not map items/" + route);
        var next = flat.IndexOf("Map", at + 1, StringComparison.Ordinal);
        return next < 0 ? flat[at..] : flat[at..next];
    }

    [Fact(DisplayName = "a consumer of a contracts assembly with InternalsVisibleTo, both generating "
        + "GeneratedValidation, compiles with no warning under -warnaserror and binds its own validator")]
    public void The_consumer_has_no_cs0436_and_binds_its_own_validator()
    {
        var contracts = Build("IvtContracts", Contracts);
        Assert.Empty(contracts.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning));
        Assert.Contains(
            "class GeneratedValidation", contracts.Text("ApiLite.Validators.g.cs"), StringComparison.Ordinal);
        Assert.Empty(contracts.Output.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning));

        var consumer = Build("IvtConsumer", Consumer, contracts.Output.ToMetadataReference());
        Assert.Contains(
            "class GeneratedValidation", consumer.Text("ApiLite.Validators.g.cs"), StringComparison.Ordinal);
        Assert.NotNull(consumer.Output.GetTypeByMetadataName("Neemle.ApiLite.Validation.GeneratedValidation"));

        // Both assemblies carry the manifest of APIL-57; the file is assembly metadata only, so it declares no type
        // that could collide through InternalsVisibleTo.
        foreach (var run in new[] { contracts, consumer })
        {
            var manifest = run.Output.SyntaxTrees
                .Single(t => t.FilePath.EndsWith(SeenMembersGenerator.HintName, StringComparison.Ordinal));
            Assert.Empty(manifest.GetRoot().DescendantNodes().OfType<BaseTypeDeclarationSyntax>());
            Assert.Empty(manifest.GetRoot().DescendantNodes().OfType<DelegateDeclarationSyntax>());
        }

        // -warnaserror semantics: every warning of the consumer is an error.
        var strict = consumer.Output.WithOptions(
            consumer.Output.Options.WithGeneralDiagnosticOption(ReportDiagnostic.Error));
        var problems = strict.GetDiagnostics()
            .Where(d => d.Severity >= DiagnosticSeverity.Warning)
            .Select(d => d.Id + " " + d.GetMessage())
            .ToArray();
        Assert.Empty(problems);
        Assert.Empty(consumer.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning));

        // The call binds the consumer's class, not the one the contracts assembly shows it.
        var endpoints = consumer.Output.SyntaxTrees
            .Single(t => t.FilePath.EndsWith("ApiLite.Endpoints.g.cs", StringComparison.Ordinal));
        var model = consumer.Output.GetSemanticModel(endpoints);
        var call = endpoints.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => i.Expression.ToString()
                .EndsWith("GeneratedValidation.Validate", StringComparison.Ordinal));
        var bound = Assert.IsAssignableFrom<IMethodSymbol>(model.GetSymbolInfo(call).Symbol);
        Assert.Equal("IvtConsumer", bound.ContainingAssembly.Name);
    }

    [Fact(DisplayName = "the endpoints file gains the two CS0436 pragma lines around the validator call of a "
        + "validated body and nowhere else")]
    public void The_pragma_wraps_the_validator_call_only()
    {
        var consumer = Build("IvtConsumer", Consumer);
        var endpoints = consumer.Text("ApiLite.Endpoints.g.cs");

        Assert.Equal(1, GeneratorCompileHarness.Flat(endpoints).Split(Disable).Length - 1);
        Assert.Equal(1, GeneratorCompileHarness.Flat(endpoints).Split(Restore).Length - 1);

        var validated = Action(endpoints, "validated");
        var disable = validated.IndexOf(Disable, StringComparison.Ordinal);
        var call = validated.IndexOf("GeneratedValidation.Validate(", StringComparison.Ordinal);
        var restore = validated.IndexOf(Restore, StringComparison.Ordinal);
        Assert.True(disable >= 0 && disable < call && call < restore, validated);

        // An unvalidated body and a body-less endpoint carry no directive.
        Assert.DoesNotContain("#pragma", Action(endpoints, "plain"), StringComparison.Ordinal);
        Assert.DoesNotContain("#pragma", Action(endpoints, "ping"), StringComparison.Ordinal);
    }
}
