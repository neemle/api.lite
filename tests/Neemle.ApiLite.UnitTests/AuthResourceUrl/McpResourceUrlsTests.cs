using System.Reflection;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpResourceUrlsTests
{
    private static readonly Type[] RequestTypes = [typeof(HttpContext), typeof(HttpRequest), typeof(HostString)];

    [Theory(DisplayName = "[SEC][UC-032] [APIL-158 AC1] resource, well-known path and resource_metadata URL "
        + "are the RFC 9728 3.1 forms")]
    [InlineData("https://API.Example:443", "/mcp", "https://api.example/mcp",
        "/.well-known/oauth-protected-resource/mcp", "https://api.example/.well-known/oauth-protected-resource/mcp")]
    [InlineData("https://api.example:8443/", "/mcp", "https://api.example:8443/mcp",
        "/.well-known/oauth-protected-resource/mcp",
        "https://api.example:8443/.well-known/oauth-protected-resource/mcp")]
    [InlineData("https://api.example", "/tools/mcp", "https://api.example/tools/mcp",
        "/.well-known/oauth-protected-resource/tools/mcp",
        "https://api.example/.well-known/oauth-protected-resource/tools/mcp")]
    [InlineData("https://api.example/", "/", "https://api.example",
        "/.well-known/oauth-protected-resource", "https://api.example/.well-known/oauth-protected-resource")]
    [InlineData("https://api.example//", "/mcp/", "https://api.example/mcp",
        "/.well-known/oauth-protected-resource/mcp", "https://api.example/.well-known/oauth-protected-resource/mcp")]
    [InlineData("HTTPS://Api.EXAMPLE", "Tools/MCP", "https://api.example/Tools/MCP",
        "/.well-known/oauth-protected-resource/Tools/MCP",
        "https://api.example/.well-known/oauth-protected-resource/Tools/MCP")]
    [InlineData("HTTP://LocalHost:80", "/mcp", "http://localhost/mcp",
        "/.well-known/oauth-protected-resource/mcp", "http://localhost/.well-known/oauth-protected-resource/mcp")]
    [InlineData("http://127.0.0.1:5000", "/mcp", "http://127.0.0.1:5000/mcp",
        "/.well-known/oauth-protected-resource/mcp", "http://127.0.0.1:5000/.well-known/oauth-protected-resource/mcp")]
    [InlineData("http://[::1]:5000", "/mcp", "http://[::1]:5000/mcp",
        "/.well-known/oauth-protected-resource/mcp", "http://[::1]:5000/.well-known/oauth-protected-resource/mcp")]
    [InlineData("https://api.example:80", "/mcp", "https://api.example:80/mcp",
        "/.well-known/oauth-protected-resource/mcp", "https://api.example:80/.well-known/oauth-protected-resource/mcp")]
    [InlineData("https://XN--80aikifvh.xn--j1amh", "/mcp", "https://xn--80aikifvh.xn--j1amh/mcp",
        "/.well-known/oauth-protected-resource/mcp",
        "https://xn--80aikifvh.xn--j1amh/.well-known/oauth-protected-resource/mcp")]
    [InlineData("https://api.example/prefix", "/mcp", "https://api.example/prefix/mcp",
        "/.well-known/oauth-protected-resource/prefix/mcp",
        "https://api.example/.well-known/oauth-protected-resource/prefix/mcp")]
    [InlineData("https://API.Example:443/Gate/V1/", "tools/mcp", "https://api.example/Gate/V1/tools/mcp",
        "/.well-known/oauth-protected-resource/Gate/V1/tools/mcp",
        "https://api.example/.well-known/oauth-protected-resource/Gate/V1/tools/mcp")]
    [InlineData("https://api.example/prefix", "/", "https://api.example/prefix",
        "/.well-known/oauth-protected-resource/prefix",
        "https://api.example/.well-known/oauth-protected-resource/prefix")]
    [InlineData("http://localhost:5000/prefix", "/mcp", "http://localhost:5000/prefix/mcp",
        "/.well-known/oauth-protected-resource/prefix/mcp",
        "http://localhost:5000/.well-known/oauth-protected-resource/prefix/mcp")]
    [InlineData("http://LOCALHOST", "/mcp", "http://localhost/mcp",
        "/.well-known/oauth-protected-resource/mcp",
        "http://localhost/.well-known/oauth-protected-resource/mcp")]
    [InlineData("https://api.example", "/v1.0/my-mcp_x~y", "https://api.example/v1.0/my-mcp_x~y",
        "/.well-known/oauth-protected-resource/v1.0/my-mcp_x~y",
        "https://api.example/.well-known/oauth-protected-resource/v1.0/my-mcp_x~y")]
    [InlineData("https://api.example", "/~/mcp", "https://api.example/~/mcp",
        "/.well-known/oauth-protected-resource/~/mcp",
        "https://api.example/.well-known/oauth-protected-resource/~/mcp")]
    public void Canonical_forms(string publicBaseUrl, string mcpPath, string resource, string path, string url)
    {
        var urls = McpResourceUrls.Of(new ApiLiteOptions { PublicBaseUrl = publicBaseUrl, McpPath = mcpPath });

        Assert.Equal(resource, urls.Resource);
        Assert.Equal(path, urls.MetadataPath);
        Assert.Equal(url, urls.MetadataUrl);
    }

    [Fact(DisplayName = "[SEC][UC-032] [APIL-158 AC3] no parameter or member of the function is a request, "
        + "a context or a host")]
    public void The_function_has_no_request_input()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
            | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var type = typeof(McpResourceUrls);
        var used = type.GetMethods(all)
            .SelectMany(m => m.GetParameters().Select(p => p.ParameterType).Append(m.ReturnType))
            .Concat(type.GetConstructors(all).SelectMany(c => c.GetParameters().Select(p => p.ParameterType)))
            .Concat(type.GetFields(all).Select(f => f.FieldType))
            .Concat(type.GetProperties(all).Select(p => p.PropertyType))
            .SelectMany(Flattened)
            .ToArray();

        Assert.Contains(typeof(ApiLiteOptions), used);
        Assert.DoesNotContain(used, t => RequestTypes.Any(r => r.IsAssignableFrom(t)));
        var inputs = type.GetMethods(all).Cast<MethodBase>()
            .Concat(type.GetConstructors(all))
            .Where(m => !m.IsPrivate)
            .SelectMany(m => m.GetParameters().Select(p => p.ParameterType))
            .ToArray();
        Assert.NotEmpty(inputs);
        Assert.All(inputs, t => Assert.Equal(typeof(ApiLiteOptions), t));
    }

    private static IEnumerable<Type> Flattened(Type type) =>
        type.GetGenericArguments().SelectMany(Flattened)
            .Append(type.HasElementType ? type.GetElementType()! : type);
}
