using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Gen = Neemle.ApiLite.Generator.McpToolEmit;

namespace Neemle.ApiLite.Generator;

// APIL-9: a body shape a tool binds member by member is checked by the same generated validator the REST endpoint
// calls, when and only when ValidationGenerator.HasValidator says an overload exists for the type (the one predicate
// REST asks too) and every property a rule is on is a member the wrapper binds. A refusal is the tool error with the
// validator's own text, the REST wording. A shape whose rules cannot be checked is not called and is reported with
// APILITE030 at the parameter, as a REST body is.
public sealed partial class McpToolGenerator
{
    // The expression the action receives for a body shape: the built shape itself when no call is emitted, otherwise a
    // local of the built shape whose validation is added to checks, which the wrapper writes after its admission and
    // before it calls the action. The checks of the demanded members follow the rules; in list mode they join the
    // rules' errors, with or without a validator.
    private CsExpression ValidatedBody(
        List<Diagnostic> notes, Compilation compilation, IParameterSymbol parameter, string tool,
        INamedTypeSymbol shape, int index, CsExpression built, List<CsStatement> checks, ShapeArguments extras)
    {
        var listing = ValidationOptions.From(B).ListErrors;
        var ruled = ValidationGenerator.HasRules(shape, B.IgnoreNames);
        var called = ruled && CallsValidator(shape, compilation);
        if (ruled && !called) ReportUnchecked(notes, compilation, parameter, tool, shape);
        if (listing && (called || extras.Lists.Count + extras.Marked.Count > 0))
            return CallCollector(index, built, checks, extras, called);
        var passed = called ? CallValidator(index, built, checks) : built;
        checks.AddRange(DemandedSent(extras));
        return passed;
    }

    private static void ReportUnchecked(
        List<Diagnostic> notes, Compilation compilation, IParameterSymbol parameter, string tool,
        INamedTypeSymbol shape)
    {
        // A parameter of an action in a referenced assembly has no place in this compilation: a metadata reference
        // keeps none, and a compilation reference keeps one in a tree this compilation does not hold, which a
        // diagnostic may not name.
        var where = parameter.Locations
            .FirstOrDefault(l => l.IsInSource && compilation.ContainsSyntaxTree(l.SourceTree!)) ?? Location.None;
        var route = $"tools/call {tool}";
        if (ValidationGenerator.NoValidatorReason(shape, compilation.Assembly) is { } reason)
        {
            notes.Add(ReferenceRemedy.Create(
                ApiGenerator.UncheckedBodyValidation, where, !IsOwn(parameter, compilation), parameter.Name,
                Carrier(parameter.ContainingSymbol.Name, parameter, compilation), route, shape.ToDisplayString(),
                reason));
        }
        else if (ValidationGenerator.HasValidator(shape, compilation.Assembly))
        {
            // A validator the wrapper does not call: a rule is on a member the tool never sets.
            var loose = UnboundRules(shape)!;
            var arguments = UnboundArguments(parameter.Name, route, shape, loose);
            notes.Add(InheritedFrom(shape, loose, compilation) is { } tail
                ? ReferenceRemedy.Told(UnboundBodyRule, where, tail, arguments)
                : Diagnostic.Create(UnboundBodyRule, where, arguments));
        }
    }

    // The positional members of the shape marked required that may be null, each with the argument names the tool reads
    // it under: the binding takes null for one, so only a look at what the call sent tells that it was left out.
    private (string Member, string[] Names, string? Helper)[] MarkedSent(
        string parameter, ImmutableArray<IPropertySymbol> members,
        IReadOnlyDictionary<string, ImmutableArray<string>> aliases) =>
        members
            .Where(member => member.Name.Length == 0 && McpReadGuards.AsksSent(member, !B.UsesJsonLite))
            .Select(member => (
                Casing.Camel(member.Name),
                aliases.TryGetValue(parameter + "." + member.Name, out var spelt)
                    ? spelt.ToArray()
                    : new[] { Casing.Camel(member.Name) },
                BinderFor(member.Type)?.Helper))
            .ToArray();

    // What a call can leave out of the shape: each with its name in a validator error, the local that takes its text
    // and the test that the call left it out. A non-nullable list member has no value of its own, so it is refused when
    // left out or sent as null, and a marked member that may be null only when left out; tools/list publishes both as
    // required, a marked one only when it has one name. The other members are refused where they are bound.
    private IEnumerable<(string Member, string Local, CsExpression Sent)> Demanded(ShapeArguments extras)
    {
        for (var at = 0; at < extras.Lists.Count; at++)
        {
            var (member, argument) = extras.Lists[at];
            var unsent = $"__unsent{extras.Ordinal}_{at}";
            yield return (member, unsent, Unsent(argument, unsent));
        }

        for (var at = 0; at < extras.Marked.Count; at++)
        {
            var (member, names, helper) = extras.Marked[at];
            var omitted = $"__omitted{extras.Ordinal}_{at}";
            var sent = McpReadGuards.Omitted(Args, Cs.Id("__a"), names, helper);
            yield return (member, omitted, Gen.Is(sent, Gen.Capture(omitted)));
        }
    }

