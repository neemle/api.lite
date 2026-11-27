using Microsoft.CodeAnalysis.Diagnostics;

namespace Neemle.ApiLite.Generator;

internal sealed record ApiLiteBindings
{
    internal const string OptionPrefix = "build_property.ApiLite";
    internal const string Off = "none";

    internal static readonly ApiLiteBindings Default = new();

    public string ApiHelpers { get; init; } = "Neemle.ApiLite.ApiHelpers";
    public string TenantAccess { get; init; } = "Neemle.ApiLite.ITenantAccess";
    public string AdmissionStage { get; init; } = "Neemle.ApiLite.IAdmissionStage";
    public string RequestFacts { get; init; } = "Neemle.ApiLite.RequestFacts";
    public string Outcome { get; init; } = "Neemle.ApiLite.Outcome<T>";
    public string McpWire { get; init; } = "Neemle.ApiLite.McpWire";
    public string McpArgs { get; init; } = "Neemle.ApiLite.McpArgs";
    public string McpArgumentValidation { get; init; } = "Neemle.ApiLite.McpArgumentValidation";
    public string Clearable { get; init; } = "Neemle.ApiLite.Clearable<T>";
    public string StrictNumeric { get; init; } = "Neemle.ApiLite.StrictNumeric<T>";
    public string ResolvableKinds { get; init; } = "Neemle.ApiLite.ResolvableKinds";
    public string McpToolSpec { get; init; } = "Neemle.ApiLite.McpToolSpec";
    public string McpToolArgumentSpec { get; init; } = "Neemle.ApiLite.McpToolArgumentSpec";
    public string OutcomeErrorKind { get; init; } = "Neemle.ApiLite.OutcomeErrorKind";
    public string ActorEnter { get; init; } = "";
    public string UniqueViolationCatch { get; init; } = "";
    public string TenantRouteToken { get; init; } = "tenantId";
    public string ScopeRouteToken { get; init; } = "scopeId";
    public string McpMapProse { get; init; } = DefaultMapProse;
    public string OpenApiMapProse { get; init; } = DefaultMapProse;

    internal const string DefaultMapProse =
        "The keys of this object are configured at run time, so this schema declares the container and does not "
        + "enumerate its keys.";

    public string TenantStampMember => Pascal(TenantRouteToken);
    public string ScopeStampMember => Pascal(ScopeRouteToken);

    private static string Pascal(string token) =>
        token.Length == 0 ? token : char.ToUpperInvariant(token[0]) + token.Substring(1);

    public string WireRef => "global::" + McpWire;
    public string ArgsRef => "global::" + McpArgs;

    internal static ApiLiteBindings From(AnalyzerConfigOptions options)
    {
        string Read(string key, string fallback)
        {
            if (!options.TryGetValue(OptionPrefix + key, out var raw)) return fallback;
            var value = raw.Trim();
            return value.Length == 0 ? fallback : value;
        }

        string Optional(string key, string fallback)
        {
            var value = Read(key, fallback);
            return value == Off ? "" : value;
        }

        return new ApiLiteBindings
        {
            ApiHelpers = Read(nameof(ApiHelpers), Default.ApiHelpers),
            TenantAccess = Read(nameof(TenantAccess), Default.TenantAccess),
            AdmissionStage = Read(nameof(AdmissionStage), Default.AdmissionStage),
            RequestFacts = Read(nameof(RequestFacts), Default.RequestFacts),
            Outcome = Read(nameof(Outcome), Default.Outcome),
            McpWire = Read(nameof(McpWire), Default.McpWire),
            McpArgs = Read(nameof(McpArgs), Default.McpArgs),
            McpArgumentValidation = Read(nameof(McpArgumentValidation), Default.McpArgumentValidation),
            Clearable = Read(nameof(Clearable), Default.Clearable),
            StrictNumeric = Read(nameof(StrictNumeric), Default.StrictNumeric),
            ResolvableKinds = Read(nameof(ResolvableKinds), Default.ResolvableKinds),
            McpToolSpec = Read(nameof(McpToolSpec), Default.McpToolSpec),
            McpToolArgumentSpec = Read(nameof(McpToolArgumentSpec), Default.McpToolArgumentSpec),
            OutcomeErrorKind = Read(nameof(OutcomeErrorKind), Default.OutcomeErrorKind),
            ActorEnter = Optional(nameof(ActorEnter), Default.ActorEnter),
            UniqueViolationCatch = Optional(nameof(UniqueViolationCatch), Default.UniqueViolationCatch),
            TenantRouteToken = Optional(nameof(TenantRouteToken), Default.TenantRouteToken),
            ScopeRouteToken = Optional(nameof(ScopeRouteToken), Default.ScopeRouteToken),
            McpMapProse = Read(nameof(McpMapProse), Default.McpMapProse),
            OpenApiMapProse = Read(nameof(OpenApiMapProse), Default.OpenApiMapProse),
        };
    }
}
