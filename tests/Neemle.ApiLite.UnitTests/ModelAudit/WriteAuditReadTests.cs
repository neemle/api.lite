using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-190 AC1/AC2 at the reader: the method of [assembly: ApiLiteWriteAudit] binds by parameter NAME, and every way it
// can fail is APILITE061 with the sentence of that failure, one row each.
[Trait("Layer", "Unit")]
public sealed class WriteAuditReadTests
{
    private const string Types = """
        public class BaseWriteSink
        {
            public Task Inherited(Guid actor, string entityType, Guid entityId, string action) => Task.CompletedTask;
        }

        public interface IWriteSink
        {
            Task Record(Guid actor, string entityType, Guid entityId, string action);
        }

        public sealed class WriteSink : BaseWriteSink
        {
            public Task Good(Guid actor, string entityType, Guid entityId, string action) => Task.CompletedTask;
            public Task WithOrg(Guid actor, string entityType, Guid entityId, string action, Guid orgId) =>
                Task.CompletedTask;
            public Task Reordered(string action, Guid orgId, Guid entityId, string entityType, Guid actor) =>
                Task.CompletedTask;
            public Task Unknown(Guid actor, string entityType, Guid entityId, string action, int extra) =>
                Task.CompletedTask;
            public Task Attempted(Guid actor, string entityType, Guid entityId, string action, string attempted) =>
                Task.CompletedTask;
            public Task Short(Guid actor, string entityType) => Task.CompletedTask;
            public Task WrongType(string actor, string entityType, Guid entityId, string action) =>
                Task.CompletedTask;
            public Task ByRef(Guid actor, string entityType, Guid entityId, ref string action) =>
                Task.CompletedTask;
            public Task WrongModel(Guid actor, string entityType, Guid entityId, string action, string orgId) =>
                Task.CompletedTask;
            public Task Overloaded(Guid actor, string entityType) => Task.CompletedTask;
            public Task Overloaded(Guid actor, string entityType, Guid entityId, string action) =>
                Task.CompletedTask;
            public Task AllBad(int a) => Task.CompletedTask;
            public Task AllBad(string b) => Task.CompletedTask;
            public static Task Static(Guid actor, string entityType, Guid entityId, string action) =>
                Task.CompletedTask;
            public void Void(Guid actor, string entityType, Guid entityId, string action) { }
            public Task Generic<T>(Guid actor, string entityType, Guid entityId, string action) =>
                Task.CompletedTask;
            private Task Hidden(Guid actor, string entityType, Guid entityId, string action) => Task.CompletedTask;
            public Task<bool> WrongReturn(Guid actor, string entityType, Guid entityId, string action) =>
                Task.FromResult(true);
        }
        """;

    private const string Orgs = "[assembly: ApiLiteModel(\"orgId\", typeof(Guid), typeof(HostAccess))]\n";

    private static string Declare(string service, string method) =>
        "[assembly: ApiLiteWriteAudit(typeof(" + service + "), \"" + method + "\")]\n";

    private static ModelDeclarations Read(string models, string service, string method) =>
        DeclarationFixture.Read(models + Declare(service, method), DeclarationFixture.Host + "\n" + Types);

    private static string Message(string method, string service, string issue) =>
        "APILITE061 The write-audit method '" + method + "' of '" + service + "' " + issue
        + "; the declaration is dropped, so no write is audited";

    [Fact(DisplayName = "the four fixed parameters bind by name in the order the method declares them")]
    public void The_fixed_parameters_bind_by_name()
    {
        var declared = Read(Orgs, "WriteSink", "Reordered");

        Assert.Empty(declared.Problems);
        Assert.Equal("global::WriteSink", declared.WriteAudit!.Service);
        Assert.Equal("Reordered", declared.WriteAudit.Method);
        Assert.Equal(
            [new WriteAuditParameter("action", WriteAuditParameterKind.Action, null),
                new WriteAuditParameter("orgId", WriteAuditParameterKind.Model, "orgId"),
                new WriteAuditParameter("entityId", WriteAuditParameterKind.EntityId, null),
                new WriteAuditParameter("entityType", WriteAuditParameterKind.EntityType, null),
                new WriteAuditParameter("actor", WriteAuditParameterKind.Actor, null)],
            declared.WriteAudit.Parameters);
    }

    [Fact(DisplayName = "the denial declaration is not read as the write one: the two are independent")]
    public void The_two_audit_declarations_are_independent()
    {
        var declared = DeclarationFixture.Read(
            Orgs + Declare("WriteSink", "Good")
            + "[assembly: ApiLiteDenialAudit(typeof(DenialSink), nameof(DenialSink.Record))]\n",
            DeclarationFixture.Host + "\n" + Types);

        Assert.Empty(declared.Problems);
        Assert.Equal("Good", declared.WriteAudit!.Method);
        Assert.Equal("Record", declared.Audit!.Method);
        Assert.Equal(4, declared.WriteAudit.Parameters.Count);
    }

    [Fact(DisplayName = "a model token binds to a parameter of the model's id type, and is optional")]
    public void A_model_token_binds_to_its_id_type()
    {
        var with = Read(Orgs, "WriteSink", "WithOrg");
        var without = Read(Orgs, "WriteSink", "Good");

        Assert.Empty(with.Problems);
        Assert.Equal(
            new WriteAuditParameter("orgId", WriteAuditParameterKind.Model, "orgId"), with.WriteAudit!.Parameters[4]);
        Assert.Empty(without.Problems);
        Assert.Equal(4, without.WriteAudit!.Parameters.Count);
    }

