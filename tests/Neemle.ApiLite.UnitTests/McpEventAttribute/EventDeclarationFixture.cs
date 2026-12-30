using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

// Compiles [McpEvent] declarations beside an [McpToolHost], through the real generators against the real runtime.
internal static class EventDeclarationFixture
{
    internal const string Head = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Ev;

        [McpToolHost]
        public partial class EvHost : McpHost;

        """;

    internal static GeneratorCompileHarness.Outcome Run(
        string declarations, params IIncrementalGenerator[] generators) =>
        Run(declarations, null, generators);

    internal static GeneratorCompileHarness.Outcome Run(
        string declarations, GeneratorCompileHarness.Uncompilable? doesNotCompile,
        params IIncrementalGenerator[] generators)
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            [Path.Combine(AppContext.BaseDirectory, "Neemle.ApiLite.Runtime.dll")]);
        return GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "EventDecl", Head + declarations, references, doesNotCompile: doesNotCompile),
            generators.Length == 0 ? [new RegistrationGenerator()] : generators);
    }

    // Compiled, loaded and registered as a host of the running process, as a referenced assembly's host is. The build
    // reports named in tolerated must be there and are passed over, as suppressed ones would be: the start still has to
    // refuse. Any other build error fails the load.
    internal static ApiLiteMcpHostRegistration Load(string declarations, params string[] tolerated)
    {
        var run = Run(declarations);
        var errors = run.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Id).ToList();
        Assert.DoesNotContain(errors, id => !tolerated.Contains(id));
        Assert.All(tolerated, id => Assert.Contains(id, errors));
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        return RegistryAlone.Run((_, hosts) =>
        {
            RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
            return Assert.Single(hosts, h => h.Assembly == assembly.GetName().Name);
        });
    }

    // The arguments of each declared event type in the generated host, without white space.
    internal static List<string[]> Declared(GeneratorCompileHarness.Outcome run)
    {
        var tree = CSharpSyntaxTree.ParseText(run.Text(RegistrationGenerator.McpHint));
        return
        [
            .. tree.GetRoot().DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                .Where(x => x.Type.ToString().EndsWith("McpEventType", StringComparison.Ordinal))
                .Select(x => x.ArgumentList!.Arguments.Select(a => Value(a.Expression)).ToArray()),
        ];
    }

    private static string Value(ExpressionSyntax expression) =>
        expression is LiteralExpressionSyntax { Token.Value: string text }
            ? text
            : GeneratorCompileHarness.Unspaced(expression.ToString());

    internal static ServiceProvider Services(
        bool events = true, IAuthorizer? authorizer = null, Action<IServiceCollection>? services = null)
    {
        var collection = new ServiceCollection().AddLogging().AddApiLite(options =>
        {
            options.Mcp.Events = events;
            options.Mcp.EventDelivery = McpEventDelivery.Poll | McpEventDelivery.Push;
        });
        if (authorizer is not null) collection.AddSingleton(authorizer);
        services?.Invoke(collection);
        return collection.BuildServiceProvider();
    }

    internal static void Seed(IServiceProvider services, ApiLiteMcpHostRegistration host)
    {
        services.GetRequiredService<McpBaseCatalogue>().Bind(host);
        McpEventSeed.Register(services, host, services.GetRequiredService<ApiLiteOptions>());
    }

    internal static McpEventTypeSnapshot Registered(IServiceProvider services) =>
        services.GetRequiredService<IMcpEventTypeRegistry>().Snapshot();

    internal static Task<(int Status, string Body)> ListAsync(IServiceProvider services, string? user) =>
        McpDispatch.CallAsync(
            new DefaultHttpContext { RequestServices = services }, PollWire.Request("events/list", null), user);

    internal sealed class Holds(string holder, string permission) : IAuthorizer
    {
        public Task<bool> HasPermissionAsync(string userId, string asked) =>
            Task.FromResult(userId == holder && asked == permission);
    }
}
