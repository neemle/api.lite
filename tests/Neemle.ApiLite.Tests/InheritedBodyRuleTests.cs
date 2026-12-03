// Provenance: APIL-34, ported from branch commit b1ffba0 (APIL-7 FULL round 1, F2). A body type's rules include those its
// base types declare on properties the validator can read, and a property's rules include those of the properties it
// overrides, so a derived body gets a validator overload and an endpoint validation call for a rule its base declares.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class InheritedBodyRuleTests
{
    private const string Call = "Neemle.ApiLite.Validation.GeneratedValidation.Validate(";

    [Theory]
    [InlineData("class")]
    [InlineData("record")]
    public void Derived_body_is_validated_with_the_rules_its_base_declares(string kind)
    {
        var run = Generate($$"""
            public {{kind}} Base
            {
                [Required] public Guid Id { get; init; }
                [Email] public string Mail { get; init; } = "";
            }

            public sealed {{kind}} Payload : Base
            {
                [MinLength(2)] public string Name { get; init; } = "";
            }
            """, "Probe.Payload", "Payload");

        AssertCompiles(run);
        var payload = Overload(run.Text("ApiLite.Validators.g.cs"), "Probe.Payload");
        Assert.Contains("Name must be at least 2 characters", payload, StringComparison.Ordinal);
        Assert.Contains("Id is required", payload, StringComparison.Ordinal);
        Assert.Contains("Mail must be a valid email", payload, StringComparison.Ordinal);
        Assert.Contains(Call, GeneratorCompileHarness.Flat(run.Text("ApiLite.Endpoints.g.cs")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("class")]
    [InlineData("record")]
    public void Body_with_no_rule_of_its_own_is_validated_for_a_rule_only_its_base_declares(string kind)
    {
        var run = Generate($$"""
            public {{kind}} Base { [MaxLength(3)] public string Code { get; init; } = ""; }
            public sealed {{kind}} Payload : Base { public string Free { get; init; } = ""; }
            """, "Probe.Payload", "Payload");

        AssertCompiles(run);
        Assert.Contains("Code must be at most 3 characters", Overload(run.Text("ApiLite.Validators.g.cs"), "Probe.Payload"),
            StringComparison.Ordinal);
        Assert.Contains(Call, GeneratorCompileHarness.Flat(run.Text("ApiLite.Endpoints.g.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public void Rules_come_from_every_level_of_the_base_chain()
    {
        var run = Generate("""
            public class Root { [Required] public Guid RootId { get; init; } }
            public class Middle : Root { [Email] public string Mail { get; init; } = ""; }
            public sealed class Payload : Middle { [MaxLength(4)] public string Name { get; init; } = ""; }
            """, "Probe.Payload", "Payload");

        AssertCompiles(run);
        var payload = Overload(run.Text("ApiLite.Validators.g.cs"), "Probe.Payload");
        Assert.Contains("RootId is required", payload, StringComparison.Ordinal);
        Assert.Contains("Mail must be a valid email", payload, StringComparison.Ordinal);
        Assert.Contains("Name must be at most 4 characters", payload, StringComparison.Ordinal);
    }

    [Fact]
    public void Override_keeps_the_rule_of_the_property_it_overrides_once()
    {
        var run = Generate("""
            public abstract class Base
            {
                [Required] public virtual string Name { get; init; } = "";
            }

            public class Middle : Base
            {
                public override string Name { get; init; } = "";
            }

            public sealed class Payload : Base
            {
                [Required] public override string Name { get; init; } = "";
            }

            public sealed class Bare : Base
            {
                public override string Name { get; init; } = "";
            }

            public sealed class Deep : Middle
            {
                public override string Name { get; init; } = "";
            }

            public sealed class Inherited : Middle
            {
                public string Other { get; init; } = "";
            }
            """, "Probe.Bare", "Bare");

        AssertCompiles(run);
        var validators = run.Text("ApiLite.Validators.g.cs");
        Assert.Equal(1, Count(Overload(validators, "Probe.Payload"), "Name is required"));
        Assert.Equal(1, Count(Overload(validators, "Probe.Bare"), "Name is required"));
        Assert.Equal(1, Count(Overload(validators, "Probe.Deep"), "Name is required"));
        Assert.Equal(1, Count(Overload(validators, "Probe.Inherited"), "Name is required"));
    }

    [Fact]
    public void Base_indexer_with_a_rule_is_not_a_rule_and_gives_the_body_no_validator()
    {
        var run = Generate("""
            public class Base { [Required] public string this[int index] { get => ""; set { } } }
            public sealed class Payload : Base { public string Free { get; set; } = ""; }
            """, "Probe.Payload", "Payload");

        AssertCompiles(run);
        Assert.DoesNotContain("Validate(global::Probe.Payload d)", run.Text("ApiLite.Validators.g.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain(Call, GeneratorCompileHarness.Flat(run.Text("ApiLite.Endpoints.g.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public void Rules_of_a_base_and_of_its_override_with_different_bounds_both_apply()
    {
        var run = Generate("""
            public class Base { [MinLength(10)] public virtual string Name { get; init; } = ""; }
            public sealed class Payload : Base { [MinLength(2)] public override string Name { get; init; } = ""; }
            """, "Probe.Payload", "Payload");

        AssertCompiles(run);
        var payload = Overload(run.Text("ApiLite.Validators.g.cs"), "Probe.Payload");
        Assert.Contains("Name must be at least 10 characters", payload, StringComparison.Ordinal);
        Assert.Contains("Name must be at least 2 characters", payload, StringComparison.Ordinal);
    }

    [Fact]
    public void Base_rule_on_a_type_parameter_property_follows_the_closed_base_type()
    {
        var run = Generate("""
            public class Base<T> { [Required] public T Id { get; init; } = default!; }
            public sealed class Payload : Base<Guid> { public string Free { get; init; } = ""; }
            """, "Probe.Payload", "Payload");

        AssertCompiles(run);
        Assert.Contains("Id is required", Overload(run.Text("ApiLite.Validators.g.cs"), "Probe.Payload"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("public new string Name;")]
    [InlineData("public new void Name() { }")]
    [InlineData("public new class Name { }")]
    public void Base_property_hidden_by_any_kind_of_member_is_not_a_rule(string member)
    {
        var run = Generate($$"""
            public class Base { [Required] public string Name { get; set; } = ""; }
            public sealed class Payload : Base
            {
                {{member}}
                [Email] public string Contact { get; set; } = "";
            }
            """, "Probe.Payload", "Payload");

        AssertCompiles(run);
        var payload = Overload(run.Text("ApiLite.Validators.g.cs"), "Probe.Payload");
        Assert.DoesNotContain("Name is required", payload, StringComparison.Ordinal);
        Assert.Contains("Contact must be a valid email", payload, StringComparison.Ordinal);
    }

    [Fact]
    public void Override_the_validator_cannot_read_does_not_inherit_the_rule_of_the_property_it_overrides()
    {
        var run = Generate("""
            public class Base<T>
            {
                [Required] protected virtual string Name { get; set; } = "";
                [Required] public virtual string Open { get; set; } = "";
            }

            public sealed class Payload : Base<int>
            {
                protected override string Name { get; set; } = "";
                public override string Open { get; set; } = "";
            }
            """, "Probe.Payload", "Payload");

        AssertCompiles(run);
        var payload = Overload(run.Text("ApiLite.Validators.g.cs"), "Probe.Payload");
        Assert.DoesNotContain("Name is required", payload, StringComparison.Ordinal);
        Assert.Contains("Open is required", payload, StringComparison.Ordinal);
    }

    [Fact]
    public void Base_property_the_validator_cannot_read_is_not_a_rule()
    {
        var run = Generate("""
            public class Base<T>
            {
                [Required] private string Hidden { get; set; } = "";
                [Required] protected string Guarded { get; set; } = "";
                [Required] public string Shadowed { get; set; } = "";
                [Required] public static string Shared { get; set; } = "";
                [Required] public string Locked { private get; set; } = "";
                public T? Extra { get; set; }
                public string Echo => Hidden + Guarded + Locked;
            }

            public sealed class Payload : Base<int>
            {
                public new string Shadowed { get; set; } = "";
            }
            """, "Probe.Payload", "Payload");

        AssertCompiles(run);
        Assert.DoesNotContain("Validate(global::Probe.Payload d)", run.Text("ApiLite.Validators.g.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain(Call, GeneratorCompileHarness.Flat(run.Text("ApiLite.Endpoints.g.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public void Base_property_hidden_by_a_member_of_a_more_derived_type_is_not_a_rule_but_the_member_is()
    {
        var run = Generate("""
            public class Base { [Required] public string Name { get; set; } = ""; }
            public class Middle : Base { public new string Name { get; set; } = ""; }
            public sealed class Payload : Middle { [Email] public string Contact { get; set; } = ""; }
            """, "Probe.Payload", "Payload");

        AssertCompiles(run);
        var payload = Overload(run.Text("ApiLite.Validators.g.cs"), "Probe.Payload");
        Assert.DoesNotContain("Name is required", payload, StringComparison.Ordinal);
        Assert.Contains("Contact must be a valid email", payload, StringComparison.Ordinal);
    }

    [Fact]
    public void Internal_getter_of_a_base_in_the_same_assembly_is_a_rule()
    {
        var run = Generate("""
            public class Base
            {
                [Required] public string Reserved { internal get; set; } = "";
                [Required] internal string Local { get; set; } = "";
                [Required] protected internal string Mixed { get; set; } = "";
            }

            public sealed class Payload : Base { public string Free { get; set; } = ""; }
            """, "Probe.Payload", "Payload");

        AssertCompiles(run);
        var payload = Overload(run.Text("ApiLite.Validators.g.cs"), "Probe.Payload");
        Assert.Contains("Reserved is required", payload, StringComparison.Ordinal);
        Assert.Contains("Local is required", payload, StringComparison.Ordinal);
        Assert.Contains("Mixed is required", payload, StringComparison.Ordinal);
    }

    [Fact]
    public void Public_getter_of_a_base_in_a_referenced_assembly_is_a_rule_and_an_internal_one_is_not()
    {
        var references = References();
        var contracts = GeneratorCompileHarness.Compile(
            "InheritedContracts",
            """
            using Neemle.ApiLite.Validation;

            namespace Contracts;

            public class Base
            {
                [Required] public string Visible { get; set; } = "";
                [Required] public string Reserved { internal get; set; } = "";
                [Required] internal string Local { get; set; } = "";
                [Required] protected internal string Mixed { get; set; } = "";
            }
            """,
            references);
        Assert.DoesNotContain(contracts.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        using var image = new MemoryStream();
        var emitted = contracts.Emit(image);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));

        var run = Generate("""
            public sealed class Payload : Contracts.Base { public string Free { get; set; } = ""; }
            """, "Probe.Payload", "Payload", references.Append(MetadataReference.CreateFromImage(image.ToArray())));

        AssertCompiles(run);
        var payload = Overload(run.Text("ApiLite.Validators.g.cs"), "Probe.Payload");
        Assert.Contains("Visible is required", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("Reserved", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("Local", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("Mixed", payload, StringComparison.Ordinal);
        Assert.Contains(Call, GeneratorCompileHarness.Flat(run.Text("ApiLite.Endpoints.g.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public void Referenced_base_with_only_unreadable_rules_gives_a_derived_body_no_validator()
    {
        var references = References();
        var contracts = GeneratorCompileHarness.Compile(
            "InheritedContractsClosed",
            """
            using Neemle.ApiLite.Validation;

            namespace Contracts;

            public class Base
            {
                [Required] public string Reserved { internal get; set; } = "";
                [Required] internal string Local { get; set; } = "";
            }
            """,
            references);
        using var image = new MemoryStream();
        var emitted = contracts.Emit(image);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));

        var run = Generate("""
            public sealed class Payload : Contracts.Base { public string Free { get; set; } = ""; }
            """, "Probe.Payload", "Payload", references.Append(MetadataReference.CreateFromImage(image.ToArray())));

        AssertCompiles(run);
        Assert.DoesNotContain("Validate(global::Probe.Payload d)", run.Text("ApiLite.Validators.g.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain(Call, GeneratorCompileHarness.Flat(run.Text("ApiLite.Endpoints.g.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public void Generic_body_with_a_rule_only_on_its_base_still_gets_no_overload_and_compiles()
    {
        var run = Generate("""
            public class LocalBase { [Required] public string Name { get; init; } = ""; }
            public sealed class Derived<T> : LocalBase { public T? Extra { get; init; } }
            """, "Probe.Derived<System.Guid>", "Derived");

        AssertCompiles(run);
        Assert.DoesNotContain("Derived", run.Text("ApiLite.Validators.g.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain(Call, GeneratorCompileHarness.Flat(run.Text("ApiLite.Endpoints.g.cs")), StringComparison.Ordinal);
    }

    // The body of the one Validate overload for the type, from its parameter to its closing "return null".
    private static string Overload(string validators, string type)
    {
        var start = validators.IndexOf("Validate(global::" + type + " d)", StringComparison.Ordinal);
        Assert.True(start >= 0, "no validator for " + type + ":\n" + validators);
        var rest = validators[start..];
        return rest[..rest.IndexOf("return null", StringComparison.Ordinal)];
    }

    private static int Count(string text, string part)
    {
        var n = 0;
        for (var i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + 1, StringComparison.Ordinal)) n++;
        return n;
    }

    private static void AssertCompiles(GeneratorCompileHarness.Outcome run)
    {
        var errors = run.Diagnostics.Concat(run.Output.GetDiagnostics())
            .Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors.Select(d => d.ToString())));
    }

    private static MetadataReference[] References() => GeneratorCompileHarness.PlatformReferencesWith(
        new[] { typeof(ApiControllerAttribute).Assembly.Location, typeof(InheritedBodyRuleTests).Assembly.Location });

    private static GeneratorCompileHarness.Outcome Generate(string declarations, string bodyType, string jsonMember) =>
        Generate(declarations, bodyType, jsonMember, References());

    private static GeneratorCompileHarness.Outcome Generate(
        string declarations, string bodyType, string jsonMember, IEnumerable<MetadataReference> references)
    {
        var compilation = GeneratorCompileHarness.Compile("InheritedBodyRule", $$"""
            using System;
            using System.Text.Json;
            using System.Text.Json.Serialization;
            using System.Text.Json.Serialization.Metadata;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;
            using Neemle.ApiLite.Validation;

            namespace Probe;

            // A body with a rule of its own, so the validators file exists whether or not the probe type gets an overload.
            public sealed record Anchor([property: Required] Guid AnchorId);

            {{declarations}}

            public sealed class ProbeJson : JsonSerializerContext
            {
                public ProbeJson() : base(null) { }
                public static ProbeJson Default { get; } = new();
                protected override JsonSerializerOptions? GeneratedSerializerOptions => null;
                public override JsonTypeInfo? GetTypeInfo(Type type) => null;
                public JsonTypeInfo<{{bodyType}}> {{jsonMember}} => throw new NotSupportedException();
            }

            [ApiController("probe")]
            public sealed class ProbeController
            {
                [Post("")]
                public Task<IResult> Create({{bodyType}} body) => Task.FromResult<IResult>(Results.NoContent());
            }
            """, references);
        Assert.DoesNotContain(compilation.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        return GeneratorCompileHarness.Run(compilation, new ApiGenerator(), new ValidationGenerator());
    }
}
