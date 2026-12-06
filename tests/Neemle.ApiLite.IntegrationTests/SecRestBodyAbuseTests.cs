using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, input abuse, header abuse (Content-Type), mass assignment and parameter pollution on a REST body:
// whatever the caller sends, a refused body never reaches the action, and what reaches it is what was validated.
[Trait("Layer", "Integration")]
public sealed class SecRestBodyAbuseTests
{
    private const string Route = "/api/v1/profiles";

    private static readonly string Nul = "\\" + "u0000";

    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace SecBody;

        public sealed class Profile
        {
            [Required] [MaxLength(8)] public string? Name { get; set; }

            [Required] public string? Code { get; set; }

            [WireIgnore] public string Role { get; set; } = "user";

            public int Count { get; set; }
        }

        [ApiController("profiles")]
        public class ProfilesController
        {
            [Post("")]
            public Task<IResult> Create(Profile body) => Task.FromResult(Results.Text(
                "ran:" + body.Name + "|" + body.Code + "|" + body.Role + "|" + body.Count, "text/plain"));
        }
        """;

    private static readonly Lazy<Assembly> Loaded = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("SecBody", Source, GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
        AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    private const string Valid = """{"name":"ok","code":"c"}""";

    public static TheoryData<string?> NotJsonContentTypes => new()
    {
        "text/plain",
        "application/x-www-form-urlencoded",
        "multipart/form-data; boundary=x",
        "application/jsonp",
        "text/plain; application/json",
        "text/plain,application/json",
        "",
        null,
    };

    [Theory(DisplayName = "[SEC][UC-003] a body whose content type is not JSON (a form, text/plain, a conflicting or "
                          + "repeated value, none) is refused 400 with the constant message and never reaches the "
                          + "action, so a simple cross-site request cannot drive the action")]
    [MemberData(nameof(NotJsonContentTypes))]
    public async Task A_body_that_is_not_declared_JSON_never_reaches_the_action(string? contentType)
    {
        var response = await Post(Encoding.UTF8.GetBytes(Valid), contentType);

        Assert.Equal(400, response.Status);
        Assert.Equal("{\"error\":\"request body must be JSON\"}", response.Text);
    }

    [Theory(DisplayName = "[SEC][UC-003] JSON content types (with a charset, or an +json suffix) are admitted, so the "
                          + "refusals above are the content-type check")]
    [InlineData("application/json")]
    [InlineData("application/json; charset=utf-8")]
    [InlineData("application/vnd.api+json")]
    public async Task A_json_content_type_reaches_the_action(string contentType)
    {
        var response = await Post(Encoding.UTF8.GetBytes(Valid), contentType);

        Assert.Equal("ran:ok|c|user|0", response.Text);
    }

    public static TheoryData<string> Refused => new()
    {
        """{"name":"ok","code":""",
        """{"name":["a"],"code":"c"}""",
        """{"name":"ok","code":"c","count":3000000000}""",
        """{"name":"ok","code":"c","count":1.5}""",
        """{"name":"ok","code":"c",}""",
        """{"name":"ok","code":"c"} {}""",
        "",
        "[]",
    };

    [Theory(DisplayName = "[SEC][UC-003] a malformed, wrong-typed, out-of-range or truncated body answers 400 and "
                          + "never reaches the action: nothing throws out of the endpoint")]
    [MemberData(nameof(Refused))]
    public async Task A_body_the_codec_cannot_read_is_refused_400(string body)
    {
        var response = await Post(Encoding.UTF8.GetBytes(body), "application/json");

        Assert.Equal(400, response.Status);
        Assert.StartsWith("{\"error\":\"", response.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("ran:", response.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-003] a body nested 50000 deep inside an unknown member is refused 400 and does not "
                        + "exhaust the stack or reach the action")]
    public async Task A_nesting_bomb_is_refused_without_a_crash()
    {
        var nest = new string('[', 50_000) + new string(']', 50_000);

        var body = "{\"name\":\"ok\",\"code\":\"c\",\"x\":" + nest + "}";

        var response = await Post(Json(body), "application/json");

        Assert.Equal(400, response.Status);
        Assert.DoesNotContain("ran:", response.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-003] a JSON null body answers 400 'request body required' and a body that is not "
                        + "valid UTF-8 answers 400 'invalid JSON body': neither reaches the action nor throws")]
    public async Task A_null_body_and_a_non_utf8_body_are_refused()
    {
        byte[] head = Encoding.ASCII.GetBytes("{\"name\":\"o");
        byte[] bad = [.. head, 0xC3, 0x28, 0xFF, (byte)'"', (byte)',', .. Encoding.ASCII.GetBytes("\"code\":\"c\"}")];

        var nothing = await Post(Encoding.UTF8.GetBytes("null"), "application/json");
        var invalid = await Post(bad, "application/json");

        Assert.Equal((400, "{\"error\":\"request body required\"}"), (nothing.Status, nothing.Text));
        Assert.Equal(400, invalid.Status);
        Assert.DoesNotContain("ran:", invalid.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-003] a NUL character in a string is a character: it does not truncate the value the "
                        + "action receives and it counts toward MaxLength")]
    public async Task A_null_byte_neither_truncates_nor_hides_from_the_length_check()
    {
        var kept = await Post(Json($"{{\"name\":\"ab{Nul}cd\",\"code\":\"c\"}}"), "application/json");
        var tooLong = await Post(Json($"{{\"name\":\"abcdefg{Nul}{Nul}\",\"code\":\"c\"}}"), "application/json");

        Assert.Equal("ran:ab\0cd|c|user|0", kept.Text);
        Assert.Equal((400, "{\"error\":\"Name must be at most 8 characters\"}"), (tooLong.Status, tooLong.Text));
    }

    [Fact(DisplayName = "[SEC][UC-003] MaxLength is inclusive at its boundary: 8 characters are admitted, 9 refused")]
    public async Task The_length_boundary_is_exact()
    {
        var at = await Post(Json("""{"name":"12345678","code":"c"}"""), "application/json");
        var over = await Post(Json("""{"name":"123456789","code":"c"}"""), "application/json");

        Assert.Equal("ran:12345678|c|user|0", at.Text);
        Assert.Equal(400, over.Status);
    }

    [Theory(DisplayName = "[SEC][UC-003] a repeated member is read once, last value wins, and the action receives the "
                          + "SAME value the validator judged, in both orders")]
    [InlineData("""{"name":"ok","name":"","code":"c"}""", 400, "Name is required")]
    [InlineData("""{"name":"","name":"ok","code":"c"}""", 200, "ran:ok|c|user|0")]
    [InlineData("""{"name":"123456789","name":"short","code":"c"}""", 200, "ran:short|c|user|0")]
    [InlineData("""{"name":"short","name":"123456789","code":"c"}""", 400, "Name must be at most 8 characters")]
    public async Task A_repeated_member_is_validated_and_bound_as_one_value(string body, int status, string expected)
    {
        var response = await Post(Json(body), "application/json");

        Assert.Equal(status, response.Status);
        Assert.Contains(expected, response.Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-003] mass assignment: a member the codec leaves out ([WireIgnore] Role) cannot be "
                          + "set from the body, in any spelling, and unknown members are skipped")]
    [InlineData("""{"name":"ok","code":"c","role":"admin"}""")]
    [InlineData("""{"name":"ok","code":"c","Role":"admin"}""")]
    [InlineData("""{"name":"ok","code":"c","isAdmin":true,"role":"admin","__proto__":{"role":"admin"}}""")]
    public async Task A_wire_ignored_member_cannot_be_assigned_from_the_body(string body)
    {
        var response = await Post(Json(body), "application/json");

        Assert.Equal("ran:ok|c|user|0", response.Text);
    }

    [Fact(DisplayName = "[SEC][UC-003] the server's body-size refusal propagates out of the endpoint: it is not "
                        + "turned into a 400 or a success, so the host still answers 413 and no action runs")]
    public async Task The_servers_body_limit_exception_is_not_swallowed()
    {
        var sp = BaseServices(null).BuildServiceProvider();

        await Assert.ThrowsAsync<BadHttpRequestException>(() => SecEndpoints.SendAsync(
            Loaded.Value, sp, "POST", Route, null, ctx =>
            {
                ctx.Request.ContentType = "application/json";
                ctx.Request.Body = new SecLimitedStream();
            }));
    }

    private static byte[] Json(string text) => Encoding.UTF8.GetBytes(text);

    private static Task<SecEndpoints.Response> Post(byte[] body, string? contentType)
    {
        var sp = BaseServices(null).BuildServiceProvider();
        return SecEndpoints.SendAsync(Loaded.Value, sp, "POST", Route, null, ctx =>
        {
            if (contentType is not null) ctx.Request.ContentType = contentType;
            ctx.Request.Body = new MemoryStream(body);
        });
    }
}
