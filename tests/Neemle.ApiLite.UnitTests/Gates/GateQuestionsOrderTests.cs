using System.Text.RegularExpressions;
using Neemle.ApiLite.Generator;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class GateQuestionsOrderTests
{
    private static readonly ModelDeclaration Entry = new(
        "entryId", "global::System.Guid", "global::H.Entries", "projectId",
        new ModelMethods("CanReach", "ProjectOf", null, null));

    private static readonly ModelDeclaration Project = new(
        "projectId", "int", "global::H.Projects", "tenantId", new ModelMethods(null, "TenantOf", null, null));

    private static readonly ModelDeclaration Tenant = new(
        "tenantId", "string", "global::H.Tenants", null, new ModelMethods(null, null, "Holds", null));

    private static readonly AuditDeclaration Trail = new(
        "global::H.Trail", "Record",
        [
            new("actor", AuditParameterKind.Actor, null),
            new("entityType", AuditParameterKind.EntityType, null),
            new("entityId", AuditParameterKind.EntityId, null),
            new("attempted", AuditParameterKind.Attempted, null),
            new("entryId", AuditParameterKind.Model, "entryId"),
            new("projectId", AuditParameterKind.Model, "projectId"),
            new("tenantId", AuditParameterKind.Model, "tenantId", true),
            new("otherId", AuditParameterKind.Model, "otherId", true),
            new("numberId", AuditParameterKind.Model, "numberId"),
        ]);

    private static readonly GateQuestions.Denial Row = new(
        Cs.Literal("entry"), Cs.Literal("write"), Cs.Id("rowId"));

    private static readonly GateQuestions.Refusal Refuse =
        () => [Cs.Statement(Cs.Id("Refuse").Call()), Cs.Return()];

    private static ModelHookPlan Plan(string? facts = "global::H.Facts") =>
        new([Entry, Project, Tenant], "CanRead", "x", facts, Trail);

    private static GateSource Source(bool parentsDeclared = false) => new(
        new(Cs.Id("actor"), Cs.Id("user"), Cs.Id("authorizer")),
        new(model => Cs.Id("asked_" + model.Token), model => "access_" + model.Token,
            model => "parent_" + model.Token,
            (type, held) => Cs.Id("found").Call(Cs.Literal(type), held), parentsDeclared),
        type => Cs.Id("service").Call(Cs.Literal(type)),
        type => Cs.Id("facts").Call(Cs.Literal(type)));

    private static string Unwrapped(string rendered) => Regex.Replace(
        Regex.Replace(rendered, @",\s*\n\s*", ", "), @"(?<=\()\s*\n\s*|\s*\n\s*(?=[.)])", "");

    private static string[] Lines(IEnumerable<CsStatement> statements)
    {
        var rendered = Cs.Document().Class("T").Method(Cs.Void, "M").Static().Async().Body(statements.ToArray()).End()
            .End().Render();
        var body = Unwrapped(rendered)
            .Split('\n')
            .SkipWhile(line => !line.Contains(" M(", StringComparison.Ordinal))
            .Skip(1)
            .Select(line => line.TrimEnd())
            .Where(line => line.Trim(' ', '{', '}').Length > 0)
            .ToArray();
        var margin = body.Select(line => line.Length - line.TrimStart().Length).DefaultIfEmpty().Min();
        return body.Select(line => line[margin..]).ToArray();
    }

    private static readonly string[] Whole =
    [
        "var access_entryId = service(\"global::H.Entries\");",
        "if (!await access_entryId.CanRead(actor, asked_entryId, \"x\"))",
        "    Refuse();",
        "    return;",
        "facts(\"global::H.Facts\").EntryId = asked_entryId;",
        "var parent_entryId = await access_entryId.ProjectOf(asked_entryId);",
        "if (parent_entryId is null)",
        "    Refuse();",
        "    return;",
        "facts(\"global::H.Facts\").ProjectId = found(\"int\", parent_entryId);",
        "var access_projectId = service(\"global::H.Projects\");",
        "var parent_projectId = await access_projectId.TenantOf(found(\"int\", parent_entryId));",
        "if (parent_projectId is null)",
        "    Refuse();",
        "    return;",
        "facts(\"global::H.Facts\").TenantId = found(\"string\", parent_projectId);",
        "stage();",
        "if (!await service(\"global::H.Tenants\").Holds(actor, found(\"string\", parent_projectId), "
            + "\"p.write\"))",
        "    await service(\"global::H.Trail\").Record(actor, \"entry\", rowId, \"write\", asked_entryId, "
            + "found(\"int\", parent_entryId), found(\"string\", parent_projectId), default!, default);",
        "    Refuse();",
        "    return;",
    ];

    [Fact(DisplayName = "[APIL-218] the gate asks, stamps the fact and walks the parents, then the stage runs, then "
        + "the permission is asked and its refusal is audited and awaited before it is written")]
    public void The_calls_are_in_one_order()
    {
        var calls = GateQuestions.InOrder(
            GateQuestions.Gate(Plan(), Source(), Refuse),
            [Cs.Statement(Cs.Id("stage").Call())],
            [GateQuestions.Permission(Plan(), "p.write", Row, Source(), Refuse)]);

        Assert.Equal(Whole, Lines(calls));
    }

    private static readonly string[] Declared =
    [
        "var access_entryId = service(\"global::H.Entries\");",
        "if (!await access_entryId.CanRead(actor, asked_entryId, \"x\"))",
        "    Refuse();",
        "    return;",
        "parent_entryId = await access_entryId.ProjectOf(asked_entryId);",
        "if (parent_entryId is null)",
        "    Refuse();",
        "    return;",
        "var access_projectId = service(\"global::H.Projects\");",
        "parent_projectId = await access_projectId.TenantOf(found(\"int\", parent_entryId));",
        "if (parent_projectId is null)",
        "    Refuse();",
        "    return;",
    ];

    [Fact(DisplayName = "[APIL-218] a wrapper that declares its parent locals ahead and stamps no fact in the chain "
        + "gets the same questions in the same order")]
    public void A_source_with_declared_locals_assigns_them()
    {
        var lines = Lines(GateQuestions.Gate(Plan(facts: null), Source(parentsDeclared: true), Refuse));

        Assert.Equal(Declared, lines);
    }

    [Fact(DisplayName = "[APIL-218] a wrapper that holds the answer before it judges it takes the permission question "
        + "and the refused block apart, with the audit still awaited before the refusal")]
    public void The_question_and_the_refused_block_are_taken_apart()
    {
        var source = Source(parentsDeclared: true);

        var lines = Lines(
        [
            Cs.Var("granted", GateQuestions.PermissionQuestion(Plan(), "p.write", source)),
            Cs.If(
                Cs.Unary(CsOperator.Not, Cs.Id("granted")),
                Cs.Body(GateQuestions.Denied(Plan(), Row, source, Refuse))),
        ]);

        Assert.Equal(
            [
                "var granted = await service(\"global::H.Tenants\").Holds(actor, found(\"string\", parent_projectId), "
                    + "\"p.write\");",
                "if (!granted)",
                Whole[^3],
                "    Refuse();",
                "    return;",
            ],
            lines);
    }

    [Fact(DisplayName = "[APIL-218] a model with no question and no parent resolves no service: it stamps its fact, "
        + "and nothing where no facts type is declared")]
    public void A_model_with_nothing_to_ask_resolves_nothing()
    {
        var stamped = new ModelHookPlan([Tenant], null, null, "global::H.Facts", null);

        Assert.Equal(
            ["facts(\"global::H.Facts\").TenantId = asked_tenantId;"],
            Lines(GateQuestions.Gate(stamped, Source(), Refuse)));
        Assert.Empty(Lines(GateQuestions.Gate(stamped with { Facts = null }, Source(), Refuse)));
    }

    [Theory(DisplayName = "[APIL-218] a permission that no root method answers goes to the authorizer with the "
        + "authorizer's user and no id; with no model there is nothing to audit")]
    [InlineData(false)]
    [InlineData(true)]
    public void The_authorizer_is_asked_where_the_root_has_no_method(bool modelled)
    {
        var plan = modelled ? new ModelHookPlan([Project with { Parent = null }], null, null, null, Trail) : null;

        var lines = Lines([GateQuestions.Permission(plan, "p.free", null, Source(), Refuse)]);

        Assert.Equal(
            ["if (!await authorizer.HasPermissionAsync(user, \"p.free\"))", "    Refuse();", "    return;"], lines);
        Assert.Equal(
            lines, Lines([GateQuestions.Permission(null, "p.free", Row, Source(), Refuse)]));
    }

    [Fact(DisplayName = "[APIL-218] a refusal that asked about no model is audited with every model id left at its "
        + "default")]
    public void An_audit_with_no_model_names_none()
    {
        var call = GateQuestions.Audit(Trail, Row, null, Source());

        Assert.Equal(
            [
                "service(\"global::H.Trail\").Record(actor, \"entry\", rowId, \"write\", default, default, "
                    + "default!, default!, default);",
            ],
            Lines([Cs.Statement(call)]));
    }

    [Fact(DisplayName = "[APIL-218] the authorizer and the facts object are built from what the writer supplies")]
    public void The_shared_expressions_are_built_from_the_source()
    {
        var lines = Lines(
        [
            Cs.Var("a", GateQuestions.Authorizer(Source().Service)),
            Cs.Var("f", GateQuestions.Stamped(GateQuestions.FactsOf(Cs.Id("Facts"), Cs.Id("held")), Entry)),
            GateQuestions.Stamp(Cs.Id("held"), Project, Cs.Literal(null)),
        ]);

        Assert.Equal(
            [
                "var a = service(\"global::Neemle.ApiLite.IAuthorizer\");",
                "var f = Facts.Of(held).EntryId;",
                "held.ProjectId = null;",
            ],
            lines);
    }
}
