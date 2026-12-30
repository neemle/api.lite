using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class HostMemberNamesTests
{
    private const string Builder = "GateQuestions.cs";

    private static readonly HashSet<string> Watched =
    [
        "ModelDeclaration.Methods", "ModelMethods.Reach", "ModelMethods.ParentOf", "ModelMethods.Permission",
        "ModelMethods.Resolve", "GateDeclaration.Method", "AuditDeclaration.Method", "WriteAuditDeclaration.Method",
        "ModelHookPlan.Question", "McpToolGenerator.Question", "DeclaredTypes.Pascal",
    ];

    private static readonly HashSet<string> Literals = ["HasPermissionAsync", "Of"];

    private static readonly HashSet<string> Spellings =
        [.. Watched.Select(watched => watched[(watched.IndexOf('.') + 1)..])];

    private static readonly string[] Decisions =
    [
        "CurrentUserEmit.cs HookTakes ModelHookPlan.Question tested",
        "CurrentUserEmit.cs HookTakes ModelMethods.Permission tested",
        "McpToolGenerator.Access.cs AsksPlainQuestion ModelMethods.Permission tested",
        "McpToolGenerator.Access.cs DeclaredServices McpToolGenerator.Question called",
        "McpToolGenerator.Access.cs DeclaredServices ModelMethods.ParentOf tested",
        "McpToolGenerator.Access.cs DeclaredServices ModelMethods.Permission tested",
        "McpToolGenerator.Access.cs ModelShape ModelMethods.Resolve tested",
        "McpToolGenerator.Access.cs CheckStatements McpToolGenerator.Question called",
        "McpToolGenerator.Access.cs Question GateDeclaration.Method taken",
        "McpToolGenerator.Access.cs Question ModelMethods.Reach taken",
        "McpToolGenerator.Access.cs ResolveStatements ModelMethods.Resolve taken",
        "McpToolGenerator.Audit.cs ModelId DeclaredTypes.Pascal called",
        "McpToolGenerator.Permission.cs RootCheck ModelMethods.Permission tested",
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
        "RemovedAuthorizerMember.cs RemovedAuthorizerMember HasPermissionAsync written",
    ];

    private static readonly string[] Members =
    [
        "BodyEmit.cs body.BodyTypeName",
        "BodyEmit.cs map.Member",
        "BodyEmit.cs member",
        "BodyEmit.cs member",
        "BodyEmit.cs member",
        "BodyEmit.cs method",
        "BodyEmit.cs name",
        "CheckEmit.cs rule.Args[1]",
        "EndpointEmit.cs \"Map\" + a.Verb",
        "EndpointEmit.cs a.Name",
        "EndpointEmit.cs ok",
        "EndpointEmit.cs ok",
        "EndpointEmit.cs style",
        "McpToolGenerator.Access.cs use.Model.Methods.Resolve!",
        "McpToolGenerator.Audit.cs name",
        "McpToolGenerator.cs EchoHelper",
        "McpToolGenerator.cs SetReader(type) + \"At\"",
        "McpToolGenerator.cs action.Name",
        "McpToolGenerator.cs binder.Helper",
        "McpToolGenerator.cs binder.Helper",
        "McpToolGenerator.cs binder.Helper",
        "McpToolGenerator.cs hop.Name",
        "McpToolGenerator.cs m.Name",
        "McpToolGenerator.cs member",
        "McpToolGenerator.cs render.Method!.Name",
        "McpToolGenerator.cs structured.Name",
        "McpToolGenerator.cs typeInfo",
        "ValidEmit.cs size",
        "ValidationEmit.cs flag.ToString()",
        "ValidationEmit.cs method",
        "ValidationEmit.cs rule.Args[1]",
        "ValidationEmit.cs rule.Member",
        "ValidationEmit.cs test",
    ];

    private static readonly CSharpParseOptions Parsing =
        new(LanguageVersion.Preview, preprocessorSymbols: ["APILITE_GENERATOR"]);

    private static readonly string Sources = Path.Combine(LibraryTree.Root, "src", "Neemle.ApiLite.Generator");

    private static readonly string[] Linked =
    [
        "ApiRoutePrefixDefault.cs", "ValidationResponse.cs", "Auth/OpenApi/SecurityMarker.cs",
        "Auth/Providers/ProviderName.cs",
    ];

    private static readonly GeneratorCompileHarness.Uncompilable NewerLanguage = new(
        "the generator's sources are built by the SDK's compiler, and the older Roslyn that reads them here refuses "
        + "two things in them",
        "CS0306 The type 'ReadOnlySpan<char>' may not be used as a type argument",
        "CS1061 'WireIgnore' does not contain a definition for 'Add'");

    private static readonly Lazy<CSharpCompilation> Generator = new(Compiled);

    [Fact(DisplayName = "[APIL-219] AC4 no emitter but the builder names a gate, permission or audit member of a "
        + "host service; every other read of such a name is listed one by one, as tested, taken or called")]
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
        var probe = Probe(member);

        var seen = Names(GeneratorCompileHarness.Compiles(
            Generator.Value.AddSyntaxTrees(probe), NewerLanguage), probe).Select(n => $"{n.Name} {n.Use}");

        Assert.Equal(read, string.Join(" ", seen));
    }

    [Fact(DisplayName = "[APIL-219] AC4 every member an emitter writes from a value is listed, so a name that a "
        + "listed read or a deconstruction hands on cannot reach a call unseen")]
    public void The_emitters_write_no_unlisted_member()
    {
        var found = Generator.Value.SyntaxTrees
            .Where(tree => IsEmitter(tree.FilePath))
            .SelectMany(tree => FromValues(Generator.Value, tree)
                .Select(name => $"{Path.GetFileName(tree.FilePath)} {name}"))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(Members.Order(StringComparer.Ordinal), found);
    }

    [Theory(DisplayName = "[APIL-219] AC4 a member written from a value is seen, a literal one is not")]
    [InlineData("object A(CsExpression target, string held) => target.Member(held);", "held")]
    [InlineData("object A(CsExpression target, string held) => CsEmit.ConditionalMember(target, held);", "held")]
    [InlineData("object A(CsExpression target) => target.Member(\"Count\");", "")]
    public void A_member_from_a_value_is_seen(string member, string names)
    {
        var probe = Probe(member);

        var seen = FromValues(
            GeneratorCompileHarness.Compiles(Generator.Value.AddSyntaxTrees(probe), NewerLanguage), probe);

        Assert.Equal(names, string.Join(" ", seen));
    }

    [Fact(DisplayName = "[APIL-219] AC4 the declaration readers, which are not searched, write no call")]
    public void The_readers_write_no_call() => Assert.DoesNotContain(
        Directory.GetFiles(Path.Combine(Sources, "Declarations"), "*.cs"),
        file => File.ReadAllText(file).Contains(".Member(", StringComparison.Ordinal));

    private static SyntaxTree Probe(string member) => CSharpSyntaxTree.ParseText(
        "#nullable enable\nusing Neemle.CSharpComposer;\nusing Neemle.CSharpComposer.Model;\n"
        + "namespace Neemle.ApiLite.Generator; "
        + "internal sealed class Probe { " + member + " }",
        Parsing, "Probe.cs");

    private static IEnumerable<string> FromValues(CSharpCompilation compilation, SyntaxTree tree)
    {
        var model = compilation.GetSemanticModel(tree);
        return tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Select(call => MemberName(model, call))
            .OfType<ExpressionSyntax>()
            .Where(name => !name.IsKind(SyntaxKind.StringLiteralExpression))
            .Select(name => name.ToString());
    }

    private static ExpressionSyntax? MemberName(SemanticModel model, InvocationExpressionSyntax call)
    {
        if (model.GetSymbolInfo(call).Symbol is not IMethodSymbol method) return null;
        var position = method.Name switch
        {
            "Member" when method.ContainingNamespace.ToDisplayString()
                .StartsWith("Neemle.CSharpComposer", StringComparison.Ordinal) => 0,
            "ConditionalMember" when method.ContainingType.Name == "CsEmit" => 1,
            _ => -1,
        };
        return position < 0 ? null : call.ArgumentList.Arguments[position].Expression;
    }

    private static bool IsEmitter(string file) =>
        file.StartsWith(Sources, StringComparison.Ordinal)
        && Path.GetFileName(file) != Builder
        && !file.StartsWith(Path.Combine(Sources, "Declarations"), StringComparison.Ordinal);

    private static IEnumerable<(string Within, string Name, string Use)> Names(
        CSharpCompilation compilation, SyntaxTree tree)
    {
        var model = compilation.GetSemanticModel(tree);
        foreach (var node in tree.GetRoot().DescendantNodes())
        {
            if (Written(node) is { } text) yield return (Within(node), text, "written");
            if (Spelled(node) is { } name && Bound(model, name) is { } read)
                yield return (Within(node), read.Name, read.Use);
        }
    }

    private static string? Written(SyntaxNode node) =>
        node is LiteralExpressionSyntax literal && Literals.Contains(literal.Token.ValueText)
            ? literal.Token.ValueText
            : null;

    private static SimpleNameSyntax? Spelled(SyntaxNode node) =>
        node is SimpleNameSyntax name && Spellings.Contains(name.Identifier.ValueText) && !Declares(name)
            ? name
            : null;

    private static bool Declares(SimpleNameSyntax name) => name.Parent
        is NameColonSyntax { Parent: ArgumentSyntax { Parent: TupleExpressionSyntax } }
        or NameEqualsSyntax { Parent: AnonymousObjectMemberDeclaratorSyntax };

    private static (string Name, string Use)? Bound(SemanticModel model, SimpleNameSyntax name)
    {
        var info = model.GetSymbolInfo(name);
        var symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
        Assert.True(symbol is not null,
            $"{Path.GetFileName(name.SyntaxTree.FilePath)}: '{name.Parent}' binds to nothing, so it cannot be judged");
        if (symbol is not (IPropertySymbol or IMethodSymbol)) return null;
        var key = $"{symbol.ContainingType?.Name}.{symbol.Name}";
        if (!Watched.Contains(key) || key == "ModelDeclaration.Methods" && LeadsOn(name)) return null;
        return (key, symbol is IMethodSymbol ? "called" : Use(name));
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
        return GeneratorCompileHarness.Compiles(CSharpCompilation.Create(
            "GeneratorNames",
            own.Concat(linked).Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file), Parsing, file)),
            GeneratorCompileHarness.PlatformReferences(
                path => Path.GetFileName(path) == "Neemle.ApiLite.Generator.dll"),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)), NewerLanguage);
    }

    private static bool Built(string file) =>
        Path.GetRelativePath(Sources, file).Split(Path.DirectorySeparatorChar)[0] is "bin" or "obj";
}
