using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

public sealed partial class McpToolGenerator
{
    // The plan of an action. The host's build properties name its three-state wrappers and its JSON path.
    internal ArgumentPlan PlanOf(IMethodSymbol action, Compilation compilation)
    {
        var entries = new List<ArgumentPlan.Entry>();
        string? token = null;
        foreach (var parameter in action.Parameters)
        {
            entries.AddRange(Planned(parameter, token, compilation));
            var last = entries[entries.Count - 1];
            if (last.Role == ArgumentRole.Refused) break;
            if (last.Role == ArgumentRole.Token) token = last.Slot;
        }

        return new ArgumentPlan([.. entries]);
    }

    private IEnumerable<ArgumentPlan.Entry> Planned(IParameterSymbol p, string? token, Compilation c) =>
        Whole(p, token) is { } one ? [Documented(one, p)] : Body(p, (INamedTypeSymbol)p.Type, c);

    // [ApiParam] is read for the plan alone: its constants may come from another generator, and a reader of shapes
    // (BodyGraph) has to name them without that generator's output.
    private static ArgumentPlan.Entry Documented(ArgumentPlan.Entry one, IParameterSymbol p) =>
        one.Sent ? one with { Doc = ApiParams.Read(p) } : one;

    // The one entry a parameter is, without its [ApiParam], or null for a body, whose members are taken one by one.
    private ArgumentPlan.Entry? Whole(IParameterSymbol p, string? token)
    {
        if (ParameterRoles.Doubled(p)) return Refused(p, BothCallers(p));
        var role = ParameterRoles.Of(p, []);
        if (role is ParameterRole.Current) return Supplied(p, ArgumentRole.Caller);
        if (role is ParameterRole.Pat) return Supplied(p, ArgumentRole.Pat);
        if (role is ParameterRole.Token)
            return token is null ? Supplied(p, ArgumentRole.Token) : Refused(p, SecondToken(token, p));
        if (BindsOneArgument(p.Type)) return Single(p);
        if ((ClearableRefusal(p.Type) ?? SetRefusal(p.Type)) is { } why)
            return Refused(p, $"parameter '{p.Name}' is {p.Type.ToDisplayString()}: {why}");
        return BodyShapeOf(p.Type) is null ? Refused(p, Unbindable(p)) : null;
    }

    // The body shapes the plan names, at most one for each parameter, told without looking into a body. Each parameter
    // is planned by itself, so a refused one hides no shape after it. A shape's name needs nothing of the compilation.
    internal IEnumerable<INamedTypeSymbol> PlannedShapes(
        IMethodSymbol action, Compilation compilation, Func<IParameterSymbol, bool>? skipped = null) =>
        action.Parameters
            .Where(p => skipped is null || !skipped(p))
            .SelectMany(p => ShapesOf(Whole(p, null), p.Type));

    // A body stands for the shape its parameter is, and a set of shapes for its element. A token of the request has no
    // shape; a type of the host's own that is only named like it may have one.
    private IEnumerable<INamedTypeSymbol> ShapesOf(ArgumentPlan.Entry? whole, ITypeSymbol type)
    {
        if (whole is null) return [(INamedTypeSymbol)type];
        if (whole.Role == ArgumentRole.ShapeSet) return [ShapeSetElement(type)!];
        return whole.Role == ArgumentRole.Token && BodyShapeOf(type) is { } named ? [named] : [];
    }

    private static ArgumentPlan.Entry Supplied(IParameterSymbol p, ArgumentRole role) =>
        new(role, p.Ordinal, p.Name, p.Name, p.Type.ToDisplayString());

    private static ArgumentPlan.Entry Refused(IParameterSymbol p, string refusal) =>
        Supplied(p, ArgumentRole.Refused) with { Refusal = refusal };

    private ArgumentPlan.Entry Single(IParameterSymbol p)
    {
        var declared = DeclaredDefault.Of(p);
        return Supplied(p, RoleOf(p.Type)) with
        {
            Required = declared is null && ReadRequires(p.Type),
            Nullable = ValidTargets.IsAnnotated(p.Type),
            Default = declared,
        };
    }

