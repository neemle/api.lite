using System.Reflection;
using System.Text.RegularExpressions;
using Neemle.ApiLite.Declarations;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class DeclarationAttributeSurfaceTests
{
    private const string Namespace = "Neemle.ApiLite.Declarations";

    private const BindingFlags Everything =
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic
        | BindingFlags.DeclaredOnly;

    private static Type[] Declared() =>
        [.. typeof(ApiLiteModelAttribute).Assembly.GetTypes().Where(t => t.Namespace == Namespace)
            .OrderBy(t => t.Name, StringComparer.Ordinal)];

    [Fact(DisplayName = "the declaration namespace of the runtime holds exactly the five attributes")]
    public void The_namespace_holds_exactly_the_five_attributes()
    {
        Assert.Equal(
            ["ApiLiteDenialAuditAttribute", "ApiLiteFactsAttribute", "ApiLiteGateAttribute", "ApiLiteModelAttribute",
                "ApiLiteWriteAuditAttribute"],
            Declared().Select(t => t.Name));
    }

    [Fact(DisplayName = "each declaration attribute is inert: constructors and properties only, no state, no reader")]
    public void Each_attribute_is_inert()
    {
        foreach (var type in Declared())
        {
            Assert.True(type.IsSealed, type.Name);
            Assert.True(type.IsPublic, type.Name);
            Assert.Empty(type.GetNestedTypes(Everything));
            Assert.Empty(type.GetEvents(Everything));
            Assert.All(type.GetMethods(Everything), m => Assert.True(m.IsSpecialName, type.Name + "." + m.Name));
            Assert.All(type.GetFields(Everything), f => Assert.False(f.IsStatic, type.Name + "." + f.Name));
            Assert.All(type.GetConstructors(Everything), c => Assert.True(c.IsPublic && !c.IsStatic, type.Name));
        }
    }

    [Fact(DisplayName = "each declaration attribute targets the assembly, the model and the gate may repeat")]
    public void Each_attribute_targets_the_assembly()
    {
        var usages = Declared().ToDictionary(
            t => t.Name, t => t.GetCustomAttribute<AttributeUsageAttribute>()!);

        Assert.All(usages.Values, u => Assert.Equal(AttributeTargets.Assembly, u.ValidOn));
        Assert.True(usages["ApiLiteModelAttribute"].AllowMultiple);
        Assert.True(usages["ApiLiteGateAttribute"].AllowMultiple);
        Assert.False(usages["ApiLiteFactsAttribute"].AllowMultiple);
        Assert.False(usages["ApiLiteDenialAuditAttribute"].AllowMultiple);
        Assert.False(usages["ApiLiteWriteAuditAttribute"].AllowMultiple);
    }

    [Fact(DisplayName = "the declaration attributes hand back what they were declared with")]
    public void The_attributes_hand_back_what_they_were_declared_with()
    {
        var model = new ApiLiteModelAttribute("orgId", typeof(Guid), typeof(string))
        {
            Reach = "r", Parent = "p", ParentOf = "po", Permission = "pe", Resolve = "re",
        };
        var plain = new ApiLiteModelAttribute("jobId", typeof(int), typeof(object));
        var gate = new ApiLiteGateAttribute(typeof(ObsoleteAttribute)) { Model = "orgId", Method = "m" };
        var facts = new ApiLiteFactsAttribute(typeof(Uri));
        var audit = new ApiLiteDenialAuditAttribute(typeof(Version), "Record");
        var write = new ApiLiteWriteAuditAttribute(typeof(Version), "Record");

        Assert.Equal(("orgId", typeof(Guid), typeof(string)), (model.Token, model.Id, model.Service));
        Assert.Equal(
            ("r", "p", "po", "pe", "re"),
            (model.Reach, model.Parent, model.ParentOf, model.Permission, model.Resolve));
        Assert.Equal(("jobId", typeof(int), typeof(object)), (plain.Token, plain.Id, plain.Service));
        Assert.Equal(
            (null, null, null, null, null),
            (plain.Reach, plain.Parent, plain.ParentOf, plain.Permission, plain.Resolve));
        Assert.Equal((typeof(ObsoleteAttribute), "orgId", "m"), (gate.HostAttribute, gate.Model, gate.Method));
        Assert.Equal(typeof(Uri), facts.Facts);
        Assert.Equal((typeof(Version), "Record"), (audit.Service, audit.Method));
        Assert.Equal((typeof(Version), "Record"), (write.Service, write.Method));
    }

    [Fact(DisplayName = "no new file or release row of the declaration channel names a forbidden word")]
    public void No_new_text_names_a_forbidden_word()
    {
        var banned = new[] { "ten" + "ant", "work" + "space" };
        var folders = new[]
        {
            Path.Combine(LibraryTree.Root, "src", "Neemle.ApiLite.Runtime", "Declarations"),
            Path.Combine(LibraryTree.Root, "src", "Neemle.ApiLite.Generator", "Declarations"),
            Path.Combine(LibraryTree.Root, "tests", "Neemle.ApiLite.UnitTests", "Declarations"),
        };
        var files = folders.SelectMany(f => Directory.GetFiles(f, "*.cs")).ToList();
        var texts = files.Select(File.ReadAllText).Concat(Rows()).ToList();

        Assert.True(files.Count >= 30, "the folders hold " + files.Count + " files");
        Assert.All(texts, t => Assert.DoesNotContain(
            banned, b => t.Contains(b, StringComparison.OrdinalIgnoreCase)));
    }

    private static IEnumerable<string> Rows() =>
        File.ReadAllLines(LibraryTree.Path("src", "Neemle.ApiLite.Generator", "AnalyzerReleases.Unshipped.md"))
            .Where(l => Regex.IsMatch(l, "^APILITE0(5[4-9]|6[01]) "));
}
