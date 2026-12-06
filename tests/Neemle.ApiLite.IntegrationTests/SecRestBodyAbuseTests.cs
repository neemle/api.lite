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

        public static class Marker
        {
            public static int Calls;
        }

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
            public Task<IResult> Create(Profile body)
            {
                Marker.Calls++;
                return Task.FromResult(Results.Text(
                    "ran:" + body.Name + "|" + body.Code + "|" + body.Role + "|" + body.Count, "text/plain"));
            }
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
        Assert.Equal(0, response.Ran);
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
        Assert.Equal(1, response.Ran);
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
        Assert.Equal(0, response.Ran);
    }

    [Fact(DisplayName = "[SEC][UC-003] a body nested 50000 deep inside an unknown member is refused 400 and does not "
                        + "exhaust the stack or reach the action")]
    public async Task A_nesting_bomb_is_refused_without_a_crash()
    {
        var nest = new string('[', 50_000) + new string(']', 50_000);

        var body = "{\"name\":\"ok\",\"code\":\"c\",\"x\":" + nest + "}";

        var response = await Post(Json(body), "application/json");

        Assert.Equal(400, response.Status);
        Assert.Equal(0, response.Ran);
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
        Assert.Equal((0, 0), (nothing.Ran, invalid.Ran));
    }

    [Fact(DisplayName = "[SEC][UC-003] a NUL character in a string is a character: it does not truncate the value the "
                        + "action receives and it counts toward MaxLength")]
    public async Task A_null_byte_neither_truncates_nor_hides_from_the_length_check()
    {
        var kept = await Post(Json($"{{\"name\":\"ab{Nul}cd\",\"code\":\"c\"}}"), "application/json");
        var tooLong = await Post(Json($"{{\"name\":\"abcdefg{Nul}{Nul}\",\"code\":\"c\"}}"), "application/json");

        Assert.Equal("ran:ab\0cd|c|user|0", kept.Text);
        Assert.Equal((1, 0), (kept.Ran, tooLong.Ran));
        Assert.Equal((400, "{\"error\":\"Name must be at most 8 characters\"}"), (tooLong.Status, tooLong.Text));
    }

    [Fact(DisplayName = "[SEC][UC-003] MaxLength is inclusive at its boundary: 8 characters are admitted, 9 refused")]
    public async Task The_length_boundary_is_exact()
    {
        var at = await Post(Json("""{"name":"12345678","code":"c"}"""), "application/json");
        var over = await Post(Json("""{"name":"123456789","code":"c"}"""), "application/json");

        Assert.Equal("ran:12345678|c|user|0", at.Text);
        Assert.Equal(400, over.Status);
        Assert.Equal((1, 0), (at.Ran, over.Ran));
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
        Assert.Equal(status == 200 ? 1 : 0, response.Ran);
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
        Assert.Equal(1, response.Ran);
    }

    [Fact(DisplayName = "[SEC][UC-003] the server's body-size refusal propagates out of the endpoint: it is not "
                        + "turned into a 400 or a success, so the host still answers 413 and no action runs")]
    public async Task The_servers_body_limit_exception_is_not_swallowed()
    {
        var sp = BaseServices(null).BuildServiceProvider();

        await Assert.ThrowsAsync<BadHttpRequestException>(() => SecEndpoints.SendAsync(
            Loaded.Value, sp, "POST", Route, ctx =>
            {
                ctx.Request.ContentType = "application/json";
                ctx.Request.Body = new SecLimitedStream();
            }));
        Assert.Equal(0, SecProbe.Calls(Loaded.Value));
    }

    private static readonly string U = "\\" + "u";

    public static TheoryData<string> BadEscapes => new()
    {
        "{\"name\":\"a" + U + "00zz\",\"code\":\"c\"}",
        "{\"name\":\"a" + U + "12\",\"code\":\"c\"}",
        "{\"name\":\"a\\q\",\"code\":\"c\"}",
        "{\"name\":\"a\\",
    };

    [Theory(DisplayName = "[SEC][UC-003] a string with a malformed escape (bad hex, a short unicode escape, an unknown "
                          + "escape, a dangling backslash) is refused 400 and never reaches the action")]
    [MemberData(nameof(BadEscapes))]
    public async Task A_malformed_escape_is_refused(string body)
    {
        var response = await Post(Json(body), "application/json");

        Assert.Equal(400, response.Status);
        Assert.Equal(0, response.Ran);
    }

    public static TheoryData<string> LoneSurrogates => new()
    {
        "{\"name\":\"a" + U + "d800\",\"code\":\"c\"}",
        "{\"name\":\"a" + U + "dc00\",\"code\":\"c\"}",
        "{\"name\":\"" + U + "d800" + U + "d800\",\"code\":\"c\"}",
    };

    [Theory(DisplayName = "[SEC][UC-003] a lone surrogate escape never throws out of the endpoint: it is a 400 or the "
                          + "action receives a string that is valid UTF-16")]
    [MemberData(nameof(LoneSurrogates))]
    public async Task A_lone_surrogate_escape_is_not_an_exception(string body)
    {
        var response = await Post(Json(body), "application/json");

        Assert.Contains(response.Status, new[] { 200, 400 });
        if (response.Status == 200)
        {
            Assert.Equal(1, response.Ran);
            Assert.True(IsWellFormed(response.Text), "the action received a lone surrogate");
        }
        else
        {
            Assert.Equal(0, response.Ran);
        }
    }

    private static bool IsWellFormed(string text)
    {
        try
        {
            _ = new UTF8Encoding(false, true).GetBytes(text);
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    private static byte[] WithBom(params byte[][] parts) => [0xEF, 0xBB, 0xBF, .. parts.SelectMany(p => p)];

    [Theory(DisplayName = "[SEC][UC-003] one UTF-8 byte order mark is skipped; a second one, or invalid UTF-8 after "
                          + "the first, is refused 400 and never reaches the action")]
    [InlineData(0, 200)]
    [InlineData(1, 400)]
    [InlineData(2, 400)]
    public async Task A_byte_order_mark_is_skipped_once(int variant, int status)
    {
        byte[] bom = [0xEF, 0xBB, 0xBF];
        byte[] valid = Json(Valid);
        byte[] head = Encoding.ASCII.GetBytes("{\"name\":\"o");
        byte[] bad = [.. head, 0xC3, 0x28, .. Encoding.ASCII.GetBytes("\",\"code\":\"c\"}")];
        byte[] body = variant switch
        {
            0 => WithBom(valid),
            1 => WithBom(bom, valid),
            _ => WithBom(bad),
        };

        var response = await Post(body, "application/json");

        Assert.Equal(status, response.Status);
        Assert.Equal(status == 200 ? 1 : 0, response.Ran);
    }

    [Theory(DisplayName = "[SEC][UC-003] a body that arrives in pieces on a stream that cannot seek, a multibyte "
                          + "character split across reads included, reaches the action whole")]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task A_fragmented_body_reaches_the_action_whole(int chunk)
    {
        byte[] body = Json("{\"name\":\"é日本" + char.ConvertFromUtf32(0x1F600) + "\",\"code\":\"c\"}");

        var response = await Post(new SecFragmentedStream(body, chunk), "application/json");

        Assert.Equal("ran:é日本" + char.ConvertFromUtf32(0x1F600) + "|c|user|0", response.Text);
        Assert.Equal(1, response.Ran);
    }

    [Theory(DisplayName = "[SEC][UC-003] the server's body-size refusal propagates, early or after part of the body "
                          + "was read, and no action runs")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_servers_body_limit_exception_is_not_swallowed_early_or_late(bool late)
    {
        var sp = BaseServices(null).BuildServiceProvider();
        var head = late ? Json("{\"name\":\"o") : null;

        await Assert.ThrowsAsync<BadHttpRequestException>(() => SecEndpoints.SendAsync(
            Loaded.Value, sp, "POST", Route, ctx =>
            {
                ctx.Request.ContentType = "application/json";
                ctx.Request.Body = new SecLimitedStream(head);
            }));

        Assert.Equal(0, SecProbe.Calls(Loaded.Value));
    }


    private static byte[] Json(string text) => Encoding.UTF8.GetBytes(text);

    private static Task<SecEndpoints.Response> Post(byte[] body, string? contentType) =>
        Post(new MemoryStream(body), contentType);

    private static Task<SecEndpoints.Response> Post(Stream body, string? contentType)
    {
        var sp = BaseServices(null).BuildServiceProvider();
        return SecEndpoints.SendAsync(Loaded.Value, sp, "POST", Route, ctx =>
        {
            if (contentType is not null) ctx.Request.ContentType = contentType;
            ctx.Request.Body = body;
        });
    }
}
