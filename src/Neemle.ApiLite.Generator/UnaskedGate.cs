using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static partial class UnaskedGate
{
    private const string Mark = "[McpAccess(McpAccessClass.Unscoped, Reason = ...)]";

    internal const string NobodyAsked = "the tool authenticates nobody, so its model is never asked; add [Authorize], "
        + "or replace its [McpAccess] with " + Mark;

    private const string Shadowed = "it is never read: [CurrentUser] on the same parameter takes precedence; remove "
        + "one of them";

    private const string Read = "and a gate is read from the action or tool method only";

    private const string PutThere = ", " + Read + "; put it on that method";

    private const string Carries = ", " + Read + ", which carries its own; remove it";

    private const string OnAType = "it is on a type, and a gate is read from a method only; put it on each action or "
        + "tool, or remove it";

    private const string OnASignature = "it is on a parameter or return value" + PutThere;
    private const string OnASignatureOfOwn = "it is on a parameter or return value" + Carries;
    private const string OnTheAssembly = "it is on the assembly" + PutThere;
    private const string OnTheModule = "it is on the module" + PutThere;

    private const string Unserved = "it is not on an action or tool the generator serves (a verb or [McpTool] is not "
        + "inherited)";

    private const string NotServed = Unserved + PutThere + ", or remove it";
    private const string NotServedBesideOwn = Unserved + Carries;

    private const string Uncarried = "it is on an overridden, implemented or overriding declaration, and the served "
        + "method does not carry it; put it on that method";

    private const string New = "; or, if this method is meant to be public, declare it with 'new' instead of "
        + "'override'";

    private const string Contract = "; or, if this method is meant to be public, remove [Authorize] from the "
        + "declaration behind it";

    private const string CallerRead = "it is read only on a parameter of an action or [McpTool] method; anywhere else "
        + "the parameter gets what its caller passes, for a request body the client's value; ";

    private const string CallerValue = CallerRead + "move it there or remove it";

    private const string Referenced = "fix that assembly or remove the reference";

    private const string Reference = "; " + Referenced;

    private static readonly string[] Answers =
        [Referenced, "remove the reference to ", "declare the model and the gate", "[assembly: ApiLiteGate]"];

    private const string ToolAccessOnly = "only an [McpTool]'s [McpAccess] is read; put it on an [McpTool] method, "
        + "or remove it";

    private const string NoOwnAccess = "the served method carries no [McpAccess] of its own; put one on it, or "
        + "remove this one";

    private const string AccessBelow = Unserved + ", and only the served tool's [McpAccess] is read; remove it, or "
        + "serve this method with its own [McpTool]";

    internal static readonly DiagnosticDescriptor NeverAsked = new(
        "APILITE063", "An access attribute is written where nothing reads it",
        "{0}: the gate attribute [{1}] is never asked: {2}",
        "ApiLite", DiagnosticSeverity.Error, isEnabledByDefault: true);

    internal static string NobodyAuthenticated(string model, bool asks) =>
        "the tool authenticates nobody; add [Authorize]" + (asks ? "" : " and " + Asking(model))
        + ", or remove the gate and mark the tool " + Mark + " instead";

    private static string Asking(string model) =>
        "an [McpAccess] that asks about '" + model + "' (replacing an Unscoped one)";

    private sealed record Finding(string Carrier, string Gate, string Why, DeclarationLocation? Site);

    private sealed record Findings(
        EquatableArray<Finding> Attributes, EquatableArray<string> Models,
        EquatableArray<GateArguments.Finding> Arguments)
    {
        internal static Findings None { get; } = new(
            EquatableArray<Finding>.Empty, EquatableArray<string>.Empty, EquatableArray<GateArguments.Finding>.Empty);
    }

    private enum Place { Method, Signature, Type, Assembly, Module, Other }

    private sealed record Use(
        INamedTypeSymbol Class, ISymbol Target, Place Place, AttributeData? Data, DeclarationLocation? Site);

    internal static void Register(
        IncrementalGeneratorInitializationContext context, IncrementalValueProvider<bool> standDown,
        IncrementalValueProvider<ModelDeclarations> declarations) =>
        context.RegisterApiLiteOutput(
            context.CompilationProvider.Combine(declarations).ReadUnlessStoodDown(
                standDown, static (pair, cancellation) => Find(pair.Left, pair.Right, cancellation), Findings.None),
            Report);

    private static Findings Find(
        Compilation compilation, ModelDeclarations declarations, CancellationToken cancellation)
    {
        var scope = new AccessScope(compilation, declarations);
        return new Findings(
            new Search(scope).Run(cancellation), UndeclaredLibraryModel.Find(scope, cancellation),
            GateArguments.Find(scope, cancellation));
    }

    private static void Report(SourceProductionContext spc, Findings findings)
    {
        foreach (var finding in findings.Attributes)
            spc.ReportDiagnostic(Diagnostic.Create(
                NeverAsked, finding.Site?.ToLocation(), finding.Carrier, finding.Gate, finding.Why));
        UndeclaredLibraryModel.Report(spc, findings.Models);
        GateArguments.Report(spc, findings.Arguments);
    }
}
