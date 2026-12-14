using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class OneOfSet
{
    private const string NoValue = "a set that holds at least one value";

    internal static EquatableArray<string> Values(AttributeData attribute) => Read(attribute).Values;

    internal static string? Problem(AttributeData attribute) => Read(attribute).Problem;

    private static (EquatableArray<string> Values, string? Problem) Read(AttributeData attribute)
    {
        if (attribute.ConstructorArguments is not [var argument]) return Refused(NoValue);
        if (argument.Kind == TypedConstantKind.Array)
        {
            var texts = ApiParams.Texts(argument);
            return texts.IsEmpty ? Refused(NoValue) : (texts, null);
        }

        var vocabulary = ApiParams.Vocabulary(argument.Value);
        return ApiParams.Admits(vocabulary) ? (vocabulary.Members, null) : Refused(
            "a vocabulary that [ApiParam] ValuesFrom reads, an enum with members, no [Flags] and no two names for one "
            + "value (" + (vocabulary.TypeName.Length == 0 ? "no type is named" : vocabulary.TypeName + " is not one")
            + ")");
    }

    private static (EquatableArray<string> Values, string? Problem) Refused(string why) =>
        (ImmutableArray<string>.Empty, why);
}
