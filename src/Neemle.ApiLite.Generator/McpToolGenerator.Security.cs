using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Gen = Neemle.ApiLite.Generator.McpToolEmit;

namespace Neemle.ApiLite.Generator;

// The security of an MCP tool: what the wrapper refuses, in the order REST refuses it. Authentication first of all (a
// call whose caller is no user learns nothing from argument errors), then the questions about the declared models, the
// admission stage every tool passes, and the permission. The rule that says which tool needs which is ActionSecurity,
// shared with REST.
public sealed partial class McpToolGenerator
{
    // The REST wording (ApiHelpers.UnauthorizedText and ForbiddenText); a test holds the two sides equal.
    internal const string UnauthorizedText = "Unauthorized";
    internal const string ForbiddenText = "Forbidden";

    private const string AuthorizerType = "Neemle.ApiLite.IAuthorizer";

    // The generated member a wrapper returns a refusal of its own through, where a denial audit is declared.
    internal const string WrapperRefused = "ApiLiteWrapperRefusedAsync";

    // McpHost.RefusedTool, which the generator cannot reference; the tests of both surfaces of a refusal hold them equal.
    internal const string RefusedTool = "mcp.tool";

    // A refusal the library decides itself, handed to the [assembly: ApiLiteDenialAudit] method by parameter name. It
    // names no entity and no id of a model: the entity id is Guid.Empty and a model token is left at its default.
    internal static CsExpression RefusalRecord(
        AuditDeclaration audit, CsExpression services, CsExpression actor, CsExpression entityType,
        CsExpression attempted)
    {
        var arguments = audit.Parameters.Select(p => p.Kind switch
        {
            AuditParameterKind.Actor => actor,
            AuditParameterKind.EntityType => entityType,
            AuditParameterKind.EntityId => Gen.TypeRef("System.Guid").Member("Empty"),
            AuditParameterKind.Attempted => attempted,
            _ => CsEmit.Unnamed(p),
        }).ToArray();
        return Gen.Generic(
                Gen.TypeRef(Resolver).Member("GetRequiredService"), Gen.TypeOf(ModelHooks.Plain(audit.Service)))
            .Call(services).Member(audit.Method).Call(arguments);
    }

    private const string RefusalType = "Neemle.ApiLite.AdmissionRefusal";
    private const string McpCallerType = "Neemle.ApiLite.McpCaller";
    private const string HttpContextType = "Microsoft.AspNetCore.Http.HttpContext";

    // Where a refusal of the tool is reported: the generation context, the route text and the method's location.
    private sealed record Reporter(SourceProductionContext Spc, ToolSite Where, Location? Site)
    {
        public void Report(DiagnosticDescriptor descriptor, params object[] detail) =>
            Where.Report(Spc, descriptor, Site, detail);
    }

    private sealed record SecurityInputs(
        Reporter Reporter, Compilation Compilation, ActionSecurity.Security Security,
        IReadOnlyDictionary<string, (string Expr, string Helper, bool Optional)> Slots,
        ModelDeclarations Declarations, DeclaredPlan Declared, string Tool);

    private sealed record DenialRow(string EntityType, string Attempted, CsExpression EntityId);

    private sealed record Gates(
        CsStatement[] Authentication, CsStatement[] Access, CsStatement[] Admission, CsStatement[] Permission);

    private Gates? SecurityGates(SecurityInputs input)
    {
        DenialRow? row = null;
        if (RolesConflict(input)) return null;
        if (!input.Security.DenialAudits.IsDefaultOrEmpty && !TryDenialRow(input, out row)) return null;
        if (DeclaredAccess(input, input.Declared) is not { } access
            || DeclaredPermissionRejected(input, input.Declared)) return null;
        var permission = input.Security.Permission is { } required
            ? DeclaredPermissionChecks(required, row, input, input.Declared).ToArray()
            : [];
        // The stage is an ASP.NET service run with the request's HttpContext. A compilation that references neither the
        // runtime nor ASP.NET and dependency injection (not a web host: nothing can serve it through MapApiLite) has
        // no stage to call, and nothing is emitted there.
        var admission = AdmitsRequests(input.Compilation) ? Admission(input) : [];
        var early = input.Declared.Uses.Count == 0 && permission.Length > 0;
        return new Gates(
            early ? [.. permission, .. Authentication(input)] : Authentication(input),
            access, admission, early ? [] : permission);
    }

    private static bool RolesConflict(SecurityInputs input)
    {
        if (input.Security.Gates.Count <= 1) return false;
        input.Reporter.Report(ApiGenerator.MoreThanOneGateAttribute, "MCP");
        return true;
    }

