using System.Collections.Generic;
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
        if (!ApiPipeline.IsEmitted(method.ContainingType)) return null;
        var reads = OperationReader.Read(method, declarations).ToList();
        return reads.Count == 0 ? null : RegistrationGenerator.Read(method.ContainingType, declarations, reads);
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
                .Member("RegisterProtocol").Call(RegistrationGenerator.EmitModule(
                    marked, project.AdmissionStage, project.Declarations,
                    requires => Module(project, protocol, requires))))).End()
            .End().Render();

    private static CsExpression Module(Project project, Protocol protocol, List<CsExpression> requires) =>
        McpToolEmit.New(EndpointEmit.GlobalType("Neemle.ApiLite.ApiLiteProtocolModule")) with
        {
            Initializer = McpToolEmit.Initializer(
                Set("Assembly", Cs.Literal(project.Assembly)),
                Set("Surface", EndpointEmit.Global("Neemle.ApiLite.AuthSurface." + protocol.Surface)),
                Set("Enabled", protocol.Enabled),
                Set("Paths", protocol.Paths),
                Set("Map", protocol.Map),
                Set("Requires", McpToolEmit.ArrayOf(
                    EndpointEmit.GlobalType("Neemle.ApiLite.ApiLiteRequirement"), requires.ToArray()))),
        };

    private static CsExpression Set(string member, CsExpression value) => Cs.Assign(Cs.Id(member), value);

    internal sealed record Project(
        string Token, string Assembly, string AdmissionStage, ModelDeclarations Declarations);

    internal sealed record Protocol(string Surface, CsExpression Enabled, CsExpression Paths, CsExpression Map);
}
