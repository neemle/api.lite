using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiEmissionGoldenTests
{
    private const string Ok = """
        "responses":{"200":{"description":"OK"}}}
        """;

    private const string Secured = """
        "security":[{"@apilite.rest":[]}],
        """;

    private const string Note = """
        "requestBody":{"required":true,"content":{"application/json":{"schema":{"$ref":"#/components/schemas/Note"}}}},
        """;

    private const string Unauthorized = """
        "responses":{"200":{"description":"OK"},"401":{"description":"Unauthorized"}}}
        """;

    private const string Forbidden = """
        "responses":{"200":{"description":"OK"},"401":{"description":"Unauthorized"},"403":{"description":"Forbidden"}}}
        """;

    private static string Operation(string path, string verb)
    {
        using var document = JsonDocument.Parse("{" + AuthOpenApiEmissionSource.Paths + "}");
        return document.RootElement.GetProperty(path).GetProperty(verb).GetRawText();
    }

    [Theory(DisplayName = "[UC-030] [APIL-133 AC1] an operation that needs no caller keeps the fragment it had on "
                          + "the merge base, byte for byte")]
    [InlineData(
        "/open/{id}", "get",
        """{"operationId":"Open_Read","tags":["Open"],"parameters":["""
        + """{"name":"id","in":"path","required":true,"schema":{"type":"integer"}},"""
        + """{"name":"q","in":"query","required":false,"schema":{"type":"string"}}],""",
        "")]
    [InlineData("/open", "post", """{"operationId":"Open_Write","tags":["Open"],""", Note)]
    public void An_open_operation_is_unchanged(string path, string verb, string head, string body) =>
        Assert.Equal(head + body + Ok, Operation(path, verb));

    [Theory(DisplayName = "[SEC][UC-030] [APIL-133 AC1 AC2] an operation that needs a caller names the sentinel, never "
                          + "a scheme, and documents 401, with 403 only for a declared permission")]
    [InlineData("/method", "get", "Guarded_Method", "Guarded", "", Unauthorized)]
    [InlineData("/permission", "post", "Guarded_Permission", "Guarded", Note, Forbidden)]
    [InlineData("/current", "delete", "Guarded_Current", "Guarded", "", Unauthorized)]
    [InlineData("/class", "put", "Owned_Class", "Owned", "", Unauthorized)]
    public void A_protected_operation_names_the_sentinel(
        string path, string verb, string id, string tag, string body, string responses)
    {
        var expected = "{\"operationId\":\"" + id + "\",\"tags\":[\"" + tag + "\"]," + Secured + body + responses;

        Assert.Equal(expected, Operation(path, verb));
    }
}
