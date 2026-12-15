using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Gen = Neemle.ApiLite.Generator.McpToolEmit;

namespace Neemle.ApiLite.Generator;

public sealed partial class McpToolGenerator
{
    internal const string AccessAttribute = "Neemle.ApiLite.McpAccessAttribute";
    internal const string UnscopedClass = "Unscoped";

    private const string GuidType = "global::System.Guid";

    private sealed record AccessUse(
        string Class, string Model, string Arg, string Kind, string IdArg, string Reason, string AbsentReason);

    private sealed record DeclaredUse(
        int Index, ModelDeclaration Model, string Argument, bool Resolved, CsExpression Text, string Helper,
        bool Optional);

    private sealed record DeclaredPlan(IReadOnlyList<CsStatement> Resolves, IReadOnlyList<DeclaredUse> Uses);

    private static List<AccessUse>? ReadAccess(
        SourceProductionContext spc, IMethodSymbol action, string where, ImmutableHashSet<string> covered,
        ModelDeclarations declarations)
    {
        var declared = action.GetAttributes().Where(x => x.ClassName() == AccessAttribute).ToList();
        if (declarations.Models.Length == 0) return NamesAModel(spc, declared, where) ? null : [];

        if (declared.Count == 0)
        {
            var choices = Choices(ActionSecurity.Of(action, declarations));
            spc.ReportDiagnostic(Diagnostic.Create(ScopeUnclassified, null, where, choices));
            return null;
        }

        var uses = new List<AccessUse>();
        foreach (var attribute in declared)
        {
            if (ReadUse(spc, attribute, where, covered, declarations) is not { } use) return null;
            uses.Add(use);
        }

        if (uses.Count > 1 && uses.Any(x => x.Class == UnscopedClass))
        {
            spc.ReportDiagnostic(Diagnostic.Create(
                ScopeShape, null, where, "Unscoped stands alone: a tool that names a model is not unscoped"));
            return null;
        }

        return uses;
    }

    private static string Choices(ActionSecurity.Security security) =>
        (security.Authorize, security.Gates.Count > 0) switch
        {
            (true, false) => "Declare Bound, Resolved or Unscoped with a Reason",
            (false, false) => "Declare Unscoped with a Reason, or add [Authorize] and declare Bound or Resolved",
            (true, true) => "Declare Bound or Resolved, which names the id its gate asks about",
            _ => "Add [Authorize] and declare Bound or Resolved, which names the id its gate asks about, or remove "
                + "the gate and declare Unscoped with a Reason",
        };

    internal static bool AsksAModel(IMethodSymbol tool) => Asked(tool).Any();

    internal static IEnumerable<string> Asked(IMethodSymbol tool) => tool.GetAttributes()
        .Where(a => a.ClassName() == AccessAttribute && ScopeClassName(a) is BoundClass or ResolvedClass)
        .Select(a => $"{Named(a, "Model")}".Trim());

    private static bool NamesAModel(SourceProductionContext spc, List<AttributeData> declared, string where)
    {
        foreach (var access in declared)
        {
            if (ScopeClassName(access) is not (BoundClass or ResolvedClass)) continue;
            var model = (Named(access, "Model") as string ?? "").Trim();
            spc.ReportDiagnostic(Diagnostic.Create(
                ScopeShape, null, where, $"Model '{model}' is not a declared model (declared: none)"));
            return true;
        }

        return false;
    }

    private static AccessUse? ReadUse(
        SourceProductionContext spc, AttributeData declared, string where, ImmutableHashSet<string> covered,
        ModelDeclarations declarations)
    {
        string Member(string key) => (Named(declared, key) as string ?? "").Trim();
        var use = new AccessUse(
            ScopeClassName(declared), Member("Model"), Member("Arg"), Member("Kind"), Member("IdArg"),
            Member("Reason"), Member("AbsentReason"));
        if (ShapeOf(use, declarations) is { } shape)
        {
            spc.ReportDiagnostic(Diagnostic.Create(ScopeShape, null, where, shape));
            return null;
        }

        if (use.Class == UnscopedClass && use.Reason.Length == 0)
        {
            spc.ReportDiagnostic(Diagnostic.Create(TenancyTenantFreeNoReason, null, where));
            return null;
        }

        if (use.Class == ResolvedClass && !covered.Contains(use.Kind))
        {
            spc.ReportDiagnostic(Diagnostic.Create(ScopeKindNotCovered, null, where, use.Kind, List(covered)));
            return null;
        }

        return use;
    }

