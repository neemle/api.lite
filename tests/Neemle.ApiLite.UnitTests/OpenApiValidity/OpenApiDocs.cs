using System.Text.Json;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

public static class OpenApiDocs
{
    public const string Ok = "{\"200\":{\"description\":\"OK\"}}";

    public const string Bearer = "{\"bearer\":{\"type\":\"http\",\"scheme\":\"bearer\",\"bearerFormat\":\"JWT\"}}";

    public const string ApiKey = "{\"pat\":{\"type\":\"apiKey\",\"in\":\"header\",\"name\":\"X-Api-Key\"}}";

    public const string Head = "{\"openapi\":\"3.0.3\",\"info\":{\"title\":\"T\",\"version\":\"1\"},";

    public static string Doc(string components, string security = "[]", string responses = Ok) =>
        Head + "\"paths\":{\"/things\":{\"get\":{\"security\":" + security + ",\"responses\":" + responses + "}}},"
        + "\"components\":" + components + "}";

    public static string SchemaKey(string key) =>
        Doc("{\"schemas\":{" + JsonSerializer.Serialize(key) + ":{\"type\":\"object\"}}}");

    public static string Schemes(string schemes) => "{\"securitySchemes\":" + schemes + "}";

    public static string OAuth(string flows) => Schemes("{\"oauth\":{\"type\":\"oauth2\",\"flows\":" + flows + "}}");
}
