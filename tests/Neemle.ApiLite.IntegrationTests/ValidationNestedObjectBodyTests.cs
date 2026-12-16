using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class ValidationNestedObjectBodyTests
{
    private const string RestSource = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Probe;

        public sealed record Address(
            [property: Required] string? City = null, [property: MaxLength(5)] string? Zip = null);

        public sealed record Located(
            [property: Required(ErrorMessage = "{Field} is needed")] string? City = null,
            [property: MaxLength(3, ErrorMessage = "{Field} \"long\" \\ {Max}")] string? Zip = null);

        public sealed record Customer(
            [property: Required] string? Name = null,
            [property: Valid] Address? Address = null,
            [property: Valid] Optional<Address> Billing = default,
            Address? Unmarked = null,
            [property: Valid] Located? Home = null,
            [property: Valid] Located? Work = null);

        public sealed record Seen(string Result);

        [ApiController("customers")]
        public sealed class CustomersController
        {
            [Post("one")]
            public Task<Outcome<Seen>> Create(Customer body) => Task.FromResult(Outcome<Seen>.Ok(new Seen("stored")));
        }
        """;

    private static readonly BuildProperties JsonLite = new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["build_property.ApiLiteJson"] = "jsonlite",
    });

    private static readonly Lazy<Assembly> Rest = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("NestedRest", RestSource, GeneratorCompileHarness.PlatformReferences()),
            JsonLite, new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    private static async Task<EndpointRuntimeHarness.Captured> Post(string json)
    {
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(Rest.Value, "/api/v1/customers/one", sp, 2);
        return await EndpointRuntimeHarness.InvokeAsync(endpoint, sp, new Dictionary<string, string>(), ctx =>
        {
            ctx.Request.Method = "POST";
            ctx.Request.ContentType = "application/json";
            ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        });
    }

    [Theory(DisplayName = "[UC-025] a nested object that is absent, null or valid reaches the action")]
    [InlineData("""{"name":"n"}""")]
    [InlineData("""{"name":"n","address":null,"billing":null}""")]
    [InlineData("""{"name":"n","address":{"city":"c","zip":"12345"},"billing":{"city":"c"}}""")]
    [InlineData("""{"name":"n","unmarked":{"city":null,"zip":"far too long"}}""")]
    [InlineData("""{"name":"n","home":{"city":"c","zip":"abc"},"work":null}""")]
    public async Task A_valid_or_absent_nested_object_reaches_the_action(string body)
    {
        var answer = await Post(body);

        Assert.Equal(200, answer.StatusCode);
        Assert.Equal("""{"result":"stored"}""", answer.Text);
    }

    [Theory(DisplayName = "[SEC][UC-025] an invalid nested object is a 400 with the nested rule text, in member order")]
    [InlineData("""{"name":"n","address":{}}""", "City is required")]
    [InlineData("""{"name":"n","address":{"city":"c","zip":"123456"}}""", "Zip must be at most 5 characters")]
    [InlineData("""{"address":{}}""", "Name is required")]
    [InlineData("""{"name":"n","billing":{"zip":"1"}}""", "City is required")]
    [InlineData("""{"name":"n","billing":{"city":"c","zip":"123456"}}""", "Zip must be at most 5 characters")]
    [InlineData("""{"name":"n","address":{"city":"c"},"billing":{}}""", "City is required")]
    public async Task An_invalid_nested_object_is_refused(string body, string message)
    {
        var answer = await Post(body);

        Assert.Equal(400, answer.StatusCode);
        Assert.Equal("application/json", answer.ContentType);
        using var error = JsonDocument.Parse(answer.Text);
        Assert.Equal(message, error.RootElement.GetProperty("error").GetString());
    }

    [Theory(DisplayName = "[SEC][UC-025] {Field} of a nested rule names the path of the member that holds the object")]
    [InlineData("""{"name":"n","home":{}}""", "home.city is needed")]
    [InlineData("""{"name":"n","work":{}}""", "work.city is needed")]
    [InlineData("""{"name":"n","home":{"city":"c","zip":"abcd"}}""", "home.zip \"long\" \\ 3")]
    [InlineData("""{"name":"n","work":{"city":"c","zip":"abcd"}}""", "work.zip \"long\" \\ 3")]
    public async Task The_field_names_the_path(string body, string message)
    {
        var answer = await Post(body);

        Assert.Equal(400, answer.StatusCode);
        using var error = JsonDocument.Parse(answer.Text);
        Assert.Equal(message, error.RootElement.GetProperty("error").GetString());
    }
}