    private static string? ShapeOf(AccessUse use, ModelDeclarations declarations) =>
        use.Class switch
        {
            BoundClass when use.Model.Length == 0 || use.Arg.Length == 0 =>
                "Bound needs Model and Arg, the declared model and the argument that carries its id",
            BoundClass when use.Kind.Length > 0 || use.IdArg.Length > 0 => "Bound carries no Kind or IdArg",
            ResolvedClass when use.Model.Length == 0 || use.Kind.Length == 0 || use.IdArg.Length == 0 =>
                "Resolved needs Model, Kind and IdArg",
            ResolvedClass when use.Arg.Length > 0 => "Resolved carries no Arg",
            BoundClass or ResolvedClass when use.Reason.Length > 0 => $"{use.Class} carries no Reason",
            UnscopedClass when use.Model.Length + use.Arg.Length + use.Kind.Length + use.IdArg.Length > 0 =>
                "Unscoped carries no Model, Arg, Kind or IdArg",
            UnscopedClass when use.AbsentReason.Length > 0 => "Unscoped carries no AbsentReason",
            BoundClass or ResolvedClass or UnscopedClass => ModelShape(declarations, use.Class, use.Model),
            _ => "the class is not Bound, Resolved or Unscoped",
        };

    private static string? ModelShape(ModelDeclarations declarations, string access, string model)
    {
        if (access == UnscopedClass) return null;
        if (declarations.Find(model) is not { } found)
            return $"Model '{model}' is not a declared model "
                + $"(declared: {List(declarations.Models.Select(m => m.Token))})";
        return access == ResolvedClass && found.Methods.Resolve is null
            ? $"Resolved names model '{model}', which declares no Resolve method to turn the id into one of its own"
            : null;
    }

    private DeclaredPlan? PlanAccess(
        SourceProductionContext spc, string where, IReadOnlyList<AccessUse> accesses, ModelDeclarations declarations,
        Dictionary<string, (string Expr, string Helper, bool Optional)> slots, List<Bound> boundNames,
        Func<string, CsExpression> text)
    {
        var resolves = new List<CsStatement>();
        var uses = new List<DeclaredUse>();
        foreach (var access in accesses.Where(a => a.Class != UnscopedClass))
        {
            var resolved = access.Class == ResolvedClass;
            var argument = resolved ? access.IdArg : access.Arg;
            if (!boundNames.Any(x => x.Argument == argument && slots.ContainsKey(x.Slot)))
            {
                var names = List(boundNames.Select(x => x.Argument));
                spc.ReportDiagnostic(resolved
                    ? Diagnostic.Create(ScopeIdArgUndeclared, null, where, argument, names)
                    : Diagnostic.Create(ScopeArgUndeclared, null, where, "Arg", argument, names));
                return null;
            }

            var held = slots[boundNames.First(x => x.Argument == argument).Slot];
            var model = declarations.Find(access.Model)!;
            var use = new DeclaredUse(
                uses.Count, model, argument, resolved, text(argument), held.Helper, held.Optional);
            uses.Add(use);
            if (resolved) resolves.AddRange(ResolveStatements(use, access.Kind));
        }

        return new DeclaredPlan(resolves, uses);
    }

    private IEnumerable<CsStatement> ResolveStatements(DeclaredUse use, string kind)
    {
        var local = $"__rs{use.Index}";
        var idValue = Cs.Binary(CsOperator.Coalesce, use.Text, Cs.Literal(""));
        yield return Cs.Var(local, Cs.Await(
            Service(use.Model).Member(use.Model.Methods.Resolve!).Call(Cs.Literal(kind), idValue)));
        yield return Guard(CsEmit.IsNull(Cs.Id(local)), Cs.Return(Refusal(ForbiddenText)));
    }

