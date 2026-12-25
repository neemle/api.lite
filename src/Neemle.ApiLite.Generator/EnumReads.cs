using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Neemle.JsonLite.Emit;

namespace Neemle.ApiLite.Generator;

// The emitted codec reads a number into an enum by a cast, which takes any number of the underlying type. Every such
// cast is handed to JsonLiteAdapters.DefinedEnum, which refuses, in a request body, a number the enum does not define.
// A reader returns a cast for an enum and for nothing else.
internal static class EnumReads
{
    private const string Adapters = "global::Neemle.ApiLite.JsonLiteAdapters";

    internal static string Render(JsonLitePlan plan, string @namespace)
    {
        var document = JsonLiteEmitter.BuildDocument(plan, @namespace);
        var codecs = new Values<CsTypeDeclaration>(document.Types.Select(Guarded).ToArray());
        return (document with { Types = codecs }).Render();
    }

    private static CsTypeDeclaration Guarded(CsTypeDeclaration codecs) => codecs with
    {
        // Every method of the codec class has a body.
        Members = new Values<CsMember>(codecs.Members.Select(member =>
            member is CsMethod method ? method with { Body = Guarded(method.Body!) } : member).ToArray()),
    };

    private static CsBody Guarded(CsBody body) =>
        body with { Statements = new Values<CsStatement>(body.Statements.Select(Guarded).ToArray()) };

    // Only a return has a cast for its whole expression.
    private static CsStatement Guarded(CsStatement statement)
    {
        if (statement.Expression?.Kind == ExpressionKind.Cast)
            return statement with
            {
                Expression = CsEmit.TypeReference(Adapters).Member("DefinedEnum").Call(statement.Expression),
            };
        return statement.Body is null ? statement : statement with { Body = Guarded(statement.Body) };
    }
}
