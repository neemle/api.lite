using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

// Who may name a method of a model, gate or audit service. The generator's sources are compiled here and every name is
// bound, so a method name that travels through a local or a pattern is seen where it is read. GateQuestions writes the
// calls. The places listed below read a name too, one row for each read: "tested" asks only whether it is declared,
// "taken" passes the value on, "called" is a helper that answers with such a name.
[Trait("Layer", "Unit")]
public sealed class HostMemberNamesTests
{
    private const string Builder = "GateQuestions.cs";

    // Type and member whose value is the name of a method of a host service, or writes the property of a model on a
    // facts object or a written row.
    private static readonly HashSet<string> Watched =
    [
        "ModelDeclaration.Methods", "ModelMethods.Reach", "ModelMethods.ParentOf", "ModelMethods.Permission",
        "ModelMethods.Resolve", "GateDeclaration.Method", "AuditDeclaration.Method", "WriteAuditDeclaration.Method",
        "ModelHookPlan.Question", "McpToolGenerator.Question", "DeclaredTypes.Pascal",
    ];

    // Names written as text: the authorizer's member and the facts factory.
    private static readonly HashSet<string> Literals = ["HasPermissionAsync", "Of"];

    private static readonly string[] Decisions =
    [
        // Whether the endpoint reads the current user.
        "CurrentUserEmit.cs HookTakes ModelHookPlan.Question tested",
        "CurrentUserEmit.cs HookTakes ModelMethods.Permission tested",
        // Which services a tool needs at start-up, and whether its [McpAccess] names a usable model.
        "McpToolGenerator.Access.cs AsksPlainQuestion ModelMethods.Permission tested",
        "McpToolGenerator.Access.cs DeclaredServices McpToolGenerator.Question called",
        "McpToolGenerator.Access.cs DeclaredServices ModelMethods.ParentOf tested",
        "McpToolGenerator.Access.cs DeclaredServices ModelMethods.Permission tested",
        "McpToolGenerator.Access.cs ModelShape ModelMethods.Resolve tested",
        // Which question a tool asks: handed to the builder in its plan.
        "McpToolGenerator.Access.cs CheckStatements McpToolGenerator.Question called",
        "McpToolGenerator.Access.cs Question GateDeclaration.Method taken",
        "McpToolGenerator.Access.cs Question ModelMethods.Reach taken",
        // MCP only: the Resolve call turns an argument's id into a model id. It is no gate, permission or audit call.
        "McpToolGenerator.Access.cs ResolveStatements ModelMethods.Resolve taken",
        // MCP only: the property of the written row that the write audit is filled from.
        "McpToolGenerator.Audit.cs ModelId DeclaredTypes.Pascal called",
        // Whether the authorizer has to be resolved first.
        "McpToolGenerator.Permission.cs RootCheck ModelMethods.Permission tested",
        // The plan of an endpoint, which the builder turns into calls.
        "ModelHooks.cs Forbids ModelHookPlan.Question tested",
        "ModelHooks.cs Plan ModelDeclaration.Methods taken",
        "ModelHooks.cs Plan ModelMethods.Reach tested",
        "ModelHooks.cs Plan ModelMethods.ParentOf tested",
        "ModelHooks.cs Plan ModelMethods.Permission tested",
        "ModelHooks.cs Plan GateDeclaration.Method taken",
        "ModelHooks.cs Plan ModelMethods.Reach taken",
        "ModelHooks.cs Services ModelHookPlan.Question tested",
        "ModelHooks.cs Services ModelMethods.Permission tested",
        "RegistrationGenerator.cs EmitModule ModelMethods.Permission tested",
        // The build error about a removed authorizer member.
        "RemovedAuthorizerMember.cs RemovedAuthorizerMember HasPermissionAsync written",
    ];

    private static readonly CSharpParseOptions Parsing =
        new(LanguageVersion.Preview, preprocessorSymbols: ["APILITE_GENERATOR"]);

    private static readonly string Sources = Path.Combine(LibraryTree.Root, "src", "Neemle.ApiLite.Generator");

    private static readonly string[] Linked =
    [
        "ApiRoutePrefixDefault.cs", "ValidationResponse.cs", "Auth/OpenApi/SecurityMarker.cs",
        "Auth/Providers/ProviderName.cs",
    ];