    private static bool AdmitsRequests(Compilation compilation) =>
        new[] { RefusalType, HttpContextType, Resolver }.All(t => compilation.GetTypeByMetadataName(t) is not null);

    private CsExpression Refusal(string text) =>
        ToolError(Cs.Literal(text), Envelope(ErrorKind("Forbidden"), Cs.Literal(text)));

    // A call whose caller is no user (McpCaller.UserId missing or not a Guid reaches the wrapper as Guid.Empty).
    private CsStatement[] Authentication(SecurityInputs input) =>
        input.Security.Authorize
            ? [Guard(NoGuidUser(), Answered(
                input, Gen.Conditional(UnreadableSubject(), SubjectNotGuid(), Refusal(UnauthorizedText))))]
            : [];

    // The return of a refusal the wrapper makes itself, no check of the application asked. McpHost refuses a private
    // tool before its wrapper, so what reaches one is a host that calls the tool itself, and a public tool that records
    // its actor. With a declared denial audit the fact is handed to it first.
    private static CsStatement Answered(SecurityInputs input, CsExpression refusal) => Cs.Return(
        input.Declarations.Audit is null
            ? refusal
            : Cs.Await(Cs.Id(WrapperRefused).Call(Cs.Id(Scope), Cs.Id("__uid"), Cs.Literal(input.Tool), refusal)));

    private static CsExpression NoGuidUser() =>
        Cs.Binary(CsOperator.Equal, Cs.Id("__uid"), Gen.TypeRef("System.Guid").Member("Empty"));

    private static CsExpression UnreadableSubject()
    {
        var subject = Cs.Id("__pat").Member("UserId");
        return Cs.Binary(CsOperator.AndAlso,
            Gen.IsNot(subject, Cs.ConstantPattern(Cs.Literal(null))),
            Cs.Unary(CsOperator.Not, EndpointEmit.Attempt("System.Guid", "__subject", subject)));
    }

    private CsExpression SubjectNotGuid() => Invalid(Cs.Literal(ValidationResponse.CurrentUserNotGuid));

    private CsStatement[] SubjectRefusal(SecurityInputs input, bool recordsActor) =>
        !input.Security.Authorize && recordsActor
            ? [Guard(Cs.Binary(CsOperator.AndAlso, NoGuidUser(), UnreadableSubject()),
                Answered(input, SubjectNotGuid()))]
            : [];

    private CsStatement ActorScope(ActionSecurity.Security security)
    {
        var enter = Cs.RawExpression(B.ActorEnter).Call(Cs.Id("__uid"));
        var noScope = Cast(Cs.Nullable(EndpointEmit.GlobalType("System.IDisposable")), Cs.Literal(null));
        return new CsStatement(StatementKind.UsingDeclaration)
        {
            Resource = Cs.Var("__actor", security.Authorize ? enter : Gen.Conditional(NoGuidUser(), noScope, enter)),
        };
    }

    private const string PatBindingType = "Neemle.ApiLite.PatBinding";
    private const string PatMapperType = "Neemle.ApiLite.IPatMapper";

    // A [CurrentPat] parameter the application's mapper fills: a class or an interface of the host's own.
    private static bool Mapped(ITypeSymbol type) =>
        type.SpecialType == SpecialType.None
        && type.TypeKind is Microsoft.CodeAnalysis.TypeKind.Class or Microsoft.CodeAnalysis.TypeKind.Interface;

    private static string TokenName(ITypeSymbol token) => token.WithNullableAnnotation(NullableAnnotation.None)
        .ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    // Written from the symbol, whole: the arguments of a generic class that holds the token type stay where they belong.
    private static CsType TokenCsType(ITypeSymbol token) => Cs.RawType(TokenName(token));

    internal static string MapperName(ITypeSymbol token) => PatMapperType + "<" + TokenName(token) + ">";

    internal static CsType MapperType(ITypeSymbol token) =>
        Cs.Generic("global::" + PatMapperType, TokenCsType(token));