    private static CsExpression Service(ModelDeclaration model) =>
        Gen.Generic(Gen.TypeRef(Resolver).Member("GetRequiredService"), Gen.TypeOf(ModelHooks.Plain(model.Service)))
            .Call(Cs.Id(Scope));

    private static CsExpression Cast(CsType type, CsExpression value) =>
        new CsExpression(ExpressionKind.Cast, "", new Values<CsExpression>(new[] { value })) { Type = type };

    private static string Local(DeclaredUse use) => (use.Resolved ? "__rs" : "__m") + use.Index;

    private static CsExpression Present(DeclaredUse use) => Cs.Id(Local(use));

    private static CsExpression Plain(IdKind kind, CsExpression nullable) =>
        kind == IdKind.Text ? nullable : nullable.Member("Value");

    private static bool Typed(DeclaredUse use) =>
        use.Resolved || (!use.Optional && use.Helper == HelperOf(ModelHooks.Kind(use.Model.IdType)));

    private static string HelperOf(IdKind kind) => kind switch
    {
        IdKind.Guid => "GidN",
        IdKind.Text => "Str",
        IdKind.Int => "IntN",
        _ => "",
    };

    private static ImmutableArray<ModelDeclaration> ChainOf(ModelDeclarations declarations, ModelDeclaration model)
    {
        var chain = ImmutableArray.CreateBuilder<ModelDeclaration>();
        chain.Add(model);
        while (chain[chain.Count - 1].Parent is { } parent) chain.Add(declarations.Find(parent)!);
        return chain.ToImmutable();
    }

    private static bool RootIsGuid(ModelDeclarations declarations, DeclaredUse use) =>
        ModelHooks.IsGuid(ChainOf(declarations, use.Model).Last().IdType);

    private static bool WalksParents(ActionSecurity.Security security, ModelDeclaration model) =>
        !security.SkipResourceGates || security.Permission is not null || Gated(security, model);

    private static bool Gated(ActionSecurity.Security security, ModelDeclaration model) =>
        security.Gates.Any(g => g.Model == model.Token);

    internal static (string? Method, string? Argument) Question(
        ActionSecurity.Security security, ModelDeclarations declarations, ModelDeclaration model)
    {
        if (security.Gates.FirstOrDefault(g => g.Model == model.Token) is not { } use)
            return (security.SkipResourceGates ? null : model.Methods.Reach, null);
        var host = declarations.Gates.First(g => g.Attribute == use.Attribute && g.Model == use.Model);
        return (host.Method, host.TakesArgument ? use.Argument : null);
    }

    internal static IEnumerable<(ModelDeclaration Model, bool Resolved)> AccessedModels(
        IMethodSymbol tool, ModelDeclarations declarations) =>
        tool.GetAttributes().Where(a => a.ClassName() == AccessAttribute)
            .Select(a => (
                Model: declarations.Find(Named(a, "Model") as string ?? ""),
                Resolved: ScopeClassName(a) == ResolvedClass))
            .Where(x => x.Model is not null)
            .Select(x => (x.Model!, x.Resolved));

    internal static IEnumerable<string> DeclaredServices(
        IMethodSymbol tool, ActionSecurity.Security security, ModelDeclarations declarations)
    {
        foreach (var (model, resolved) in AccessedModels(tool, declarations))
        {
            if (resolved) yield return model.Service;
            if (!security.Authorize) continue;
            var chain = ChainOf(declarations, model);
            if (Question(security, declarations, model).Method is not null) yield return model.Service;
            foreach (var asks in chain.Where(m => WalksParents(security, model) && m.Methods.ParentOf is not null))
                yield return asks.Service;
            if (security.Permission is not null && chain[chain.Length - 1].Methods.Permission is not null)
                yield return chain[chain.Length - 1].Service;
        }
    }

    internal static bool AsksPlainQuestion(IMethodSymbol tool, ModelDeclarations declarations)
    {
        var used = AccessedModels(tool, declarations).ToList();
        if (used.Count == 0 || used.Any(u => ChainOf(declarations, u.Model).Last().Methods.Permission is null))
            return true;
        return used.All(u => !u.Resolved) && tool.GetAttributes().Any(a =>
            a.ClassName() == AccessAttribute && ((Named(a, "AbsentReason") as string) ?? "").Trim().Length > 0);
    }

