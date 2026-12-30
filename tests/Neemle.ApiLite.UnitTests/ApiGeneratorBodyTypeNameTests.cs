using System;
using System.Linq;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

public class ApiGeneratorBodyTypeNameTests
{
    private static readonly MetadataReference[] References =
        AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
            .Select(a => (MetadataReference)TestMetadataCache.FromFile(a.Location))
            .ToArray();

    private const string Source = """
        using System.Collections.Generic;
        class Foo {}
        class Bar {}
        class C
        {
            void M_ListFoo(List<Foo> a) {}
            void M_ListBar(List<Bar> b) {}
            void M_PlainInt(int x) {}
            void M_Dict(Dictionary<string, int> d) {}
        }
        """;

    private static ITypeSymbol ParameterType(string methodName)
    {
        var tree = CSharpSyntaxTree.ParseText(Source);
        var compilation = GeneratorCompileHarness.Compiles(
            CSharpCompilation.Create("BodyTypeNameTest", [tree], References,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)));
        var model = compilation.GetSemanticModel(tree);
        var method = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.Text == methodName);
        var param = method.ParameterList.Parameters.Single();
        return ((IParameterSymbol)model.GetDeclaredSymbol(param)!).Type;
    }

    [Fact]
    public void Two_different_ListT_body_params_get_different_names_no_collision()
    {
        var fooName = ApiGenerator.BodyTypeName(ParameterType("M_ListFoo"));
        var barName = ApiGenerator.BodyTypeName(ParameterType("M_ListBar"));

        Assert.Equal("ListFoo", fooName);
        Assert.Equal("ListBar", barName);
        Assert.NotEqual(fooName, barName);
    }

    [Fact]
    public void Non_generic_type_falls_back_to_bare_name()
    {
        Assert.Equal("Int32", ApiGenerator.BodyTypeName(ParameterType("M_PlainInt")));
    }

    [Fact]
    public void Generic_type_other_than_ListT_is_named_by_its_arguments()
    {
        Assert.Equal("DictionaryStringInt32", ApiGenerator.BodyTypeName(ParameterType("M_Dict")));
    }
}
