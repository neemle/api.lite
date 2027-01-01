namespace Neemle.ApiLite;

public sealed class ApiLiteOptions
{
    public string Title { get; set; } = "API";

    public string Version { get; set; } = "1.0.0";

    public string OpenApiPath { get; set; } = "/openapi.json";

    public string McpPath { get; set; } = "/mcp";

    public string? PublicBaseUrl { get; set; }

    public string McpServerName { get; set; } = "api";

    public string? McpInstructions { get; set; }

    public McpOptions Mcp { get; } = new();

    public GrpcOptions Grpc { get; } = new();

    public SoapOptions Soap { get; } = new();

    public ApiLiteAuthOptions Auth { get; } = new();

    public IDictionary<string, string> ResponseHeaders { get; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}
