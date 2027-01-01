using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class ProtocolRegistrationEmit
{
    internal static string HintName(string surface) => "ApiLite.Registration." + surface + ".g.cs";

    internal static RegistrationGenerator.Seam? Read(IMethodSymbol marked, ModelDeclarations declarations)
    {
        var method = marked.PartialDefinitionPart ?? marked;
        var controller = method.ContainingType;
        if (!ApiPipeline.IsEmitted(controller)) return null;
        if (RegistrationGenerator.Read(controller, declarations) is not { } seam) return null;
        var actions = OperationReader.VerbActions(controller)
            .Zip(seam.Controller.Actions, (verb, action) => (verb.Method, Action: action))
            .Where(x => SymbolEqualityComparer.Default.Equals(x.Method, method))
            .Select(x => x.Action)
            .ToImmutableArray();
        return actions.Length == 0 ? null : seam with { Controller = seam.Controller with { Actions = actions } };
    }

    internal static void Add(
        SourceProductionContext spc, Project project, Protocol protocol,
        IEnumerable<RegistrationGenerator.Seam?> marked)
    {
        var read = marked.OfType<RegistrationGenerator.Seam>().ToList();
        if (read.Count > 0) spc.AddSource(HintName(protocol.Surface), Render(project, protocol, read));
    }

    private static string Render(
        Project project, Protocol protocol, List<RegistrationGenerator.Seam> marked) =>
        CsEmit.Document(CsEmit.GeneratedNamespace)
            .Class(project.Token + "_" + protocol.Surface + "Registration").Internal().Static()
            .Method(Cs.Void, "Register").Internal().Static()
            .Attribute(Cs.Attribute(Cs.Type(RegistrationGenerator.ModuleInitializer)))
            .Body(Cs.Statement(CsEmit.TypeReference("global::Neemle.ApiLite.ApiLiteRegistry")
                .Member("RegisterProtocol").Call(Module(project, protocol, marked)))).End()
            .End().Render();

    private static CsExpression Module(
        Project project, Protocol protocol, List<RegistrationGenerator.Seam> marked)
    {
        var requires = RegistrationGenerator.Requirements(marked, project.AdmissionStage, project.Declarations);
        return McpToolEmit.New(EndpointEmit.GlobalType("Neemle.ApiLite.ApiLiteProtocolModule")) with
        {
            Initializer = McpToolEmit.Initializer(
                Set("Assembly", Cs.Literal(project.Assembly)),
                Set("Surface", EndpointEmit.Global("Neemle.ApiLite.AuthSurface").Member(protocol.Surface)),
                Set("Enabled", protocol.Enabled),
                Set("Paths", protocol.Paths),
                Set("Map", protocol.Map),
                Set("Requires", McpToolEmit.ArrayOf(
                    EndpointEmit.GlobalType("Neemle.ApiLite.ApiLiteRequirement"), requires.ToArray()))),
        };
    }

    private static CsExpression Set(string member, CsExpression value) => Cs.Assign(Cs.Id(member), value);

    internal sealed record Project(
        string Token, string Assembly, string AdmissionStage, ModelDeclarations Declarations);

    internal sealed record Protocol(string Surface, CsExpression Enabled, CsExpression Paths, CsExpression Map);
}
