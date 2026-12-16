using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.VisibilityHost;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpVisibilityThrowingTypesTests
{
    private const string Secret = "authorizer-secret-text-of-any-type";

    public static TheoryData<string> Types => new()
    {
        nameof(Exception),
        nameof(InvalidOperationException),
        nameof(OperationCanceledException),
        nameof(NullReferenceException),
        nameof(ArgumentException),
    };

    private sealed class ThrowingOf(string type) : IAuthorizer
    {
        public Task<bool> HasPermissionAsync(string userId, string permission) => throw Thrown();

        private Exception Thrown() => type switch
        {
            nameof(InvalidOperationException) => new InvalidOperationException(Secret),
            nameof(OperationCanceledException) => new OperationCanceledException(Secret),
            nameof(NullReferenceException) => new NullReferenceException(Secret),
            nameof(ArgumentException) => new ArgumentException(Secret),
            _ => new Exception(Secret),
        };
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-104 AC3] an authorizer that throws any exception type (Exception, "
                          + "InvalidOperation, OperationCanceled, NullReference, Argument) omits the permissioned "
                          + "tool, the list still answers, and no exception text or type name is on the wire")]
    [MemberData(nameof(Types))]
    public async Task Any_exception_fails_closed(string type)
    {
        var wire = await VisibilityCallers.ListAsync(Standard(), Granted, new ThrowingOf(type));

        Assert.Equal([Open, Signed], VisibilityCallers.NamesOf(wire));
        Assert.DoesNotContain(Secret, wire, StringComparison.Ordinal);
        Assert.DoesNotContain(type, wire, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-104 AC3 AC10] over HTTP an authorizer that throws any exception type "
                          + "leaves the permissioned tool out, the list answers 200, and no exception text is on "
                          + "the wire")]
    [MemberData(nameof(Types))]
    public async Task Any_exception_still_answers_over_http(string type)
    {
        await using var rig = await VisibilityRig.StartAsync(
            StandardRegistration(),
            services: services => services
                .AddSingleton<IAuthenticator, SecHeaderAuthenticator>()
                .AddSingleton<IAuthorizer>(new ThrowingOf(type)));

        var reply = await rig.ModernAsync("tools/list", Granted);

        Assert.Equal(200, reply.Status);
        Assert.Equal([Open, Signed], VisibilityCallers.NamesOf(reply.Body).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(Secret, reply.Body, StringComparison.Ordinal);
    }
}
