using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

public sealed partial class McpToolGenerator
{
    // The service of the [assembly: ApiLiteWriteAudit] declaration, when this tool of a declaring host records the
    // success of its write through it (it names Audit); the startup requirement of that service.
    internal static string? WriteAuditService(IMethodSymbol tool, ModelDeclarations declarations) =>
        !declarations.Bridged && declarations.WriteAudit is { } audit
        && (Named(tool.GetAttributes().First(x => x.ClassName() == ToolAttribute), "Audit") as string ?? "")
            .Trim().Length > 0
            ? ModelHooks.Plain(audit.Service)
            : null;

    // The awaited call of the declared write-audit method, bound by parameter name from what the tool knows: the
    // caller, the two words of Audit, the Id of the row StampFrom lands on and, for a model token, the property of that
    // row named after it. Null after reporting why the tool cannot be emitted.
    private static CsStatement? WriteAuditCall(
        SourceProductionContext spc, string where, ModelDeclarations declarations, CsExpression? row,
        ITypeSymbol target, string entityType, string action)
    {
        if (row is null)
        {
            Refuse(spc, where,
                "Audit is declared but StampFrom is not. The audit record names the row the write produced, and "
                + "StampFrom names where that row is — use \".\" when the OK value IS that row");
            return null;
        }

        if (declarations.WriteAudit is not { } audit)
        {
            Refuse(spc, where,
                "Audit is declared, but the host declares no [assembly: ApiLiteWriteAudit] service to record it "
                + "with. Declare [assembly: ApiLiteWriteAudit(typeof(Service), nameof(Service.Method))] naming a "
                + "method whose parameters are named actor, entityType, entityId, action and, optionally, a model token");
            return null;
        }

        if (Member(target, "Id") is not { } id || !ModelHooks.IsGuid(DeclaredTypes.Qualified(id.Type)))
        {
            Refuse(spc, where,
                $"Audit is declared but StampFrom lands on {target.ToDisplayString()}, which has no public 'Id' "
                + "property of type Guid — an audit record names the entity it is about and that id cannot be guessed");
            return null;
        }

        var arguments = new List<CsExpression>();
        foreach (var parameter in audit.Parameters)
        {
            CsExpression? value = parameter.Kind switch
            {
                WriteAuditParameterKind.Actor => Cs.Id("__uid"),
                WriteAuditParameterKind.EntityType => Cs.Literal(entityType),
                WriteAuditParameterKind.EntityId => row.Member("Id"),
                WriteAuditParameterKind.Action => Cs.Literal(action),
                _ => ModelId(spc, where, declarations.Find(parameter.Model!)!, row, target),
            };
            if (value is null) return null;
            arguments.Add(value);
        }

        return Cs.Statement(Cs.Await(ServiceOf(audit.Service).Member(audit.Method).Call(arguments.ToArray())));
    }

    private static CsExpression? ModelId(
        SourceProductionContext spc, string where, ModelDeclaration model, CsExpression row, ITypeSymbol target)
    {
        var name = DeclaredTypes.Pascal(model.Token);
        if (Member(target, name) is { } member && DeclaredTypes.Qualified(member.Type) == model.IdType)
            return row.Member(name);
        Refuse(spc, where,
            $"the write-audit method takes the model token '{model.Token}', so StampFrom must land on a type with a "
            + $"public property '{name}' of type {model.IdType.Replace("global::", "")}, and "
            + $"{target.ToDisplayString()} has none — the id is read from there and cannot be guessed");
        return null;
    }

    private static IPropertySymbol? Member(ITypeSymbol type, string name)
    {
        for (var at = type; at is not null; at = at.BaseType)
            if (at.GetMembers(name).OfType<IPropertySymbol>().FirstOrDefault(
                    p => !p.IsStatic && !p.IsWriteOnly && p.DeclaredAccessibility == Accessibility.Public) is { } found)
                return found;
        return null;
    }
}