    // First-error mode: the first of them answers, after the rules of the shape.
    private IEnumerable<CsStatement> DemandedSent(ShapeArguments extras) =>
        Demanded(extras).Select(demand => Guard(demand.Sent, Cs.Return(Invalid(Cs.Id(demand.Local)))));

    private CsExpression Unsent(string argument, string captured) =>
        Gen.Is(Args.Member("Unsent").Call(Cs.Id("__a"), Cs.Literal(argument)), Gen.Capture(captured));

    // Whether the wrapper calls the validator for the shape: the one predicate behind the call and behind what
    // tools/list states about the shape's members.
    private static bool CallsValidator(INamedTypeSymbol shape, Compilation compilation) =>
        ValidationGenerator.NoValidatorReason(shape, compilation.Assembly) is null
        && ValidationGenerator.HasValidator(shape, compilation.Assembly)
        && UnboundRules(shape) is null;

    // The local, the validator's call and the refusal: the shape built, its text (null when it passes), and the tool
    // error that carries the text, as the REST endpoint answers with it.
    private CsExpression CallValidator(int index, CsExpression built, List<CsStatement> checks)
    {
        var local = $"__body{index}";
        var name = "__verr" + index;
        var error = Cs.Id(name);
        checks.Add(Cs.Var(local, built));
        // A contracts assembly that grants this one InternalsVisibleTo exposes its own internal GeneratedValidation
        // too; the call binds this compilation's class and CS0436 says so, as it does on the REST side.
        checks.Add(EndpointEmit.PragmaWarning(DirectiveAction.Disable, "CS0436"));
        checks.Add(Cs.Var(name, Gen.TypeRef("Neemle.ApiLite.Validation.GeneratedValidation")
            .Member("Validate").Call(Cs.Id(local))));
        checks.Add(EndpointEmit.PragmaWarning(DirectiveAction.Restore, "CS0436"));
        checks.Add(Guard(Gen.IsNot(error, Cs.ConstantPattern(Cs.Literal(null))),
            Cs.Return(ToolError(error, Envelope(ErrorKind("Validation"), error)))));
        return Cs.Id(local);
    }

    // List mode (APIL-129): Collect in the place of Validate, so a [Check] still runs once. The text of the tool error
    // is the first message, as in first-error mode, and its envelope lists every error. The first body with errors
    // answers. A demanded member the call leaves out is one more error, after those of the rules; a shape with no
    // validator to call collects only those.
    private CsExpression CallCollector(
        int index, CsExpression built, List<CsStatement> checks, ShapeArguments extras, bool called)
    {
        var local = $"__body{index}";
        var listed = "__vsink" + index;
        var sink = Cs.Id(listed);
        var create = Cs.Var(listed, new CsExpression(ExpressionKind.New, "", Values<CsExpression>.Empty)
        {
            Type = EndpointEmit.GlobalType("Neemle.ApiLite.ValidationErrorSink"),
        });
        checks.AddRange(called ? Collecting(local, built, create, sink) : [create]);
        checks.AddRange(DemandedAdded(extras, sink));
        checks.Add(ListedRefusal(index, sink, extras.Renamed));
        return called ? Cs.Id(local) : built;
    }

    private static CsStatement[] Collecting(string local, CsExpression built, CsStatement create, CsExpression sink) =>
    [
        Cs.Var(local, built),
        EndpointEmit.PragmaWarning(DirectiveAction.Disable, "CS0436"),
        create,
        Cs.Statement(Gen.TypeRef("Neemle.ApiLite.Validation.GeneratedValidation")
            .Member("Collect").Call(Cs.Id(local), sink)),
        EndpointEmit.PragmaWarning(DirectiveAction.Restore, "CS0436"),
    ];

    private IEnumerable<CsStatement> DemandedAdded(ShapeArguments extras, CsExpression sink) =>
        Demanded(extras).Select(demand => Guard(
            demand.Sent,
            Cs.Statement(Gen.TypeRef("Neemle.ApiLite.RequiredBody").Member("AddTo")
                .Call(sink, Cs.Literal(demand.Member), Cs.Id(demand.Local)))));