    private CsStatement[]? DeclaredAccess(SecurityInputs input, DeclaredPlan plan)
    {
        if (!input.Security.Authorize) return PublicAccess(input, plan);
        if (GateRejection(input, plan) is { } reason) return Reject(input, reason);
        var statements = new List<CsStatement>();
        foreach (var use in plan.Uses.Where(u => !u.Resolved)) statements.AddRange(ParseStatements(use));
        foreach (var use in plan.Uses) statements.AddRange(CheckStatements(input, use));
        return [.. statements];
    }

    private static CsStatement[]? PublicAccess(SecurityInputs input, DeclaredPlan plan)
    {
        if (input.Security.Gates.FirstOrDefault() is { } use)
            return NeverAsked(
                input, GateDiagnostics.Display(use.Attribute),
                UnaskedGate.NobodyAuthenticated(use.Model, plan.Uses.Any(u => u.Model.Token == use.Model)));
        return plan.Uses.Count == 0 ? [] : NeverAsked(input, "McpAccess", UnaskedGate.NobodyAsked);
    }

    private static CsStatement[]? NeverAsked(SecurityInputs input, string gate, string why)
    {
        input.Reporter.Spc.ReportDiagnostic(Diagnostic.Create(
            UnaskedGate.NeverAsked, input.Reporter.Site, input.Reporter.Where, gate, why));
        return null;
    }

    private IEnumerable<CsStatement> ParseStatements(DeclaredUse use)
    {
        var text = $"__t{use.Index}";
        var local = Local(use);
        var kind = ModelHooks.Kind(use.Model.IdType);
        var absent = Gen.TypeRef("System.String").Member("IsNullOrEmpty").Call(Cs.Id(text));
        var present = Gen.IsNot(Cs.Id(text), Cs.ConstantPattern(Cs.Literal(null)));
        yield return Cs.Var(text, use.Text);
        if (!use.Optional || use.Helper == HelperOf(IdKind.Text))
            yield return Guard(
                use.Optional ? Cs.Binary(CsOperator.AndAlso, present, absent) : absent,
                Cs.Return(Refusal(ForbiddenText)));
        if (kind == IdKind.Text)
        {
            yield return Cs.Var(local, Gen.Conditional(absent, Cs.Literal(null), Cs.Id(text)));
            yield break;
        }

        foreach (var statement in ParseNumber(use, kind, text, absent)) yield return statement;
    }

    private IEnumerable<CsStatement> ParseNumber(DeclaredUse use, IdKind kind, string text, CsExpression absent)
    {
        var local = Local(use);
        var type = kind switch
        {
            IdKind.Int => "System.Int32",
            IdKind.Long => "System.Int64",
            _ => "System.Guid",
        };
        var parsed = $"__v{use.Index}";
        var parse = kind == IdKind.Guid
            ? Gen.TypeRef(type).Member("TryParse").Call(Cs.Id(text), Gen.OutVar(parsed))
            : Gen.TypeRef(type).Member("TryParse").Call(
                Cs.Id(text), Gen.TypeRef("System.Globalization.NumberStyles").Member("Integer"),
                Gen.TypeRef("System.Globalization.CultureInfo").Member("InvariantCulture"), Gen.OutVar(parsed));
        var bad = kind == IdKind.Guid
            ? Cs.Binary(CsOperator.OrElse, Gen.Not(parse),
                Cs.Binary(CsOperator.Equal, Cs.Id(parsed), Gen.TypeRef(type).Member("Empty")))
            : Gen.Not(parse);
        yield return Cs.Var(local, Cast(Cs.Nullable(Cs.Type("global::" + type)), Cs.Literal(null)));
        yield return Guard(
            Gen.Not(absent), Guard(bad, Cs.Return(Refusal(ForbiddenText))), Gen.Assign(local, Cs.Id(parsed)));
    }