    private static readonly Lazy<CSharpCompilation> Generator = new(Compiled);

    [Fact(DisplayName = "[APIL-219] AC4 no emitter but the builder names a gate, permission or audit member of a "
        + "host service; every other read of such a name is a listed decision, counted one by one")]
    public void Only_the_builder_and_the_listed_decisions_name_a_host_member()
    {
        var found = Generator.Value.SyntaxTrees
            .Where(tree => IsEmitter(tree.FilePath))
            .SelectMany(tree => Names(Generator.Value, tree)
                .Select(n => $"{Path.GetFileName(tree.FilePath)} {n.Within} {n.Name} {n.Use}"))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(Decisions.Order(StringComparer.Ordinal), found);
    }

    [Fact(DisplayName = "[APIL-219] AC4 the builder itself is seen to name them, so the search is not vacuous")]
    public void The_builder_is_seen_to_name_them()
    {
        var tree = Generator.Value.SyntaxTrees.Single(t => Path.GetFileName(t.FilePath) == Builder);

        var names = Names(Generator.Value, tree).Select(n => n.Name).Distinct().Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(
            [
                "AuditDeclaration.Method", "DeclaredTypes.Pascal", "HasPermissionAsync", "ModelHookPlan.Question",
                "ModelMethods.ParentOf", "ModelMethods.Permission", "Of", "WriteAuditDeclaration.Method",
            ],
            names);
    }

    [Theory(DisplayName = "[APIL-219] AC4 a name is seen however it is read")]
    [InlineData("object A(ModelDeclaration m) => m.Methods.ParentOf!;", "ModelMethods.ParentOf taken")]
    [InlineData("object A(ModelDeclaration m) { var (_, p, _, _) = m.Methods; return p!; }",
        "ModelDeclaration.Methods taken")]
    [InlineData("object A(ModelMethods m) => m is { Permission: { } held } ? held : \"\";",
        "ModelMethods.Permission taken")]
    [InlineData("object A(ModelMethods m) => m.Reach!;", "ModelMethods.Reach taken")]
    [InlineData("object A(ModelDeclaration m) => m.Methods.Permission is { } own ? own : \"\";",
        "ModelMethods.Permission taken")]
    [InlineData("bool A(ModelDeclaration m) => m.Methods.ParentOf is null;", "ModelMethods.ParentOf tested")]
    [InlineData("object A(GateDeclaration? g) => g?.Method ?? \"\";", "GateDeclaration.Method taken")]
    [InlineData("object A(AuditDeclaration a) => a.Method;", "AuditDeclaration.Method taken")]
    [InlineData("object A(WriteAuditDeclaration a) => a.Method;", "WriteAuditDeclaration.Method taken")]
    [InlineData("object A(ModelHookPlan p) => p.Question!;", "ModelHookPlan.Question taken")]
    [InlineData("bool A(ModelHookPlan p) => p is { Question: not null };", "ModelHookPlan.Question tested")]
    [InlineData("object A(ModelDeclaration m) => DeclaredTypes.Pascal(m.Token);", "DeclaredTypes.Pascal called")]
    [InlineData("string A = \"HasPermissionAsync\";", "HasPermissionAsync written")]
    public void A_name_is_seen(string member, string read)
    {
        var probe = CSharpSyntaxTree.ParseText(
            "#nullable enable\nnamespace Neemle.ApiLite.Generator; internal sealed class Probe { " + member + " }",
            Parsing, "Probe.cs");

        var seen = Names(Generator.Value.AddSyntaxTrees(probe), probe).Select(n => $"{n.Name} {n.Use}");

        Assert.Equal(read, string.Join(" ", seen));
    }

    [Fact(DisplayName = "[APIL-219] AC4 the declaration readers, which are not searched, write no call")]
    public void The_readers_write_no_call() => Assert.DoesNotContain(
        Directory.GetFiles(Path.Combine(Sources, "Declarations"), "*.cs"),
        file => File.ReadAllText(file).Contains(".Member(", StringComparison.Ordinal));