    // The members of a body shape, in its constructor's order; the first one that cannot be taken is the last.
    private IEnumerable<ArgumentPlan.Entry> Body(IParameterSymbol p, INamedTypeSymbol shape, Compilation c)
    {
        var validated = CallsValidator(shape, c);
        IReadOnlyList<ValidationRule> enforced = validated ? ValidationGenerator.Enforced(shape, c.Assembly) : [];
        foreach (var member in Positional(shape))
        {
            var entry = PlannedMember(p, shape, member, enforced) with { Validated = validated };
            yield return entry;
            if (entry.Role == ArgumentRole.Refused) yield break;
        }
    }

    private ArgumentPlan.Entry PlannedMember(
        IParameterSymbol p, INamedTypeSymbol shape, IPropertySymbol member, IReadOnlyList<ValidationRule> enforced)
    {
        var entry = new ArgumentPlan.Entry(
            RoleOf(member.Type), p.Ordinal, $"{p.Name}.{member.Name}", Casing.Camel(member.Name),
            member.Type.ToDisplayString(), member.Name, ReadRequires(member.Type),
            ValidTargets.IsAnnotated(member.Type), DemandOf(member), ApiParams.Read(member),
            [.. enforced.Where(rule => rule.Member == member.Name)]);
        // A configured map is read as it is sent or not at all: no call has to send it.
        if (ConfiguredMapContainer.Marks(member) is not null)
            return entry with { Role = ArgumentRole.Map, Required = false };
        return BindsOneArgument(member.Type)
            ? entry
            : entry with { Role = ArgumentRole.Refused, Refusal = UnboundMember(p, shape, member) };
    }

    private ArgumentRole RoleOf(ITypeSymbol type)
    {
        if (ClearableArgument(type) is not null || StrictNumericArgument(type) is not null)
            return ArgumentRole.ThreeState;
        if (ShapeSetElement(type) is not null) return ArgumentRole.ShapeSet;
        return SetElement(Unwrapped(type)) is null ? ArgumentRole.Scalar : ArgumentRole.Set;
    }

    private bool ReadRequires(ITypeSymbol type) => BinderFor(type) is { Optional: false };

    private ArgumentDemand DemandOf(IPropertySymbol member)
    {
        if (member.Type.NullableAnnotation == NullableAnnotation.NotAnnotated
            && SetElement(Unwrapped(member.Type)) is not null) return ArgumentDemand.List;
        return McpReadGuards.AsksSent(member, !B.UsesJsonLite) ? ArgumentDemand.Marked : ArgumentDemand.None;
    }

    private static string BothCallers(IParameterSymbol p) =>
        $"parameter '{p.Name}' carries BOTH [CurrentUser] and [CurrentPat]. Those are two different "
        + "values the wrapper holds side by side — the id of the user this call acts as, and the token "
        + "that authenticated it — and one parameter cannot be bound from both";

    private static string SecondToken(string first, IParameterSymbol second) =>
        $"the action declares more than one CancellationToken parameter ('{first}' and "
        + $"'{second.Name}'). The wrapper holds one token, the abort token of the request, and a second "
        + "parameter would be handed the same one: declare it once";

    private string Unbindable(IParameterSymbol p) =>
        $"parameter '{p.Name}' is {p.Type.ToDisplayString()}, which is neither an argument this wrapper can "
        + "bind (Guid, string, int, double, bool, DateTime?, a set of strings, a set of Guids or a "
        + $"{ClearableType.Replace("<T>", "<Guid>")}/{ClearableType.Replace("<T>", "<int>")}, each "
        + "optionally nullable) nor a positional body shape whose members are, and it is not marked "
        + "[CurrentUser] or [CurrentPat]";

    private string UnboundMember(IParameterSymbol p, INamedTypeSymbol shape, IPropertySymbol member) =>
        $"parameter '{p.Name}' is the body shape {shape.ToDisplayString()}, whose member "
        + $"'{member.Name}' is {member.Type.ToDisplayString()} — a body is bound member by member "
        + "from the SAME argument vocabulary a scalar is, and "
        + (ClearableRefusal(member.Type) ?? SetRefusal(member.Type) ?? "that type has no binder");
}
