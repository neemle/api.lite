using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// The two build properties of validation, read and judged in one place. ValidationGenerator reports a value that is not
// accepted; every other reader takes the two answers from Provider and reports nothing.
internal sealed record ValidationOptions(
    bool PublishExisting, bool ListErrors, EquatableArray<ValidationOptions.Invalid> Refused)
{
    internal sealed record Invalid(string Property, string Value, string Accepted, string Used);

    internal static IncrementalValueProvider<ValidationOptions> Provider(
        IncrementalGeneratorInitializationContext context) =>
        context.AnalyzerConfigOptionsProvider.Select(
            static (options, _) => From(ApiLiteBindings.From(options.GlobalOptions)));

    internal static ValidationOptions From(ApiLiteBindings bindings)
    {
        var refused = ImmutableArray.CreateBuilder<Invalid>();
        var publish = Chosen(
            "ApiLitePublishValidation", bindings.PublishValidation, ("false", "true"), refused);
        var list = Chosen(
            "ApiLiteValidationErrors", bindings.ValidationErrors, ("first", "list"), refused);
        return new ValidationOptions(publish, list || !list, refused.ToImmutable());
    }

    // Whether the value is the one that is not the default. A value that is neither is read as the default, and noted.
    private static bool Chosen(
        string property, string value, (string Default, string Other) accepted,
        ImmutableArray<Invalid>.Builder refused)
    {
        if (value.Equals(accepted.Other, StringComparison.OrdinalIgnoreCase)) return true;
        if (!value.Equals(accepted.Default, StringComparison.OrdinalIgnoreCase))
            refused.Add(new Invalid(
                property, value, "'" + accepted.Default + "' or '" + accepted.Other + "'", accepted.Default));
        return false;
    }
}
