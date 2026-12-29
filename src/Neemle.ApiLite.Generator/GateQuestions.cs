using System;
using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class GateQuestions
{
    private const string AuthorizerType = "global::Neemle.ApiLite.IAuthorizer";

    internal delegate CsStatement[] Refusal();

    internal sealed record Denial(CsExpression EntityType, CsExpression Attempted, CsExpression EntityId);

    internal static IEnumerable<CsStatement> InOrder(
        IEnumerable<CsStatement> gates, IEnumerable<CsStatement> stage, IEnumerable<CsStatement> permission) =>
        gates.Concat(stage).Concat(permission);

    internal static IEnumerable<CsStatement> Gate(ModelHookPlan plan, GateSource source, Refusal refusal)
    {
        var own = plan.Own;
        if (plan.Question is not null || plan.Chain.Count > 1) yield return Resolved(own, source);
        if (plan.Question is { } question) yield return Unless(Answer(plan, question, source), refusal());
        if (plan.Facts is { } facts) yield return Stamp(source.Facts(facts), own, IdAt(plan, 0, source));
        for (var step = 1; step < plan.Chain.Count; step++)
            foreach (var statement in Hop(plan, step, source, refusal)) yield return statement;
    }

    internal static CsStatement Permission(
        ModelHookPlan? plan, string permission, Denial? denial, GateSource source, Refusal refusal) =>
        Unless(PermissionQuestion(plan, permission, source), Denied(plan, denial, source, refusal));

    internal static CsExpression PermissionQuestion(ModelHookPlan? plan, string permission, GateSource source) =>
        plan?.Root.Methods.Permission is { } method
            ? source.Service(plan.Root.Service).Member(method).Call(
                source.Caller.Actor, IdAt(plan, plan.Chain.Count - 1, source), Cs.Literal(permission)).Await()
            : AuthorizerQuestion(source.Caller, permission);

    internal static CsStatement AuthorizerPermission(
        GateSource.CallerValues caller, string permission, Refusal refusal) =>
        Unless(AuthorizerQuestion(caller, permission), refusal());

    internal static CsStatement[] Denied(ModelHookPlan? plan, Denial? denial, GateSource source, Refusal refusal) =>
        plan is not null && denial is not null
            ? [Cs.Statement(Audit(plan.Audit!, denial, plan, source).Await()), .. refusal()]
            : refusal();

    internal static CsExpression Audit(AuditDeclaration audit, Denial denial, ModelHookPlan? plan, GateSource source) =>
        Row(audit, denial, source.Caller.Actor, source.Service, p => ModelId(plan, p, source));

    internal static CsExpression Refused(
        AuditDeclaration audit, Denial denial, CsExpression actor, Func<string, CsExpression> service) =>
        Row(audit, denial, actor, service, CsEmit.Unnamed);

    internal static CsExpression Written(
        WriteAuditDeclaration audit, Func<string, CsExpression> service, CsExpression[] arguments) =>
        service(audit.Service).Member(audit.Method).Call(arguments);

    internal static CsExpression Authorizer(Func<string, CsExpression> service) => service(AuthorizerType);

    internal static CsExpression FactsOf(CsExpression factsType, CsExpression context) =>
        factsType.Member("Of").Call(context);

    internal static CsExpression Stamped(CsExpression facts, ModelDeclaration model) =>
        facts.Member(DeclaredTypes.Pascal(model.Token));

    internal static CsStatement Stamp(CsExpression facts, ModelDeclaration model, CsExpression id) =>
        Cs.Statement(Cs.Assign(Stamped(facts, model), id));

    private static CsExpression AuthorizerQuestion(GateSource.CallerValues caller, string permission) =>
        caller.Authorizer.Member("HasPermissionAsync").Call(caller.User, Cs.Literal(permission)).Await();

    private static CsExpression Row(
        AuditDeclaration audit, Denial denial, CsExpression actor, Func<string, CsExpression> service,
        Func<AuditParameter, CsExpression> model) =>
        service(audit.Service).Member(audit.Method).Call(audit.Parameters.Select(p => p.Kind switch
        {
            AuditParameterKind.Actor => actor,
            AuditParameterKind.EntityType => denial.EntityType,
            AuditParameterKind.EntityId => denial.EntityId,
            AuditParameterKind.Attempted => denial.Attempted,
            _ => model(p),
        }).ToArray());

    private static IEnumerable<CsStatement> Hop(ModelHookPlan plan, int step, GateSource source, Refusal refusal)
    {
        var child = plan.Chain[step - 1];
        if (step > 1) yield return Resolved(child, source);
        var found = source.Ids.Parent(child);
        var asked = Cs.Id(source.Ids.Access(child)).Member(child.Methods.ParentOf!)
            .Call(IdAt(plan, step - 1, source)).Await();
        yield return source.Ids.ParentsDeclared
            ? Cs.Statement(Cs.Assign(Cs.Id(found), asked))
            : Cs.Var(found, asked);
        yield return Cs.If(CsEmit.IsNull(Cs.Id(found)), Cs.Body(refusal()));
        if (plan.Facts is { } facts)
            yield return Stamp(source.Facts(facts), plan.Chain[step], IdAt(plan, step, source));
    }

    private static CsStatement Resolved(ModelDeclaration model, GateSource source) =>
        Cs.Var(source.Ids.Access(model), source.Service(model.Service));

    private static CsExpression Answer(ModelHookPlan plan, string question, GateSource source)
    {
        var arguments = new List<CsExpression> { source.Caller.Actor, IdAt(plan, 0, source) };
        if (plan.Argument is { } argument) arguments.Add(Cs.Literal(argument));
        return Cs.Id(source.Ids.Access(plan.Own)).Member(question).Call(arguments.ToArray()).Await();
    }

    private static CsStatement Unless(CsExpression granted, CsStatement[] denied) =>
        Cs.If(Cs.Unary(CsOperator.Not, granted), Cs.Body(denied));

    private static CsExpression IdAt(ModelHookPlan plan, int step, GateSource source) =>
        step == 0
            ? source.Ids.Asked(plan.Own)
            : source.Ids.Found(plan.Chain[step].IdType, Cs.Id(source.Ids.Parent(plan.Chain[step - 1])));

    private static CsExpression ModelId(ModelHookPlan? plan, AuditParameter parameter, GateSource source)
    {
        for (var step = 0; plan is not null && step < plan.Chain.Count; step++)
            if (plan.Chain[step].Token == parameter.Model) return IdAt(plan, step, source);
        return CsEmit.Unnamed(parameter);
    }
}
