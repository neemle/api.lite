using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class AuthOpenApiRuntime
{
    internal const string Usings = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Text.Json.Serialization;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        """;

    private static readonly BuildProperties SystemTextJson = new(new Dictionary<string, string>
    {
        ["build_property.ApiLiteJson"] = "stj",
    });

    internal static GeneratorCompileHarness.Outcome Generate(
        string source, bool stj = false, string declarations = "", BuildProperties? properties = null,
        params MetadataReference[] references)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Runtime_" + Guid.NewGuid().ToString("N"),
            [GeneratorCompileHarness.Parse(Usings + source), GeneratorCompileHarness.Parse(Usings + declarations)],
            [.. GeneratorCompileHarness.PlatformReferences(), .. references], nullable: false);
        IIncrementalGenerator[] generators = stj
            ? [new ApiGenerator(), new OpenApiGenerator(), new ValidationGenerator(),
                AuthOpenApiStjTests.ContextGenerator()]
            : [new ApiGenerator(), new OpenApiGenerator(), new JsonCodecGenerator(), new ValidationGenerator()];
        var settings = properties ?? (stj ? SystemTextJson : BuildProperties.None);
        return GeneratorCompileHarness.Run(compilation, settings, generators);
    }

    internal static Assembly Build(
        string source, bool stj = false, string declarations = "", BuildProperties? properties = null)
    {
        var assembly = GeneratorCompileHarness.EmitAndLoad(Generate(source, stj, declarations, properties));
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    }

    internal sealed record CallOptions(
        IReadOnlyDictionary<string, string>? RouteValues = null, string? User = null,
        Action<IServiceCollection>? Configure = null);

    internal static async Task<(int Status, string Text)> Call(
        Assembly assembly, string route, string method = "GET", string? body = null, CallOptions? options = null)
    {
        var collection = EndpointRuntimeHarness.BaseServices(options?.User);
        options?.Configure?.Invoke(collection);
        var services = collection.BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.Endpoints(assembly, services)
            .Single(e => e.RoutePattern.RawText == route);
        var answer = await EndpointRuntimeHarness.InvokeAsync(
            endpoint, services, options?.RouteValues ?? new Dictionary<string, string>(), context =>
            {
                context.Request.Method = method;
                if (body is null) return;
                context.Request.ContentType = "application/json";
                context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
            });
        return (answer.StatusCode, answer.Text);
    }

    internal static MetadataReference Library(string source)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ShopLib", Usings + source, GeneratorCompileHarness.PlatformReferences(),
            nullable: false, uniqueName: false);
        using var stream = new MemoryStream();
        Assert.True(compilation.Emit(stream).Success);
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

    internal static string Errors(GeneratorCompileHarness.Outcome run) => string.Join(
        " | ", run.Diagnostics.Concat(run.Output.GetDiagnostics()).Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.Id + ": " + d.GetMessage()));
}
