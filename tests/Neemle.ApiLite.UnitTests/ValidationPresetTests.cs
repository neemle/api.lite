using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;
using static Neemle.ApiLite.Tests.ValidationNestedCollectionFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationPresetTests
{
    private const string Route = "/api/v1/contacts/one";

    private const string Rest = """
        namespace Probe;

        public sealed record Contact(
            [property: Required, Email] string Mail = null,
            [property: Url] string Site = null,
            [property: Email(ErrorMessage = "{Field} is no address", Code = "no-mail")]
            Optional<string> Backup = default,
            [property: Url(ErrorMessage = "{Field} is no link of {Name}", Code = "no-link")]
            Optional<string> Home = default);

        public sealed record Echo(string Mail, string Site, string Backup, string Home);

        [ApiController("contacts")]
        public sealed class ContactsController
        {
            [Post("one")]
            public Task<Outcome<Echo>> Create(Contact body) => Task.FromResult(Outcome<Echo>.Ok(new Echo(
                body.Mail, body.Site, body.Backup.IsPresent ? body.Backup.Value : null,
                body.Home.IsPresent ? body.Home.Value : null)));
        }
        """;

    private static readonly Lazy<Assembly> Built = new(() => AuthOpenApiRuntime.Build(Rest));

    private static readonly string Tool = McpSource("FxPreset", string.Join("\n",
        "public sealed record Contact(",
        "    [property: Required, Email] string? Mail = null,",
        "    [property: Url] string? Site = null,",
        "    [property: Email(ErrorMessage = \"{Field} is no address\")] string? Backup = null,",
        "    [property: Url(ErrorMessage = \"{Field} is no link of {Name}\")] string? Home = null);",
        "public sealed class ContactController",
        "{",
        McpTool("contact.set"),
        "    public Task<Outcome<Thing>> Set(Contact body) => Task.FromResult(Outcome<Thing>.Ok(",
        "        new Thing { Seen = string.Join(\"|\", body.Mail, body.Site, body.Backup, body.Home) }));",
        "}"), true);

    public static TheoryData<string, string?, string?, string?> AsTyped() => new()
    {
        { "user@example.com", "http://example.com", "a@b.c", "https://example.com/?to=a@b.com" },
        { "іван@пошта.укр", "http://пошта.укр", "Jose\u0301@cafe\u0301.fr", "https://例え.jp/パス" },
        { "a@b.c", "", "", "" },
        { "a@b.c", null, null, null },
    };

    private static string Json(string mail, string? site, string? backup, string? home) =>
        JsonSerializer.Serialize(new { mail, site, backup, home });

    [Theory(DisplayName = "[UC-025] [APIL-204 AC4] an accepted value reaches the REST action exactly as sent")]
    [MemberData(nameof(AsTyped))]
    public async Task Rest_receives_the_value_as_typed(string mail, string? site, string? backup, string? home)
    {
        var (status, text) = await AuthOpenApiRuntime.Call(
            Built.Value, Route, "POST", Json(mail, site, backup, home));

        Assert.Equal(200, status);
        using var seen = JsonDocument.Parse(text);
        string? Read(string name) =>
            seen.RootElement.TryGetProperty(name, out var value) ? value.GetString() : null;
        Assert.Equal((mail, site, backup, home), (Read("mail"), Read("site"), Read("backup"), Read("home")));
    }

    public static readonly TheoryData<string, string> Refused = new()
    {
        { """{}""", "Mail is required" },
        { """{"mail":null}""", "Mail is required" },
        { """{"mail":""}""", "Mail is required" },
        { """{"mail":"a@b"}""", "Mail must be a valid email" },
        { """{"mail":"a@b.c","site":" "}""", "Site must be a valid URL" },
        { """{"mail":"a@b.c","site":"example.com"}""", "Site must be a valid URL" },
        { """{"mail":"a@b.c","backup":"a@b"}""", "backup is no address" },
        { """{"mail":"a@b.c","backup":"  "}""", "backup is no address" },
        { """{"mail":"a@b.c","home":"ftp://x.com"}""", "home is no link of Home" },
    };

    [Theory(DisplayName = "[SEC][UC-025] [APIL-204 AC3 AC5] a refused value is a REST 400 with the default or the "
        + "custom text")]
    [MemberData(nameof(Refused))]
    public async Task Rest_refuses_the_value(string body, string message)
    {
        var answer = await AuthOpenApiRuntime.Call(Built.Value, Route, "POST", body);

        Assert.Equal((400, "{\"error\":\"" + message + "\"}"), answer);
    }

    private static (bool Failed, string Text) Mcp(string arguments)
    {
        var result = McpCall(Tool, "FxPreset", "contact.set", arguments);
        return (result.TryGetProperty("isError", out var flag) && flag.GetBoolean(), McpText(result));
    }

    [Theory(DisplayName = "[UC-025] [APIL-204 AC4 AC5] an accepted value reaches the MCP tool exactly as sent")]
    [MemberData(nameof(AsTyped))]
    public void Mcp_receives_the_value_as_typed(string mail, string? site, string? backup, string? home)
    {
        var answer = Mcp(Json(mail, site, backup, home));

        Assert.Equal((false, string.Join("|", mail, site, backup, home)), answer);
    }

    [Theory(DisplayName = "[SEC][UC-025] [APIL-204 AC5] a refused value is an MCP tool error with the default or "
        + "the custom text")]
    [MemberData(nameof(Refused))]
    public void Mcp_refuses_the_value(string arguments, string message)
    {
        var (failed, text) = Mcp(arguments);

        Assert.True(failed, text);
        Assert.Contains(message, text, Ordinal);
    }

    [Theory(DisplayName = "[UC-025] [APIL-204 AC3] the validator calls the helper behind the null and empty guard")]
    [InlineData("if (!string.IsNullOrEmpty(d.Mail) && !global::Neemle.ApiLite.ValidationFormats.IsEmail(d.Mail))")]
    [InlineData("if (!string.IsNullOrEmpty(d.Site) && !global::Neemle.ApiLite.ValidationFormats.IsUrl(d.Site))")]
    public void The_validator_calls_the_helper(string condition)
    {
        var run = AuthOpenApiRuntime.Generate(Rest);

        Assert.Contains(condition, run.Text("ApiLite.Validators.g.cs"), Ordinal);
    }

    [Fact(DisplayName = "[UC-025] [APIL-204 AC3 AC7] the registry row of [Url]: names, code, text, strictness, the "
        + "format keyword")]
    public void The_registry_row_of_url()
    {
        var url = ValidationKinds.Url;

        Assert.Same(url, ValidationKinds.All[^1]);
        Assert.Equal(
            ("Neemle.ApiLite.Validation.UrlAttribute", "url", "url", "{Name} must be a valid URL", true, "string"),
            (url.MetadataName, url.Kind, url.Code, url.Template, url.Strict, url.AcceptedTypes));
        Assert.Equal("format", url.SchemaKeyword);
    }

    [Fact(DisplayName = "[UC-025] [APIL-204 AC3] [Url] carries the text and the code written on it")]
    public void The_attribute_holds_what_is_written()
    {
        var url = new Neemle.ApiLite.Validation.UrlAttribute { ErrorMessage = "{Name} is no link", Code = "link" };

        Assert.Equal(("{Name} is no link", "link"), (url.ErrorMessage, url.Code));
    }

    [Theory(DisplayName = "[UC-025] [APIL-204 AC3] the code of a rule is the preset's or the one written")]
    [InlineData("Mail", "required,email")]
    [InlineData("Site", "url")]
    [InlineData("Backup", "no-mail")]
    [InlineData("Home", "no-link")]
    public void A_rule_carries_its_code(string member, string codes)
    {
        var property = AuthOpenApiRuntime.Generate(Rest).Output.GetTypeByMetadataName("Probe.Contact")!
            .GetMembers(member).OfType<IPropertySymbol>().Single();

        Assert.Equal(codes, string.Join(",", ValidationRules.Read(property, true).Select(rule => rule.Code)));
    }

    [Fact(DisplayName = "[UC-025] [APIL-204 AC7] the presets add nothing to the OpenAPI document but the uri format "
                        + "of [Url]")]
    public void The_presets_add_only_the_uri_format_of_url()
    {
        var without = AuthOpenApiRuntime.Build(
            Regex.Replace(Rest, @"\[property: (Url|Email)[^\]]*\]\s*|, Email(?=\])", ""));
        var document = SecOpenApi.Document(Built.Value);

        Assert.Contains("\"backup\"", document, Ordinal);
        Assert.Equal(2, Regex.Matches(document, "\"format\":\"uri\"").Count);
        Assert.Equal(SecOpenApi.Document(without), document.Replace(",\"format\":\"uri\"", "", Ordinal));
    }

    [Theory(DisplayName = "[SEC][UC-025] [APIL-204 AC6] [Url] where it cannot be checked is one build error")]
    [InlineData("APILITE042", "public sealed class Body { [Url] public int V { get; set; } }", "Post", "Body body")]
    [InlineData(
        "APILITE042", "public sealed class Body { [Url] public Optional<int> V { get; set; } }", "Post", "Body body")]
    [InlineData("APILITE006", "", "Post", "[Url] string v")]
    [InlineData("APILITE006", "", "McpTool", "[Url] string v")]
    [InlineData("APILITE049", "public sealed record Body([Url] string V);", "Post", "Body body")]
    public void A_misplaced_url_rule_is_an_error(string id, string declaration, string verb, string parameter)
    {
        var run = AuthOpenApiRuntime.Generate(
            "namespace Probe;\n" + declaration + "\n[ApiController(\"probe\")] public sealed class Probed { "
            + "[" + verb + "(\"one.set\")] public Task<Outcome<string>> Set(" + parameter + ") => "
            + "Task.FromResult(Outcome<string>.Ok(\"x\")); }");

        Assert.Equal([id], run.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Id));
    }
}
