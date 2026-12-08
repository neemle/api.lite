using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Neemle.ApiLite.Generator;

internal sealed record DeclarationLocation(string Path, TextSpan Span, LinePositionSpan Lines)
{
    internal static DeclarationLocation Of(AttributeData attribute)
    {
        var reference = attribute.ApplicationSyntaxReference!;
        return new DeclarationLocation(
            reference.SyntaxTree.FilePath, reference.Span, reference.SyntaxTree.GetLineSpan(reference.Span).Span);
    }

    internal Location ToLocation() => Location.Create(Path, Span, Lines);
}