    private static bool IsEmitter(string file) =>
        file.StartsWith(Sources, StringComparison.Ordinal)
        && Path.GetFileName(file) != Builder
        && !file.StartsWith(Path.Combine(Sources, "Declarations"), StringComparison.Ordinal);

    // Every read of a watched name in one file, with the method or type it stands in. A watched spelling that binds to
    // nothing fails here: the search would otherwise pass over it.
    private static IEnumerable<(string Within, string Name, string Use)> Names(
        CSharpCompilation compilation, SyntaxTree tree)
    {
        var model = compilation.GetSemanticModel(tree);
        var spellings = Watched.Select(w => w.Substring(w.IndexOf('.') + 1)).ToHashSet(StringComparer.Ordinal);
        foreach (var node in tree.GetRoot().DescendantNodes())
        {
            if (node is LiteralExpressionSyntax literal && Literals.Contains(literal.Token.ValueText))
                yield return (Within(node), literal.Token.ValueText, "written");
            if (node is not SimpleNameSyntax name || !spellings.Contains(name.Identifier.ValueText)) continue;
            // A name given to a tuple element or an anonymous member declares it and reads nothing.
            if (name.Parent is NameColonSyntax { Parent: ArgumentSyntax { Parent: TupleExpressionSyntax } }
                or NameEqualsSyntax { Parent: AnonymousObjectMemberDeclaratorSyntax }) continue;
            var info = model.GetSymbolInfo(name);
            var symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
            Assert.True(symbol is not null,
                $"{Path.GetFileName(tree.FilePath)}: '{name.Parent}' binds to nothing, so it cannot be judged");
            if (symbol is not (IPropertySymbol or IMethodSymbol)) continue;
            var key = $"{symbol.ContainingType?.Name}.{symbol.Name}";
            if (!Watched.Contains(key)) continue;
            // The methods record on the way to one of its members: the member is the read.
            if (key == "ModelDeclaration.Methods" && LeadsOn(name)) continue;
            yield return (Within(node), key, symbol is IMethodSymbol ? "called" : Use(name));
        }
    }

    private static bool LeadsOn(SimpleNameSyntax name)
    {
        SyntaxNode read = name.Parent is MemberAccessExpressionSyntax access && access.Name == name ? access : name;
        return read.Parent is MemberAccessExpressionSyntax next && next.Expression == read;
    }

    private static string Use(SimpleNameSyntax name)
    {
        SyntaxNode read = name;
        while (read.Parent is MemberAccessExpressionSyntax access && access.Name == read
               || read.Parent is MemberBindingExpressionSyntax
               || read.Parent is ConditionalAccessExpressionSyntax conditional && conditional.WhenNotNull == read)
            read = read.Parent;
        var tested = read.Parent switch
        {
            IsPatternExpressionSyntax test => IsNullTest(test.Pattern),
            BaseExpressionColonSyntax { Parent: SubpatternSyntax part } => IsNullTest(part.Pattern),
            _ => false,
        };
        return tested ? "tested" : "taken";
    }

    private static bool IsNullTest(PatternSyntax pattern) => pattern switch
    {
        ConstantPatternSyntax constant => constant.Expression.IsKind(SyntaxKind.NullLiteralExpression),
        UnaryPatternSyntax negated => IsNullTest(negated.Pattern),
        _ => false,
    };

    private static string Within(SyntaxNode node) =>
        node.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault()?.Identifier.ValueText
        ?? node.Ancestors().OfType<BaseTypeDeclarationSyntax>().First().Identifier.ValueText;

    private static CSharpCompilation Compiled()
    {
        var own = Directory.GetFiles(Sources, "*.cs", SearchOption.AllDirectories)
            .Where(file => !Built(file));
        var linked = Linked.Select(file =>
            LibraryTree.Path(["src", "Neemle.ApiLite.Runtime", .. file.Split('/')]));
        return CSharpCompilation.Create(
            "GeneratorNames",
            own.Concat(linked).Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file), Parsing, file)),
            GeneratorCompileHarness.PlatformReferences(
                path => Path.GetFileName(path) == "Neemle.ApiLite.Generator.dll"),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static bool Built(string file) =>
        Path.GetRelativePath(Sources, file).Split(Path.DirectorySeparatorChar)[0] is "bin" or "obj";
}
