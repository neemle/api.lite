using System;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Neemle.ApiLite.Generator;

internal sealed record ApiLiteBindings
{
    internal const string OptionPrefix = "build_property.ApiLite";
    internal const string Off = "none";

    // The compiler-visible property that stands every generator of this assembly down: under ApiLitePreCompile=true the
    // pre-compile runner writes the generated files and the compiler must not write them again. It is read here, once,
    // into PreCompile, and the generators consult only that flag, through StandDown below. The runner is never given
    // the key (it never stands itself down), however its options file came by it.
    internal const string StandDownKey = "ApiLitePreCompile";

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
    public string Json { get; init; } = JsonLite;
    internal const string JsonLite = "jsonlite";
    internal const string JsonStj = "stj";
    public bool PreCompile { get; init; }

    // The ignore attributes the codec reads, in the order it reads them (the emitter's defaults,
    // JsonLiteIgnoreAttributes, then WireIgnore); under the temporary stj path, whose codec is System.Text.Json's and
    // reads no configured name, the three defaults, read declaration by declaration (WireIgnore.PerDeclaration).
    // Compared by its elements, so the bindings stay one value-equal record.
    public WireIgnore IgnoreNames { get; init; } = WireIgnore.Default;

    public bool UsesJsonLite => Json != JsonStj;
    public string TenantStampMember => Pascal(TenantRouteToken);
    public string ScopeStampMember => Pascal(ScopeRouteToken);

    private static WireIgnore IgnoreOf(string json, AnalyzerConfigOptions options) =>
        json == JsonStj
            ? new WireIgnore(WireMembers.DefaultIgnoreNames, true)
            : new WireIgnore(JsonCodecGenerator.EffectiveIgnoreNames(options), false);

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

        var preCompile = options.TryGetValue("build_property." + StandDownKey, out var flag)
            && flag.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);

        var json = Read(nameof(Json), Default.Json);

        return new ApiLiteBindings
        {
            PreCompile = preCompile,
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
            Json = json,
            IgnoreNames = IgnoreOf(json, options),
        };
    }
}
