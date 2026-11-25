using Microsoft.CodeAnalysis.Diagnostics;

namespace Neemle.Api.Lite.Generator;

internal sealed record ApiLiteBindings
{
    internal const string OptionPrefix = "build_property.ApiLite";
    internal const string Off = "none";

    internal static readonly ApiLiteBindings Default = new();

    public string ApiHelpers { get; init; } = "Neemle.Api.Lite.ApiHelpers";
    public string TenantAccess { get; init; } = "Neemle.Api.Lite.ITenantAccess";
    public string AccountStage { get; init; } = "Neemle.Api.Lite.IAccountStage";
    public string RequestFacts { get; init; } = "Neemle.Api.Lite.RequestFacts";
    public string Outcome { get; init; } = "Neemle.Api.Lite.Outcome<T>";
    public string McpWire { get; init; } = "Neemle.Api.Lite.McpWire";
    public string McpArgs { get; init; } = "Neemle.Api.Lite.McpArgs";
    public string McpArgumentValidation { get; init; } = "Neemle.Api.Lite.McpArgumentValidation";
    public string Clearable { get; init; } = "Neemle.Api.Lite.Clearable<T>";
    public string StrictNumeric { get; init; } = "Neemle.Api.Lite.StrictNumeric<T>";
    public string ProjectOfKinds { get; init; } = "Neemle.Api.Lite.ProjectOfKinds";
    public string McpToolSpec { get; init; } = "Neemle.Api.Lite.McpToolSpec";
    public string McpToolArgumentSpec { get; init; } = "Neemle.Api.Lite.McpToolArgumentSpec";
    public string OutcomeErrorKind { get; init; } = "Neemle.Api.Lite.OutcomeErrorKind";
    public string ActorEnter { get; init; } = "global::MicroOrm.DbActor.EnterUser";
    public string UniqueViolationCatch { get; init; } = """catch (global::Npgsql.PostgresException __pg) when (__pg.SqlState == "23505")""";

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
            AccountStage = Read(nameof(AccountStage), Default.AccountStage),
            RequestFacts = Read(nameof(RequestFacts), Default.RequestFacts),
            Outcome = Read(nameof(Outcome), Default.Outcome),
            McpWire = Read(nameof(McpWire), Default.McpWire),
            McpArgs = Read(nameof(McpArgs), Default.McpArgs),
            McpArgumentValidation = Read(nameof(McpArgumentValidation), Default.McpArgumentValidation),
            Clearable = Read(nameof(Clearable), Default.Clearable),
            StrictNumeric = Read(nameof(StrictNumeric), Default.StrictNumeric),
            ProjectOfKinds = Read(nameof(ProjectOfKinds), Default.ProjectOfKinds),
            McpToolSpec = Read(nameof(McpToolSpec), Default.McpToolSpec),
            McpToolArgumentSpec = Read(nameof(McpToolArgumentSpec), Default.McpToolArgumentSpec),
            OutcomeErrorKind = Read(nameof(OutcomeErrorKind), Default.OutcomeErrorKind),
            ActorEnter = Optional(nameof(ActorEnter), Default.ActorEnter),
            UniqueViolationCatch = Optional(nameof(UniqueViolationCatch), Default.UniqueViolationCatch),
        };
    }
}
