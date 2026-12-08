using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class HostMethodShapeTests
{
    private const string Types = """
        public class BaseOdd
        {
            public Task<bool> Inherited(Guid caller, Guid id) => Task.FromResult(true);
        }

        public class Odd : BaseOdd
        {
            public Task<bool> Good(Guid caller, Guid id) => Task.FromResult(true);
            public Task<bool> Overloaded(Guid caller, int id) => Task.FromResult(true);
            public Task<bool> Overloaded(Guid caller, Guid id) => Task.FromResult(true);
            public static Task<bool> Static(Guid caller, Guid id) => Task.FromResult(true);
            public Task<bool> Generic<T>(Guid caller, Guid id) => Task.FromResult(true);
            public Task<bool> TooFew(Guid caller) => Task.FromResult(true);
            private Task<bool> Hidden(Guid caller, Guid id) => Task.FromResult(true);
            public bool WrongReturn(Guid caller, Guid id) => true;
            public Task<bool> WrongType(Guid caller, string id) => Task.FromResult(true);
            public Task<bool> ByRef(Guid caller, in Guid id) => Task.FromResult(true);
            public int Property => 0;
            public Task<Guid?> ParentGood(Guid id) => Task.FromResult<Guid?>(null);
            public Task<Guid> ParentWrong(Guid id) => Task.FromResult(id);
            public Task<int?> IntParent(Guid id) => Task.FromResult<int?>(null);
            public Task<string?> StringParent(Guid id) => Task.FromResult<string?>(null);
            public Task<bool> PermissionGood(Guid caller, Guid id, string permission) => Task.FromResult(true);
            public Task<Guid?> ResolveGood(string kind, string idValue) => Task.FromResult<Guid?>(null);
            public Task<string?> StringResolve(string kind, string idValue) => Task.FromResult<string?>(null);
        }

        public interface IOddBase
        {
            Task<bool> FromBase(Guid caller, Guid id);
        }

        public interface IOdd : IOddBase
        {
            Task<bool> OwnMethod(Guid caller, Guid id);
        }
        """;

    private const string Subject = "model 'orgId'";

    private static ModelDeclarations Read(string attributes) =>
        DeclarationFixture.Read(attributes, DeclarationFixture.Host + "\n" + Types);

    private static string Reach(string service, string method) =>
        "[assembly: ApiLiteModel(\"orgId\", typeof(Guid), typeof(" + service + "), Reach = \"" + method + "\")]\n";

    private static string Message(string member, string text) =>
        "APILITE056 " + member + " of " + Subject + ": " + text + "; the declaration of " + Subject
        + " is dropped, so no gate is emitted from it";

    [Theory(DisplayName = "a Reach method of the expected shape is accepted wherever the service declares it")]
    [InlineData("Odd", "Good")]
    [InlineData("Odd", "Inherited")]
    [InlineData("Odd", "Overloaded")]
    [InlineData("IOdd", "OwnMethod")]
    [InlineData("IOdd", "FromBase")]
    public void A_method_of_the_expected_shape_is_accepted(string service, string method)
    {
        var declared = Read(Reach(service, method));

        Assert.Equal(["orgId"], DeclarationFixture.Tokens(declared));
        Assert.Empty(declared.Problems);
    }

    [Theory(DisplayName = "a Reach method of another shape is reported with its expected signature")]
    [InlineData("Static")]
    [InlineData("Generic")]
    [InlineData("TooFew")]
    [InlineData("Hidden")]
    [InlineData("WrongReturn")]
    [InlineData("WrongType")]
    [InlineData("ByRef")]
    public void A_method_of_another_shape_is_reported(string method)
    {
        var declared = Read(Reach("Odd", method));

        Assert.Empty(declared.Models);
        Assert.Equal(
            [Message("Reach", "method '" + method + "' on 'Odd' does not match; the expected signature is "
                + "'Task<bool> " + method + "(Guid caller, Guid id)'")],
            DeclarationFixture.Messages(declared));
    }

    [Theory(DisplayName = "a Reach method the service does not declare as a method is reported by name")]
    [InlineData("Nope")]
    [InlineData("Property")]
    public void A_missing_method_is_reported(string method)
    {
        var declared = Read(Reach("Odd", method));

        Assert.Empty(declared.Models);
        Assert.Equal(
            [Message("Reach", "method '" + method + "' is not declared on 'Odd'; the expected signature is "
                + "'Task<bool> " + method + "(Guid caller, Guid id)'")],
            DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "a member that names an empty method is reported as naming no method")]
    public void An_empty_method_name_is_reported()
    {
        var declared = Read(Reach("Odd", ""));

        Assert.Equal(
            [Message("Reach", "no method is named; the expected signature is "
                + "'Task<bool> <method>(Guid caller, Guid id)'")],
            DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "two wrong members of one model are two reports in member order, and its child is dropped")]
    public void Two_wrong_members_are_two_reports()
    {
        var declared = Read(
            "[assembly: ApiLiteModel(\"orgId\", typeof(Guid), typeof(Odd), Reach = \"Static\", Resolve = \"Nope\")]\n"
            + "[assembly: ApiLiteModel(\"projectId\", typeof(Guid), typeof(Odd), Parent = \"orgId\", "
            + "ParentOf = \"ParentGood\")]\n");

        Assert.Empty(declared.Models);
        Assert.Equal(
            [Message("Reach", "method 'Static' on 'Odd' does not match; the expected signature is "
                + "'Task<bool> Static(Guid caller, Guid id)'"),
                Message("Resolve", "method 'Nope' is not declared on 'Odd'; the expected signature is "
                    + "'Task<Guid?> Nope(string kind, string idValue)'")],
            DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "ParentOf, Permission and Resolve of the expected shape are accepted")]
    public void The_other_members_of_the_expected_shape_are_accepted()
    {
        var declared = Read(
            "[assembly: ApiLiteModel(\"orgId\", typeof(Guid), typeof(Odd), Permission = \"PermissionGood\", "
            + "Resolve = \"ResolveGood\")]\n"
            + "[assembly: ApiLiteModel(\"projectId\", typeof(Guid), typeof(Odd), Parent = \"orgId\", "
            + "ParentOf = \"ParentGood\")]\n");

        Assert.Equal(["orgId", "projectId"], DeclarationFixture.Tokens(declared));
        Assert.Empty(declared.Problems);
    }

    [Fact(DisplayName = "ParentOf must return the nullable parent id, and Permission takes three parameters")]
    public void The_other_members_of_another_shape_are_reported()
    {
        var declared = Read(
            "[assembly: ApiLiteModel(\"orgId\", typeof(Guid), typeof(Odd), Permission = \"Nope\")]\n"
            + "[assembly: ApiLiteModel(\"projectId\", typeof(Guid), typeof(Odd), Parent = \"orgId\", "
            + "ParentOf = \"ParentWrong\")]\n");

        Assert.Empty(declared.Models);
        Assert.Equal(
            [Message("Permission", "method 'Nope' is not declared on 'Odd'; the expected signature is "
                + "'Task<bool> Nope(Guid caller, Guid id, string permission)'"),
                "APILITE056 ParentOf of model 'projectId': method 'ParentWrong' on 'Odd' does not match; the "
                + "expected signature is 'Task<Guid?> ParentWrong(Guid id)'; the declaration of model 'projectId' "
                + "is dropped, so no gate is emitted from it"],
            DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "the expected shapes follow the declared id types: a reference id is not made nullable")]
    public void The_expected_shapes_follow_the_id_types()
    {
        var declared = Read(
            "[assembly: ApiLiteModel(\"orgId\", typeof(string), typeof(Odd), Resolve = \"StringResolve\")]\n"
            + "[assembly: ApiLiteModel(\"projectId\", typeof(Guid), typeof(Odd), Parent = \"orgId\", "
            + "ParentOf = \"StringParent\")]\n"
            + "[assembly: ApiLiteModel(\"jobId\", typeof(Guid), typeof(Odd), Parent = \"orgId\", "
            + "ParentOf = \"IntParent\")]\n");

        Assert.Equal(["orgId", "projectId"], DeclarationFixture.Tokens(declared));
        Assert.Equal(
            ["APILITE056 ParentOf of model 'jobId': method 'IntParent' on 'Odd' does not match; the expected "
                + "signature is 'Task<string> IntParent(Guid id)'; the declaration of model 'jobId' is dropped, so "
                + "no gate is emitted from it"],
            DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "Parent and ParentOf come together, and Permission belongs to a root model")]
    public void Parent_and_ParentOf_must_agree()
    {
        var declared = Read(
            "[assembly: ApiLiteModel(\"orgId\", typeof(Guid), typeof(Odd), ParentOf = \"ParentGood\")]\n"
            + "[assembly: ApiLiteModel(\"projectId\", typeof(Guid), typeof(Odd), Parent = \"orgId\")]\n"
            + "[assembly: ApiLiteModel(\"jobId\", typeof(Guid), typeof(Odd), Parent = \"orgId\", "
            + "ParentOf = \"ParentGood\", Permission = \"PermissionGood\")]\n");

        Assert.Empty(declared.Models);
        Assert.Equal(
            ["APILITE056 ParentOf of model 'orgId': ParentOf is declared without Parent, so it names no parent "
                + "model; the declaration of model 'orgId' is dropped, so no gate is emitted from it",
                "APILITE056 Parent of model 'projectId': Parent is declared without ParentOf, so no parent id can "
                + "be found; the declaration of model 'projectId' is dropped, so no gate is emitted from it",
                "APILITE056 Permission of model 'jobId': Permission is asked of the root model of a chain; this "
                + "model has a Parent; the declaration of model 'jobId' is dropped, so no gate is emitted from it"],
            DeclarationFixture.Messages(declared));
    }
}
