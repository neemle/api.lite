using System.Reflection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationReaderTests
{
    private static readonly Microsoft.CodeAnalysis.CSharp.CSharpCompilation Compiled = OperationFixture.Compile();

    private static Operation Only(string controller) =>
        Assert.Single(OperationFixture.Read(Compiled, controller));

    [Fact(DisplayName = "[APIL-217] an operation carries the name, the verb, the route as written and combined, and "
        + "the result of its action")]
    public void The_shape_of_an_action_is_read()
    {
        var write = Only("OrgsController");

        Assert.Equal(("Write", "Put"), (write.Name, write.Verb));
        Assert.Equal("notes/{noteId}", write.RawRoute);
        Assert.Equal("/api/reading/orgs/{orgId}/notes/{noteId}", write.Route);
        Assert.Equal(["orgId", "noteId"], write.Tokens);
        Assert.Equal(
            new Operation.Result(
                "System.Threading.Tasks.Task<Neemle.ApiLite.Outcome<Reading.Note>>", "Neemle.ApiLite.Outcome<T>",
                "Note", "Reading.Note", true),
            write.Returns);
        Assert.EndsWith("<Reading.Note>>", write.Returns.Type, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-217] the parameters are in the order of the action, each with its role")]
    public void The_parameters_are_read_in_order()
    {
        var sent = Only("OrgsController").Parameters;

        (string, string, ParameterRole, string?, bool)[] expected =
            [
                ("user", "System.Guid", ParameterRole.Current, "guid", false),
                ("orgId", "System.Guid", ParameterRole.Route, "guid", false),
                ("noteId", "long", ParameterRole.Route, "long", false),
                ("q", "string?", ParameterRole.Query, "string", true),
                ("tags", "System.Collections.Generic.IReadOnlyList<string>", ParameterRole.Query, "multi", false),
                ("context", "Microsoft.AspNetCore.Http.HttpContext", ParameterRole.Context, null, false),
                ("token", "System.Threading.CancellationToken", ParameterRole.Token, null, false),
                ("pat", "string?", ParameterRole.Pat, "string", true),
                ("body", "Reading.Note", ParameterRole.Body, null, false),
            ];

        Assert.Equal(expected, sent.Select(p => (p.Name, p.Type, p.Role, p.QueryType, p.Optional)));
        Assert.Equal("words", sent.Single(p => p.Doc is not null).Doc!.Description);
        Assert.Equal("q", sent.Single(p => p.Doc is not null).Name);
    }

    [Fact(DisplayName = "[APIL-217] the security record and the refusal mask of an action are read with it")]
    public void The_security_and_the_refusals_are_read()
    {
        var write = Only("OrgsController");
        var security = write.Security;

        Assert.True(security.Authorize);
        Assert.Equal(("org.write", "bearer"), (security.Permission, security.Schemes));
        Assert.Equal(["orgId"], security.ModelTokens);
        Assert.Equal("orgId", Assert.Single(security.Gates).Model);
        Assert.Equal("org", Assert.Single(security.DenialAudits).EntityType);
        Assert.False(security.SkipResourceGates);
        Assert.Equal(("no org", "no entry"), (write.Refusals!.Mask, write.Refusals.EntryMask));
        Assert.Equal(["closed", "full"], write.Refusals.PublishedRefusals);
    }

    [Fact(DisplayName = "[APIL-217] each verb attribute is an operation, a method without one is none, and an action "
        + "that is no tool has no refusal mask")]
    public void The_verbs_are_told_apart()
    {
        var open = OperationFixture.Read(Compiled, "OpenController");

        Assert.Equal([("All", "Get"), ("Make", "Post"), ("Remove", "Delete")], open.Select(o => (o.Name, o.Verb)));
        Assert.All(open, o => Assert.False(o.Security.Authorize));
        Assert.Null(open[0].Refusals);
        Assert.Null(open[0].Returns.Carrier);
        Assert.Null(open[0].Returns.OkType);
        Assert.False(open[0].Returns.OkStatus);
        Assert.Equal(("", ""), (open[2].Refusals!.Mask, open[2].Refusals!.EntryMask));
        Assert.Empty(open[2].Refusals!.PublishedRefusals);
    }

    [Fact(DisplayName = "[APIL-217] a class-level [Authorize] alone makes an operation need a caller")]
    public void The_class_level_authorize_needs_a_caller() =>
        Assert.True(Only("OwnedController").Security.Authorize, "the class-level [Authorize] was not read");

    [Fact(DisplayName = "[APIL-217] a [CurrentUser] parameter alone makes an operation need a caller")]
    public void The_current_user_needs_a_caller() =>
        Assert.True(Only("MineController").Security.Authorize, "the [CurrentUser] parameter was not read");

    [Fact(DisplayName = "[APIL-217] every route token is kept, in the order of the route, and binds its parameter")]
    public void Every_route_token_is_kept()
    {
        var both = Only("PairsController");

        Assert.Equal(["first", "second"], both.Tokens);
        Assert.All(both.Parameters, p => Assert.Equal(ParameterRole.Route, p.Role));
    }

    [Fact(DisplayName = "[APIL-217] no member of an operation, at any depth, is anything but a value: no symbol, "
        + "syntax node, location or compilation")]
    public void An_operation_holds_values_only()
    {
        var walked = new HashSet<Type>();

        var strangers = Strangers(typeof(Operation), "Operation", walked).ToArray();

        Assert.True(strangers.Length == 0, "not a value: " + string.Join("; ", strangers));
        Assert.Superset(
            new HashSet<Type>
            {
                typeof(Operation), typeof(Operation.Parameter), typeof(Operation.Result),
                typeof(Operation.RefusalMask), typeof(ActionSecurity.Security), typeof(GateUse),
                typeof(ApiParamDoc), typeof(ApiGenerator.PermissionDenialAuditDeclaration),
            },
            walked);
    }

    [Fact(DisplayName = "[APIL-217] two reads of the same source are equal, and a changed action is not")]
    public void Two_reads_of_one_source_are_equal()
    {
        var again = OperationFixture.Compile();
        var changed = OperationFixture.Compile(OperationFixture.Source.Replace(
            "\"org\", \"write\"", "\"org\", \"rewrite\"", StringComparison.Ordinal));

        foreach (var controller in OperationFixture.Controllers)
        {
            var first = OperationFixture.Read(Compiled, controller);
            var second = OperationFixture.Read(again, controller);
            Assert.NotEmpty(first);
            Assert.Equal(first, second);
            Assert.Equal(first.Select(o => o.GetHashCode()), second.Select(o => o.GetHashCode()));
        }

        Assert.NotEqual(Only("OrgsController"), Assert.Single(OperationFixture.Read(changed, "OrgsController")));
    }

    [Fact(DisplayName = "[APIL-217] an edit of one action leaves the operation of an unchanged sibling equal")]
    public void A_sibling_edit_leaves_an_operation_equal()
    {
        var edited = OperationFixture.Compile(OperationFixture.Source.Replace(
            "[Post(\"made\")]", "[Post(\"built\")]", StringComparison.Ordinal));

        var before = OperationFixture.Read(Compiled, "OpenController");
        var after = OperationFixture.Read(edited, "OpenController");

        Assert.Equal(before[0], after[0]);
        Assert.NotEqual(before[1], after[1]);
        Assert.Equal(before[2], after[2]);
    }

    private static IEnumerable<string> Strangers(Type type, string path, HashSet<Type> walked)
    {
        var held = Nullable.GetUnderlyingType(type) ?? type;
        if (held.IsPrimitive || held.IsEnum || held == typeof(string)) return [];
        if (held.IsGenericType && held.GetGenericTypeDefinition() == typeof(EquatableArray<>))
            return Strangers(held.GetGenericArguments()[0], path, walked);
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var isRecord = held.Assembly == typeof(Operation).Assembly
            && held.GetProperty("EqualityContract", all) is not null;
        if (!isRecord) return [path + " is " + held.Name];
        if (!walked.Add(held)) return [];
        return held.GetFields(all).SelectMany(f => Strangers(f.FieldType, path + "." + f.Name, walked)).ToArray();
    }
}