    [Theory(DisplayName = "a method of an interface or a base class binds like any other")]
    [InlineData("IWriteSink", "Record")]
    [InlineData("WriteSink", "Inherited")]
    public void A_method_of_an_interface_or_a_base_class_binds(string service, string method)
    {
        var declared = Read("", service, method);

        Assert.Empty(declared.Problems);
        Assert.Equal(4, declared.WriteAudit!.Parameters.Count);
    }

    [Fact(DisplayName = "a parameter that is no fixed name and no model token is reported with the names allowed")]
    public void An_unknown_parameter_is_reported()
    {
        var declared = Read(Orgs, "WriteSink", "Unknown");

        Assert.Null(declared.WriteAudit);
        Assert.Equal(
            [Message("Unknown", "WriteSink", "has the parameter 'extra', which is none of actor, entityType, "
                + "entityId, action or a model token (orgId)")],
            DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "the denial row's attempted is no write-audit parameter")]
    public void The_denial_name_attempted_is_unknown_here()
    {
        var declared = Read("", "WriteSink", "Attempted");

        Assert.Null(declared.WriteAudit);
        Assert.Equal(
            [Message("Attempted", "WriteSink", "has the parameter 'attempted', which is none of actor, entityType, "
                + "entityId, action or a model token ()")],
            DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "a missing fixed parameter is reported once for each, in the fixed order")]
    public void A_missing_parameter_is_reported()
    {
        var declared = Read("", "WriteSink", "Short");

        Assert.Null(declared.WriteAudit);
        Assert.Equal(
            [Message("Short", "WriteSink", "lacks the required parameter 'entityId'"),
                Message("Short", "WriteSink", "lacks the required parameter 'action'")],
            DeclarationFixture.Messages(declared));
    }

    [Theory(DisplayName = "a parameter of the wrong type, or passed by reference, is reported")]
    [InlineData("WrongType", "actor", "string", "Guid")]
    [InlineData("ByRef", "action", "string", "string")]
    [InlineData("WrongModel", "orgId", "string", "Guid")]
    public void A_parameter_of_the_wrong_type_is_reported(string method, string name, string actual, string expected)
    {
        var declared = Read(Orgs, "WriteSink", method);

        Assert.Null(declared.WriteAudit);
        Assert.Equal(
            [Message(method, "WriteSink", "has the parameter '" + name + "' of type '" + actual
                + "' where a by-value '" + expected + "' is required")],
            DeclarationFixture.Messages(declared));
    }

    [Theory(DisplayName = "a method the service lacks, or that no one can call, is reported")]
    [InlineData("Nope", "is not declared on the service")]
    [InlineData("", "is not declared on the service")]
    [InlineData("Static", "is not an accessible instance method that returns Task")]
    [InlineData("Void", "is not an accessible instance method that returns Task")]
    [InlineData("Generic", "is not an accessible instance method that returns Task")]
    [InlineData("Hidden", "is not an accessible instance method that returns Task")]
    [InlineData("WrongReturn", "is not an accessible instance method that returns Task")]
    public void A_method_that_cannot_be_called_is_reported(string method, string issue)
    {
        var declared = Read("", "WriteSink", method);

        Assert.Null(declared.WriteAudit);
        Assert.Equal([Message(method, "WriteSink", issue)], DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "of several overloads the one that binds is used; when none binds the first one is reported")]
    public void The_overload_that_binds_is_used()
    {
        var good = Read("", "WriteSink", "Overloaded");
        var bad = Read("", "WriteSink", "AllBad");

        Assert.Empty(good.Problems);
        Assert.Equal(4, good.WriteAudit!.Parameters.Count);
        Assert.Null(bad.WriteAudit);
        Assert.Equal(
            [Message("AllBad", "WriteSink", "has the parameter 'a', which is none of actor, entityType, entityId, "
                + "action or a model token ()"),
                Message("AllBad", "WriteSink", "lacks the required parameter 'actor'"),
                Message("AllBad", "WriteSink", "lacks the required parameter 'entityType'"),
                Message("AllBad", "WriteSink", "lacks the required parameter 'entityId'"),
                Message("AllBad", "WriteSink", "lacks the required parameter 'action'")],
            DeclarationFixture.Messages(bad));
    }

    [Fact(DisplayName = "a declaration with no method name is reported as naming a method the service lacks")]
    public void A_declaration_without_a_method_name_is_reported()
    {
        var declared = DeclarationFixture.Read(
            "[assembly: ApiLiteWriteAudit(typeof(WriteSink), null)]\n", DeclarationFixture.Host + "\n" + Types);

        Assert.Null(declared.WriteAudit);
        Assert.Equal(
            [Message("", "WriteSink", "is not declared on the service")],
            DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "a declaration whose service does not resolve is ignored")]
    public void A_declaration_with_an_unresolved_service_is_ignored()
    {
        var declared = Read("", "Missing", "Good");

        Assert.Null(declared.WriteAudit);
        Assert.Empty(declared.Problems);
    }

    [Fact(DisplayName = "a second declaration is a compiler error (CS0579), the attribute allows one")]
    public void A_second_declaration_is_refused_by_the_compiler()
    {
        var compilation = DeclarationFixture.Compile(
            Declare("WriteSink", "Good") + Declare("WriteSink", "Inherited"), DeclarationFixture.Host + "\n" + Types,
            new GeneratorCompileHarness.Uncompilable(
                "the row declares the attribute twice", "CS0579 Duplicate 'ApiLiteWriteAudit' attribute"));

        var error = Assert.Single(compilation.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal("CS0579", error.Id);
    }

    [Fact(DisplayName = "a host declaring only the write audit is no longer the empty declaration set")]
    public void Declaring_the_write_audit_alone_is_a_declaration()
    {
        var declared = Read("", "WriteSink", "Good");

        Assert.NotEqual(ModelDeclarations.Empty, declared);
    }
}
