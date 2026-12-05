using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-62: [Required] on a bool?, an enum? or a DateOnly? treats only null as absent: false, the first member of the
// enum and the default date are values a caller can mean, so they are present. [Required] on an Optional<T> is a
// meaningless combination that gets no rule. Every other nullable value type keeps its rule (null or default).
[Trait("Layer", "Unit")]
public sealed class NullableRequiredRuleTests
{
    private static (Type Body, Func<object, string?> Validate, Compilation Compiled) Build(string propertyType)
    {
        var compilation = GeneratorCompileHarness.Compile("NullableRequiredRule", $$"""
            using System;
            using Neemle.ApiLite;
            using Neemle.ApiLite.Validation;
            namespace Probe;
            public enum State { First = 0, Second = 1 }
            public sealed class Body
            {
                [Required] public Guid Anchor { get; set; }
                [Required] public {{propertyType}} Choice { get; set; }
            }
            """, GeneratorCompileHarness.PlatformReferences());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var assembly = GeneratorCompileHarness.EmitAndLoad(
            GeneratorCompileHarness.Run(compilation, new ValidationGenerator()));
        var type = assembly.GetType("Probe.Body")!;
        var validate = assembly.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!
            .GetMethod("Validate", [type])!;
        return (type, body => (string?)validate.Invoke(null, [body]), compilation);
    }

    private static object Body(Type type, object? choice)
    {
        var body = Activator.CreateInstance(type)!;
        type.GetProperty("Anchor")!.SetValue(body, Guid.NewGuid());
        type.GetProperty("Choice")!.SetValue(body, choice);
        return body;
    }

    public static TheoryData<string, object?> Present => new()
    {
        { "bool?", false },
        { "bool?", true },
        { "DateOnly?", default(DateOnly) },
        { "DateOnly?", new DateOnly(2026, 12, 5) },
    };

    [Theory(DisplayName = "a value of a bool? or a DateOnly?, the default one included, is present")]
    [MemberData(nameof(Present))]
    public void A_value_is_present(string propertyType, object? value)
    {
        var (type, validate, _) = Build(propertyType);

        Assert.Null(validate(Body(type, value)));
    }

    [Theory(DisplayName = "an enum? holding its first member (the default) or another member is present")]
    [InlineData(0)]
    [InlineData(1)]
    public void An_enum_member_is_present(int member)
    {
        var (type, validate, _) = Build("State?");
        var state = Enum.ToObject(type.Assembly.GetType("Probe.State")!, member);

        Assert.Null(validate(Body(type, state)));
    }

    [Theory(DisplayName = "an absent bool?, enum? and DateOnly? is refused as <Prop> is required")]
    [InlineData("bool?")]
    [InlineData("State?")]
    [InlineData("DateOnly?")]
    public void Null_is_absent(string propertyType)
    {
        var (type, validate, _) = Build(propertyType);

        Assert.Equal("Choice is required", validate(Body(type, null)));
    }

    [Theory(DisplayName = "the other nullable value types keep their rule: null and the default are both absent")]
    [InlineData("int?")]
    [InlineData("Guid?")]
    [InlineData("DateTime?")]
    public void The_other_nullable_types_keep_their_rule(string propertyType)
    {
        var (type, validate, _) = Build(propertyType);
        var underlying = Nullable.GetUnderlyingType(type.GetProperty("Choice")!.PropertyType)!;

        Assert.Equal("Choice is required", validate(Body(type, null)));
        Assert.Equal("Choice is required", validate(Body(type, Activator.CreateInstance(underlying))));
    }

    [Fact(DisplayName = "[Required] on an Optional<bool?> adds no rule: the other rule of the type is the only one")]
    public void Required_on_an_optional_adds_no_rule()
    {
        var (type, validate, compiled) = Build("Neemle.ApiLite.Optional<bool?>");

        var rules = ValidationGenerator.RuledProperties(compiled.GetTypeByMetadataName("Probe.Body")!).ToArray();
        Assert.Equal(new[] { "Anchor" }, rules);
        var body = Activator.CreateInstance(type)!;
        type.GetProperty("Anchor")!.SetValue(body, Guid.NewGuid());
        Assert.Null(validate(body));
    }
}
