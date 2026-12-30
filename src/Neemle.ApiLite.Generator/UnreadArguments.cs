using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.ApiLite.Generator;

// A generator does not see what another generator writes, so an attribute argument that names it has no value here, and
// a reader would check or publish a default in its place. This is the one place that says which arguments those are:
// for the readers that leave such an attribute out, and for the report of every attribute the generators read.
internal static class UnreadArguments
{
    // Not configurable: with it suppressed a build would ship the default that stands where the value should.
    internal static readonly DiagnosticDescriptor CannotRead = new(
        "APILITE070", "An attribute argument the generator cannot read",
        "'{1}' in [{0}] cannot be read by the generator, such as a constant another source generator writes, which a "
        + "generator does not see, so a default would stand in its place. Write a literal or a const that is not "
        + "generated, and name only types that are not generated.",
        "ApiLite", DiagnosticSeverity.Error, true, null, null, WellKnownDiagnosticTags.NotConfigurable);

    // Whether an attribute written in source holds an argument with no value here. A referenced one is read as it is.
    internal static bool Any(AttributeData a) =>
        a.ApplicationSyntaxReference is not null
        && (Dropped(a) || a.ConstructorArguments.Any(IsUnread) || a.NamedArguments.Any(x => IsUnread(x.Value)));

    // An argument of an unknown type fails the constructor of an attribute in source, and then no argument is given.
    internal static bool Dropped(AttributeData a) =>
        ((AttributeSyntax)a.ApplicationSyntaxReference!.GetSyntax()).ArgumentList is { Arguments.Count: > 0 }
        && a.ConstructorArguments.Length + a.NamedArguments.Length == 0;

    // A constant another generator supplies is an error value here, and a type it supplies an error type.
    internal static bool IsUnread(TypedConstant value) => value.Kind switch
    {
        TypedConstantKind.Error => true,
        TypedConstantKind.Array => !value.IsNull && value.Values.Any(IsUnread),
        TypedConstantKind.Type => value.Value is ITypeSymbol { TypeKind: TypeKind.Error },
        _ => false,
    };

    internal static void Register(
        IncrementalGeneratorInitializationContext context, IncrementalValueProvider<bool> standDown)
    {
        var found = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (n, _) => n is AttributeSyntax written && MayHoldOne(written),
                static (ctx, _) => (AttributeSyntax)ctx.Node)
            .ReadNodesUnlessStoodDown(standDown, context.CompilationProvider, static (c, node, cancellation) =>
                Read(c, node, cancellation))
            .SelectMany(static (x, _) => x)
            .Collect();
        context.RegisterApiLiteOutput(found, static (spc, all) =>
        {
            foreach (var (attribute, written, at) in all)
                spc.ReportDiagnostic(Diagnostic.Create(CannotRead, at.Where(), attribute, written));
        });
    }

    // A literal can always be read, so an attribute of literals alone is never bound.
    private static bool MayHoldOne(AttributeSyntax written) =>
        written.ArgumentList?.Arguments.Any(x => x.Expression is not LiteralExpressionSyntax) == true;

    internal static ImmutableArray<(string Attribute, string Written, ValidationGenerator.Place At)> Read(
        Compilation compilation, AttributeSyntax written, CancellationToken cancellation)
    {
        if (!compilation.ContainsSyntaxTree(written.SyntaxTree)) return [];
        var model = compilation.GetSemanticModel(written.SyntaxTree);
        var unread = written.ArgumentList!.Arguments
            .Where(x => !Readable(model, x.Expression, cancellation)).ToArray();
        // The class of an attribute is a named type, an error type where it cannot be resolved.
        var type = (INamedTypeSymbol)model.GetTypeInfo(written, cancellation).Type!;
        if (unread.Length == 0 || !IsRead(compilation, type, model, written)) return [];
        var name = ValidationGenerator.AttributeName(type);
        return
        [
            .. unread.Select(x =>
                (name, x.Expression.ToString(), ValidationGenerator.Place.Of(x.Expression.GetLocation()))),
        ];
    }

    // Whether the generators read the arguments of such an attribute: one of theirs, of the two serializers, a class
    // derived from either, a declared gate, or assembly metadata under one of their keys. [ApiParam] is reported
    // on its own.
    private static bool IsRead(
        Compilation compilation, INamedTypeSymbol type, SemanticModel model, AttributeSyntax written)
    {
        if (type.ToDisplayString() == "System.Reflection.AssemblyMetadataAttribute")
            return model.GetConstantValue(written.ArgumentList!.Arguments[0].Expression).Value is string key
                && key.StartsWith("Neemle.ApiLite.", System.StringComparison.Ordinal);
        for (var at = type; at is not null; at = at.BaseType)
        {
            if (IsReadSpace(at.ContainingNamespace.ToDisplayString() + "."))
                return at.ToDisplayString() != ApiParams.AttributeName;
        }

        return new GateFamily(compilation, compilation.SourceModule.ReferencedAssemblySymbols.ToArray())
            .Match(type) is not null;
    }

    private static bool IsReadSpace(string space) =>
        space.StartsWith("Neemle.ApiLite.", System.StringComparison.Ordinal)
        || space.StartsWith("Neemle.JsonLite.", System.StringComparison.Ordinal)
        || space.StartsWith("System.Text.Json.Serialization.", System.StringComparison.Ordinal);

    private static bool Readable(SemanticModel model, ExpressionSyntax written, CancellationToken cancellation) =>
        written switch
        {
            TypeOfExpressionSyntax named => Known(model.GetTypeInfo(named.Type, cancellation).Type!),
            ImplicitArrayCreationExpressionSyntax made =>
                All(model, made.Initializer.Expressions, cancellation),
            ArrayCreationExpressionSyntax made =>
                All(model, made.Initializer?.Expressions ?? default, cancellation),
            CollectionExpressionSyntax listed => All(
                model, listed.Elements.OfType<ExpressionElementSyntax>().Select(x => x.Expression), cancellation),
            CastExpressionSyntax cast => Known(model.GetTypeInfo(cast.Type, cancellation).Type!)
                && Readable(model, cast.Expression, cancellation),
            PostfixUnaryExpressionSyntax forgiven => Readable(model, forgiven.Operand, cancellation),
            _ => model.GetConstantValue(written, cancellation).HasValue,
        };

    private static bool All(
        SemanticModel model, IEnumerable<ExpressionSyntax> listed, CancellationToken cancellation) =>
        listed.All(x => Readable(model, x, cancellation));

    private static bool Known(ITypeSymbol type) =>
        type.TypeKind != TypeKind.Error && (type is not IArrayTypeSymbol array || Known(array.ElementType));
}