    private CsStatement ListedRefusal(int index, CsExpression sink, CsExpression[] renamed)
    {
        var name = "__verr" + index;
        var error = Cs.Id(name);
        var first = new CsExpression(
            ExpressionKind.Index, "", new Values<CsExpression>(new[] { sink.Member("Errors"), Cs.Literal(0) }));
        var wrapped = new List<CsExpression> { Envelope(ErrorKind("Validation"), error), sink };
        if (renamed.Length > 0) wrapped.AddRange(renamed.Prepend(Cs.Id("__a")));
        var envelope = Gen.TypeRef("Neemle.ApiLite.McpValidationEnvelope").Member("WithErrors")
            .Call(wrapped.ToArray());
        return Guard(
            Cs.Binary(CsOperator.GreaterThan, sink.Member("Count"), Cs.Literal(0)),
            Cs.Var(name, first.Member("Message")),
            Cs.Return(ToolError(error, envelope)));
    }

    // The members of the shape that the tool reads under other argument names, each as one array for WithErrors: the
    // member's name in a validator error, then the argument names in the declared order.
    private static CsExpression[] Renamed(
        Dictionary<string, ImmutableArray<string>> aliases, string parameter, ImmutableArray<IPropertySymbol> members)
    {
        var rows = new List<CsExpression>();
        foreach (var member in members)
        {
            var wire = Casing.Camel(member.Name);
            var slot = $"{parameter}.{member.Name}";
            if (!aliases.TryGetValue(slot, out var names) || names.SequenceEqual(new[] { wire })) continue;
            rows.Add(Gen.ArrayOf(Cs.Type<string>(), [.. names.Prepend(wire).Select(name => Cs.Literal(name))]));
        }

        return rows.ToArray();
    }

    // The wrapper builds the shape from its positional members alone, so a rule on a property the constructor does not
    // take would read a value nothing sets and refuse every call: those properties, or null when there are none.
    private static List<string>? UnboundRules(INamedTypeSymbol shape)
    {
        var bound = new HashSet<string>(Positional(shape).Select(m => m.Name), System.StringComparer.Ordinal);
        var loose = ValidationGenerator.RuledProperties(shape).Where(n => !bound.Contains(n)).ToList();
        return loose.Count == 0 ? null : loose;
    }

    private static string? InheritedFrom(INamedTypeSymbol shape, List<string> loose, Compilation compilation)
    {
        var declared = loose
            .Select(name => (Name: name, Type: Declarer(shape, name, compilation)))
            .Where(x => x.Type is not null)
            .ToList();
        if (declared.Count == 0) return null;
        var assemblies = declared.Select(x => x.Type!.ContainingAssembly.Name).Distinct()
            .Order(System.StringComparer.Ordinal).ToList();
        return "; " + string.Join(", ", declared.Select(x => $"'{x.Name}' is inherited from "
            + $"'{x.Type!.ToDisplayString()}' (assembly {x.Type.ContainingAssembly.Name})"))
            + ": fix assembly " + string.Join(" and ", assemblies) + ", or use a body type that does not inherit it";
    }

    private static INamedTypeSymbol? Declarer(INamedTypeSymbol shape, string name, Compilation compilation)
    {
        var property = ValidationGenerator.RuleProperties(shape).First(p => p.Name == name);
        var declaring = ValidationRules.Declaring(property, true, ValidationKinds.All).First().Declared.ContainingType;
        return SymbolEqualityComparer.Default.Equals(declaring.ContainingAssembly, compilation.Assembly)
            ? null
            : declaring;
    }

    // The arguments of the APILITE033 text: the parameter, the route, the type, the members a rule is on and the loose
    // ones, then the words that agree with the number of loose members (one: "is a member", two or more: "are
    // members"), so the sentence reads right for either.
    private static object[] UnboundArguments(
        string parameter, string route, INamedTypeSymbol shape, List<string> loose)
    {
        var one = loose.Count == 1;
        return
        [
            parameter, route, shape.ToDisplayString(), Quoted(ValidationGenerator.RuledProperties(shape)),
            Quoted(loose), one ? "is a member" : "are members", one ? "it" : "them",
            one ? "it a constructor parameter" : "them constructor parameters", one ? "the rule" : "the rules",
            one ? "the value" : "the values",
        ];
    }

    // APILITE033, for a shape that does have a validator: its own diagnostic, since the shared APILITE030 text says no
    // validator is generated and advises a non-generic type, and the analyzers refuse one id with two descriptors. The
    // validator is not called for the shape at all, so every rule on it is unchecked, the bound ones too.
    private static readonly DiagnosticDescriptor UnboundBodyRule = new(
        "APILITE033", "A validation rule is on a member an MCP tool never sets",
        "Body parameter '{0}' of '{1}' has type '{2}', which has a validator, but the tool does not call it, so "
        + "none of the rules on {3} is checked: {4} {5} the tool never sets (it binds the positional members "
        + "of a body shape from its arguments and no other), and a validator that read {6} would refuse every call "
        + "wherever a rule refuses a value that was not sent. Make {7} of the type, or remove {8} and check {9} in "
        + "the action.",
        "ApiLite", DiagnosticSeverity.Warning, true);

    private static string Quoted(IEnumerable<string> names) =>
        string.Join(", ", names.Select(n => $"'{n}'"));
}
