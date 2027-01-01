using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationCallGateBoundaryTests
{
    private static readonly Regex Services = new(
        "IAuthorizer|IAdmissionStage|^AdmissionStage$|HasPermissionAsync|AdmitAsync|"
        + "^(Methods|ParentOf|Resolve|Question)$");

    private static readonly Regex ServiceOfAModel = new(@"\b(Own|Root|model|declared)\??\.Service\b");

    private static readonly Regex Security = new(
        @"^(global::)?(Neemle\.ApiLite\.)?"
        + "(Authorize|RequirePermission|AuditPermissionDenial|CurrentUser|CurrentPat|McpAccess|Permission|"
        + "DenialAudit|Access)Attribute$");

    private const string DeclaredNeed = "ProtocolRegistrationEmit.cs AdmissionStage";

    private static readonly string[] Readers = ["ActionSecurity.cs", "OperationReader.cs"];

    private static readonly string[] NamingBeforeTheProtocols =
    [
        "BodyGraph.cs", "BoundTypes.cs", "EndpointEmit.cs", "McpEventDeclarations.cs", "McpToolGenerator.Access.cs",
        "McpToolGenerator.Security.cs", "McpToolGenerator.cs", "ParameterRoles.cs", "ToolArguments.cs",
        "UnaskedGate.Judge.cs", "UndeclaredLibraryModel.Tool.cs",
    ];

    private static readonly string Generator = Path.Combine(LibraryTree.Root, "src", "Neemle.ApiLite.Generator");

    private static readonly string Runtime = Path.Combine(LibraryTree.Root, "src", "Neemle.ApiLite.Runtime");

    private static IEnumerable<string> Protocols() =>
        new[] { Path.Combine(Generator, "Protocols") }
            .Concat(new[] { "Protocols", "Grpc", "Soap" }.Select(folder => Path.Combine(Runtime, folder)))
            .SelectMany(folder => LibraryTree.SourceFiles(folder));

    private static IEnumerable<string> Named(Regex watched, string code) =>
        CSharpSyntaxTree.ParseText(code).GetRoot().DescendantTokens()
            .Where(t => t.IsKind(SyntaxKind.IdentifierToken) || t.IsKind(SyntaxKind.StringLiteralToken))
            .Select(t => t.ValueText)
            .Where(text => watched.IsMatch(text))
            .Distinct();

    private static IEnumerable<string> Found(Regex watched, IEnumerable<string> files) =>
        files.SelectMany(file => Named(watched, File.ReadAllText(file))
            .Select(name => Path.GetFileName(file) + " " + name));

    [Fact(DisplayName = "[APIL-238 AC7] no protocol emitter and no runtime protocol folder names an authorizer, an "
        + "admission stage or a model service")]
    public void Protocol_code_names_no_checking_service()
    {
        var files = Protocols().ToList();

        Assert.Contains(files, x => x.EndsWith("OperationCallGates.cs", StringComparison.Ordinal));
        Assert.Contains(files, x => x.EndsWith("ProtocolAuthentication.cs", StringComparison.Ordinal));
        Assert.Equal([DeclaredNeed], Found(Services, files));
        Assert.DoesNotContain(files, x => ServiceOfAModel.IsMatch(File.ReadAllText(x)));
    }

    [Fact(DisplayName = "[APIL-238 AC7] no protocol emitter or runtime protocol folder names a security attribute")]
    public void Protocol_code_names_no_security_attribute() => Assert.Empty(Found(Security, Protocols()));

    [Fact(DisplayName = "[APIL-238 AC7] outside the readers, only the files that did before the protocols name a "
        + "security attribute, so no new emitter reads one")]
    public void No_new_emitter_names_a_security_attribute()
    {
        var naming = LibraryTree.SourceFiles(Generator)
            .Where(file => Named(Security, File.ReadAllText(file)).Any())
            .Select(file => Path.GetFileName(file))
            .Except(Readers)
            .Order(StringComparer.Ordinal);

        Assert.Equal(NamingBeforeTheProtocols.Order(StringComparer.Ordinal), naming);
    }

    [Theory(DisplayName = "[APIL-238 AC7] a name of a checking service or a security attribute is seen")]
    [InlineData("class P { object A() => Service(\"Neemle.ApiLite.IAuthorizer\"); }", true, false)]
    [InlineData("class P { object A(ApiLiteBindings b) => b.AdmissionStage; }", true, false)]
    [InlineData("class P { object A(ModelDeclaration m) => m.Methods.Reach; }", true, false)]
    [InlineData("class P { object A() => ActionSecurity.PermissionAttribute; }", false, true)]
    [InlineData("class P { string A = \"global::Neemle.ApiLite.AuthorizeAttribute\"; }", false, true)]
    [InlineData("class P { object A(ModelHookPlan p) => p.Own.Token; }", false, false)]
    [InlineData("class P { void Reach(string type) => Reach(type); }", false, false)]
    public void Every_watched_name_is_seen(string code, bool service, bool security)
    {
        Assert.Equal(service, Named(Services, code).Any());
        Assert.Equal(security, Named(Security, code).Any());
    }

    [Theory(DisplayName = "[APIL-238 AC7] the service of a model is seen where it is read")]
    [InlineData("object A(ModelHookPlan p) => p.Own.Service;", true)]
    [InlineData("object A(ModelHookPlan p) => p.Root.Service;", true)]
    [InlineData("object A(ModelDeclaration model) => model.Service;", true)]
    [InlineData("object A(ProtocolOperation p) => p.Marker.Service;", false)]
    public void A_model_service_is_seen(string code, bool seen) => Assert.Equal(seen, ServiceOfAModel.IsMatch(code));
}