    private IEnumerable<CsStatement> CheckStatements(SecurityInputs input, DeclaredUse use)
    {
        var chain = ChainOf(input.Declarations, use.Model);
        var walks = WalksParents(input.Security, use.Model);
        for (var step = 1; walks && step < chain.Length; step++)
            yield return Cs.Var(
                ParentLocal(use, step), Cast(Cs.Nullable(Cs.Type(chain[step].IdType)), Cs.Literal(null)));
        var steps = ChainSteps(use, chain, Question(input.Security, input.Declarations, use.Model), walks);
        if (steps.Count > 0)
            yield return Guard(Gen.IsNot(Present(use), Cs.ConstantPattern(Cs.Literal(null))), [.. steps]);
    }

    private static string ParentLocal(DeclaredUse use, int step) => $"__p{use.Index}_{step}";

    private List<CsStatement> ChainSteps(
        DeclaredUse use, ImmutableArray<ModelDeclaration> chain, (string? Method, string? Argument) question,
        bool walks)
    {
        var id = Plain(ModelHooks.Kind(use.Model.IdType), Present(use));
        var steps = new List<CsStatement>();
        for (var step = 0; step < chain.Length; step++)
        {
            var access = $"__acc{use.Index}_{step}";
            var model = chain[step];
            var asked = step == 0 && question.Method is not null;
            var parentOf = walks ? model.Methods.ParentOf : null;
            if (asked || parentOf is not null) steps.Add(Cs.Var(access, Service(model)));
            if (asked) steps.Add(AskStatement(access, question, id));
            if (parentOf is null) continue;
            var parent = ParentLocal(use, step + 1);
            steps.Add(Gen.Assign(parent, Cs.Await(Cs.Id(access).Member(parentOf).Call(id))));
            steps.Add(Guard(CsEmit.IsNull(Cs.Id(parent)), Cs.Return(Refusal(ForbiddenText))));
            id = Plain(ModelHooks.Kind(chain[step + 1].IdType), Cs.Id(parent));
        }

        return steps;
    }

    private CsStatement AskStatement(string access, (string? Method, string? Argument) question, CsExpression id)
    {
        var call = Cs.Id(access).Member(question.Method!);
        var answer = question.Argument is null
            ? call.Call(Cs.Id("__uid"), id)
            : call.Call(Cs.Id("__uid"), id, Cs.Literal(question.Argument));
        return Guard(Gen.Not(Cs.Await(answer)), Cs.Return(Refusal(ForbiddenText)));
    }

    private static string? GateRejection(SecurityInputs input, DeclaredPlan plan)
    {
        foreach (var use in input.Security.Gates)
        {
            var named = plan.Uses.Where(u => u.Model.Token == use.Model).ToList();
            if (named.Count == 0)
                return $"the gate of model '{use.Model}' has no id to ask about: the tool declares no required "
                    + "argument of that model, typed as the host declared it";
            if (named.FirstOrDefault(u => !Typed(u)) is { } loose)
                return LooseReason(loose);
        }

        return null;
    }

    private static string LooseReason(DeclaredUse use) =>
        $"argument '{use.Argument}' of model '{use.Model.Token}' must be a required argument typed as the host "
        + $"declared it ({use.Model.IdType.Replace("global::", "")})";

    private bool DeclaredPermissionRejected(SecurityInputs input, DeclaredPlan plan)
    {
        if (input.Security.Permission is null) return false;
        if (plan.Uses.FirstOrDefault(u => u.Model.Parent is not null && !Typed(u)) is not { } loose) return false;
        Reject(input, "a permission on a tool whose model has a parent is asked about the root of its chain: "
            + LooseReason(loose));
        return true;
    }

    private static string? DeclaredRowReason(SecurityInputs input, DeclaredPlan plan) =>
        !plan.Uses.Any(u => Typed(u) && RootIsGuid(input.Declarations, u))
            ? "the declaration needs a model to file the row against, and the tool declares no required argument of a "
                + "declared model whose chain ends at a Guid id, typed as the host declared it"
            : input.Declarations.Audit is null
                ? "the host declares no [assembly: ApiLiteDenialAudit] service to file the row with"
                : null;
}
