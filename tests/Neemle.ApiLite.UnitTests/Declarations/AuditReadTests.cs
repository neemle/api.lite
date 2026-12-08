using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuditReadTests
{
    private const string Types = """
        public class BaseSink
        {
            public Task Inherited(Guid actor, string entityType, Guid entityId, string attempted) => Task.CompletedTask;
        }

        public interface ISink
        {
            Task Record(Guid actor, string entityType, Guid entityId, string attempted);
        }

        public sealed class Sink : BaseSink
        {
            public Task Good(Guid actor, string entityType, Guid entityId, string attempted) => Task.CompletedTask;
            public Task WithOrg(Guid actor, string entityType, Guid entityId, string attempted, Guid orgId) =>
                Task.CompletedTask;
            public Task Reordered(string attempted, Guid orgId, Guid entityId, string entityType, Guid actor) =>
                Task.CompletedTask;
            public Task Unknown(Guid actor, string entityType, Guid entityId, string attempted, int extra) =>
                Task.CompletedTask;
            public Task Short(Guid actor, string entityType) => Task.CompletedTask;
            public Task WrongType(string actor, string entityType, Guid entityId, string attempted) =>
                Task.CompletedTask;
            public Task ByRef(Guid actor, string entityType, Guid entityId, ref string attempted) =>
                Task.CompletedTask;
            public Task WrongModel(Guid actor, string entityType, Guid entityId, string attempted, string orgId) =>
                Task.CompletedTask;
            public Task Overloaded(Guid actor, string entityType) => Task.CompletedTask;
            public Task Overloaded(Guid actor, string entityType, Guid entityId, string attempted) =>
                Task.CompletedTask;
            public Task AllBad(int a) => Task.CompletedTask;
            public Task AllBad(string b) => Task.CompletedTask;
            public static Task Static(Guid actor, string entityType, Guid entityId, string attempted) =>
                Task.CompletedTask;
            public void Void(Guid actor, string entityType, Guid entityId, string attempted) { }
            public Task Generic<T>(Guid actor, string entityType, Guid entityId, string attempted) =>
                Task.CompletedTask;
            private Task Hidden(Guid actor, string entityType, Guid entityId, string attempted) => Task.CompletedTask;
            public Task<bool> WrongReturn(Guid actor, string entityType, Guid entityId, string attempted) =>
                Task.FromResult(true);
        }
        """;

    private const string Orgs = "[assembly: ApiLiteModel(\"orgId\", typeof(Guid), typeof(HostAccess))]\n";

    private static ModelDeclarations Read(string models, string service, string method) =>
        DeclarationFixture.Read(
            models + "[assembly: ApiLiteDenialAudit(typeof(" + service + "), \"" + method + "\")]\n",
            DeclarationFixture.Host + "\n" + Types);

    private static string Message(string method, string service, string issue) =>
        "APILITE060 The denial-audit method '" + method + "' of '" + service + "' " + issue
        + "; the declaration is dropped, so no denied request is audited";

    [Fact(DisplayName = "the four fixed parameters bind by name in the order the method declares them")]
    public void The_fixed_parameters_bind_by_name()
    {
        var declared = Read(Orgs, "Sink", "Reordered");

        Assert.Empty(declared.Problems);
        Assert.Equal("global::Sink", declared.Audit!.Service);
        Assert.Equal("Reordered", declared.Audit.Method);
        Assert.Equal(
            [new AuditParameter("attempted", AuditParameterKind.Attempted, null),
                new AuditParameter("orgId", AuditParameterKind.Model, "orgId"),
                new AuditParameter("entityId", AuditParameterKind.EntityId, null),
                new AuditParameter("entityType", AuditParameterKind.EntityType, null),
                new AuditParameter("actor", AuditParameterKind.Actor, null)],
            declared.Audit.Parameters);
    }

    [Fact(DisplayName = "a model token binds to a parameter of the model's id type, and is optional")]
    public void A_model_token_binds_to_its_id_type()
    {
        var with = Read(Orgs, "Sink", "WithOrg");
        var without = Read(Orgs, "Sink", "Good");

        Assert.Empty(with.Problems);
        Assert.Equal(new AuditParameter("orgId", AuditParameterKind.Model, "orgId"), with.Audit!.Parameters[4]);
        Assert.Empty(without.Problems);
        Assert.Equal(4, without.Audit!.Parameters.Count);
    }

    [Theory(DisplayName = "a method of an interface or a base class binds like any other")]
    [InlineData("ISink", "Record")]
    [InlineData("Sink", "Inherited")]
    public void A_method_of_an_interface_or_a_base_class_binds(string service, string method)
    {
        var declared = Read("", service, method);

        Assert.Empty(declared.Problems);
        Assert.Equal(4, declared.Audit!.Parameters.Count);
    }

    [Fact(DisplayName = "a parameter that is no fixed name and no model token is reported with the names allowed")]
    public void An_unknown_parameter_is_reported()
    {
        var declared = Read(Orgs, "Sink", "Unknown");

        Assert.Null(declared.Audit);
        Assert.Equal(
            [Message("Unknown", "Sink", "has the parameter 'extra', which is none of actor, entityType, entityId, "
                + "attempted or a model token (orgId)")],
            DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "a missing fixed parameter is reported once for each, in the fixed order")]
    public void A_missing_parameter_is_reported()
    {
        var declared = Read("", "Sink", "Short");

        Assert.Null(declared.Audit);
        Assert.Equal(
            [Message("Short", "Sink", "lacks the required parameter 'entityId'"),
                Message("Short", "Sink", "lacks the required parameter 'attempted'")],
            DeclarationFixture.Messages(declared));
    }

    [Theory(DisplayName = "a parameter of the wrong type, or passed by reference, is reported")]
    [InlineData("WrongType", "actor", "string", "Guid")]
    [InlineData("ByRef", "attempted", "string", "string")]
    [InlineData("WrongModel", "orgId", "string", "Guid")]
    public void A_parameter_of_the_wrong_type_is_reported(string method, string name, string actual, string expected)
    {
        var declared = Read(Orgs, "Sink", method);

        Assert.Null(declared.Audit);
        Assert.Equal(
            [Message(method, "Sink", "has the parameter '" + name + "' of type '" + actual + "' where a by-value '"
                + expected + "' is required")],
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
        var declared = Read("", "Sink", method);

        Assert.Null(declared.Audit);
        Assert.Equal([Message(method, "Sink", issue)], DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "of several overloads the one that binds is used; when none binds the first one is reported")]
    public void The_overload_that_binds_is_used()
    {
        var good = Read("", "Sink", "Overloaded");
        var bad = Read("", "Sink", "AllBad");

        Assert.Empty(good.Problems);
        Assert.Equal("Overloaded", good.Audit!.Method);
        Assert.Equal(4, good.Audit.Parameters.Count);
        Assert.Null(bad.Audit);
        Assert.Equal(
            [Message("AllBad", "Sink", "has the parameter 'a', which is none of actor, entityType, entityId, "
                + "attempted or a model token ()"),
                Message("AllBad", "Sink", "lacks the required parameter 'actor'"),
                Message("AllBad", "Sink", "lacks the required parameter 'entityType'"),
                Message("AllBad", "Sink", "lacks the required parameter 'entityId'"),
                Message("AllBad", "Sink", "lacks the required parameter 'attempted'")],
            DeclarationFixture.Messages(bad));
    }

    [Fact(DisplayName = "an audit declaration with no method name is reported as naming a method the service lacks")]
    public void An_audit_declaration_without_a_method_name_is_reported()
    {
        var declared = DeclarationFixture.Read(
            "[assembly: ApiLiteDenialAudit(typeof(Sink), null)]\n", DeclarationFixture.Host + "\n" + Types);

        Assert.Null(declared.Audit);
        Assert.Equal(
            [Message("", "Sink", "is not declared on the service")],
            DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "an audit declaration whose service does not resolve is ignored")]
    public void An_audit_declaration_with_an_unresolved_service_is_ignored()
    {
        var declared = Read("", "Missing", "Good");

        Assert.Null(declared.Audit);
        Assert.Empty(declared.Problems);
    }
}
