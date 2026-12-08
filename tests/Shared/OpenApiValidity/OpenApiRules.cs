namespace Neemle.ApiLite.Tests.OpenApiValidity;

public static class OpenApiRules
{
    public const string Syntax = "syntax";
    public const string RootField = "root-field";
    public const string InfoField = "info-field";
    public const string PathsObject = "paths-object";
    public const string ResponsesMissing = "responses-missing";
    public const string ResponsesEmpty = "responses-empty";
    public const string ResponseDescription = "response-description";
    public const string SchemeField = "scheme-field";
    public const string FlowField = "flow-field";
    public const string RequirementShape = "requirement-shape";
    public const string UndeclaredScheme = "undeclared-scheme";
    public const string ScopeNotEmpty = "scope-not-empty";
    public const string ComponentKey = "component-key";
    public const string UnresolvedRef = "unresolved-ref";

    private const string Spec = "OpenAPI 3.0.3 ";

    private static readonly Dictionary<string, string> Sections = new(StringComparer.Ordinal)
    {
        [Syntax] = Spec + "4.2 Format",
        [RootField] = Spec + "4.7.1 OpenAPI Object",
        [InfoField] = Spec + "4.7.2 Info Object",
        [PathsObject] = Spec + "4.7.8 Paths Object",
        [ResponsesMissing] = Spec + "4.7.10 Operation Object",
        [ResponsesEmpty] = Spec + "4.7.16 Responses Object",
        [ResponseDescription] = Spec + "4.7.17 Response Object",
        [SchemeField] = Spec + "4.7.27 Security Scheme Object",
        [FlowField] = Spec + "4.7.29 OAuth Flow Object",
        [RequirementShape] = Spec + "4.7.30 Security Requirement Object",
        [UndeclaredScheme] = Spec + "4.7.30 Security Requirement Object",
        [ScopeNotEmpty] = Spec + "4.7.30 Security Requirement Object",
        [ComponentKey] = Spec + "4.7.7 Components Object",
        [UnresolvedRef] = Spec + "4.7.23 Reference Object",
    };

    public static IReadOnlyCollection<string> All => Sections.Keys;

    public static string Section(string rule) => Sections[rule];

    public static IReadOnlyList<string> Checked { get; } =
    [
        "root fields openapi (3.0.x), info.title, info.version and paths",
        "operations of a path item: a responses object with at least one response, each response with a description",
        "security requirements, at the root and on an operation: shape, declared scheme names, empty scope arrays "
            + "for http and apiKey schemes",
        "components.securitySchemes of the four types and the fields each type requires, flows with their URLs",
        "component keys against ^[a-zA-Z0-9\\.\\-_]+$",
        "every $ref resolves to a member of the same document",
    ];

    public static IReadOnlyList<string> NotChecked { get; } =
    [
        "this is not a full OpenAPI 3.0.3 validator and does not claim to be one",
        "the contents of Schema Objects (types, keywords, discriminators, composition)",
        "parameters, request bodies, headers, examples, links, callbacks and their content",
        "path templates, operationId uniqueness, tags, servers and external documentation",
        "the form of any URL (flow URLs, openIdConnectUrl) beyond its presence",
        "the type of the object a $ref points at (a $ref that leaves the document is reported unresolved, "
            + "never followed)",
        "specification extensions (x-)",
    ];
}