    // The mapper is read after every gate of the tool. A parameter that takes no null answers Unauthorized when there is
    // nothing to hand it, and the action does not run; that refusal is handed to the declared denial audit.
    private CsExpression MappedToken(
        IParameterSymbol p, int position, List<CsStatement> reads, (AuditDeclaration? Audit, string Tool) refusal)
    {
        var local = $"__mapped{position}";
        reads.Add(Cs.Var(local, Gen.Generic(Gen.TypeRef(PatBindingType).Member("From"), TokenCsType(p.Type))
            .Call(Cs.Id("__pat"), Cs.Id(Scope))));
        if (p.NullableAnnotation == NullableAnnotation.Annotated) return Cs.Id(local);
        var held = $"__held{position}";
        var refused = new List<CsStatement>();
        if (refusal.Audit is { } audit)
            refused.Add(Cs.Statement(Cs.Await(RefusalRecord(
                audit, Cs.Id(Scope), Cs.Id("__uid"), Cs.Literal(RefusedTool), Cs.Literal(refusal.Tool)))));
        refused.Add(Cs.Return(Refusal(UnauthorizedText)));
        reads.Add(Guard(Gen.IsNot(Cs.Id(local), Gen.Capture(held)), [.. refused]));
        return Cs.Id(held);
    }

    // The token types a tool cannot run without a mapper for: one for each parameter the mapper fills that takes no null.
    internal static IEnumerable<ITypeSymbol> RequiredTokens(IMethodSymbol tool) =>
        tool.Parameters
            .Where(p => Carries(p, CurrentPatAttribute) && p.NullableAnnotation != NullableAnnotation.Annotated
                && p.Type.OriginalDefinition.ToDisplayString() != McpCallerType && Mapped(p.Type))
            .Select(p => p.Type);

    internal static Gen.AccessRow AccessRow(string tool, IMethodSymbol action, ActionSecurity.Security security) =>
        new(
            tool, security.Authorize, security.Permission, security.Gates.Count > 0 || AsksAModel(action),
            security.Schemes);

    private CsStatement[]? Reject(SecurityInputs input, string reason)
    {
        input.Reporter.Report(InvalidMcpRoleGate, reason);
        return null;
    }

    private CsStatement[] AuthorizerStatements()
    {
        var canonical = Cs.Id("__uid").Member("ToString").Call();
        return
        [
            Cs.Var("__authorizer", Gen.Generic(Gen.TypeRef(Resolver).Member("GetRequiredService"),
                Gen.TypeOf(AuthorizerType)).Call(Cs.Id(Scope))),
            Cs.Var("__user", Cs.Binary(CsOperator.Coalesce, Cs.Id("__pat").Member("UserId"), canonical)),
        ];
    }

    // The denial row REST files, for an MCP tool: the model id and the entity id come from tool arguments, and a
    // declaration that has no such argument cannot be filed and is reported instead of dropped.
    private bool TryDenialRow(SecurityInputs input, out DenialRow? row)
    {
        row = null;
        var declaration = input.Security.DenialAudits[0];
        var reason = DenialDeclarationReason(input, declaration);
        CsExpression entityId = Gen.TypeRef("System.Guid").Member("Empty");
        if (reason is null && declaration.EntityIdRouteParameter is { } name)
            reason = DenialEntityId(input, name, ref entityId);
        if (reason is not null)
        {
            input.Reporter.Report(InvalidMcpDenialAudit, reason);
            return false;
        }
        row = new DenialRow(declaration.EntityType!, declaration.Attempted!, entityId);
        return true;
    }

    // Why the declaration itself cannot be filed, or null.
    private static string? DenialDeclarationReason(
        SecurityInputs input, ApiGenerator.PermissionDenialAuditDeclaration declaration) =>
        input.Security.DenialAudits.Length != 1 ? "exactly one [AuditPermissionDenial] declaration is allowed"
            : input.Security.Permission is null ? "the declaration requires [RequirePermission]"
            : string.IsNullOrWhiteSpace(declaration.EntityType) || string.IsNullOrWhiteSpace(declaration.Attempted)
                ? "entityType and attempted must be non-blank compile-time strings"
            : DeclaredRowReason(input, input.Declared);

    // The entity id the row carries, taken from the named required Guid argument; else the reason it cannot be.
    private static string? DenialEntityId(SecurityInputs input, string name, ref CsExpression entityId)
    {
        if (input.Slots.TryGetValue(name, out var slot) && slot.Helper == "GidN" && !slot.Optional)
        {
            entityId = Cs.Id(slot.Expr);
            return null;
        }
        return $"EntityIdRouteParameter '{name}' must name a required Guid parameter the tool binds "
            + $"(this tool binds {List(input.Slots.Keys)})";
    }

    internal static readonly DiagnosticDescriptor InvalidMcpRoleGate = new(
        "APILITE035", "A model gate on an [McpTool] cannot be asked as the REST endpoint asks it",
        "{0}: {1}",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor InvalidMcpDenialAudit = new(
        "APILITE034", "An [AuditPermissionDenial] on an [McpTool] cannot be filed as the REST endpoint files it",
        "{0}: {1}",
        "ApiLite", DiagnosticSeverity.Error, true);
}
