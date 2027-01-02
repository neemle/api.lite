namespace Neemle.ApiLite.Tests;

internal static class ArgumentCases
{
    internal const string Guid = "22222222-2222-2222-2222-222222222222";

    private const string Values = "i=5&l=6000000000&d=1.5&f=0.25&m=2.5";

    private const string Others = "g=" + Guid + "&b=true&when=2026-01-02T03:04:05Z&day=2026-01-02&s=text";

    internal static ArgumentRequest Of(string action) => action switch
    {
        "RoutesController_Numbers" =>
            At(action, "routes/numbers/{i:int}/{l:long}/{d:double}/{f:float}/{m:decimal}").With(Values),
        "RoutesController_Others" => At(action, "routes/others/{g:guid}/{b:bool}/{when}/{day}/{s}").With(Others),
        "RoutesController_Named" => At(action, "routes/named/{name:required}/{tag}").With("name=n&tag=t"),
        "RoutesController_Optional" => At(action, "routes/optional/{id?}").With("id=one"),
        "RoutesController_Maybe" => At(action, "routes/maybe/{number:int?}").With("number=3"),
        "RoutesController_Files" => At(action, "routes/files/{**path}").With("path=a/b"),
        "RoutesController_Pages" => At(action, "routes/pages/{page:int=7}/{lang=en}").With("page=2&lang=uk"),
        "RoutesController_Kept" => At(action, "routes/kept/{**path:required}").With("path=a/b"),
        "RoutesController_Priced" => At(action, "routes/priced/{price:decimal?}").With("price=2.5"),
        "RoutesController_Loose" =>
            At(action, "routes/loose/{id}/{request}/{ct}/{error}").With("id=a&request=b&ct=c&error=d"),
        "QueriesController_Numbers" => At(action, "queries/numbers").With(Values),
        "QueriesController_Others" => At(action, "queries/others").With(Others),
        "QueriesController_Optional" =>
            At(action, "queries/optional").With("i=4&s=x&many=a&many=b&g=" + Guid + "&b=false"),
        "QueriesController_Later" =>
            At(action, "queries/later").With("l=1&d=2.5&f=3.5&m=4.5&when=2026-01-02T03:04:05"),
        "QueriesController_Defaulted" => At(action, "queries/defaulted").With("day=2026-01-02&page=9"),
        "QueriesController_Names" => At(action, "queries/names").With("request=r&ct=1&error=e"),
        _ => Constrained(action),
    };

    private static ArgumentRequest Constrained(string action) => action switch
    {
        "LimitsController_Numbers" => At(action, "limits/numbers").With("i=5&d=1.5&l=2&m=2.5&f=0.3"),
        "LimitsController_Texts" => At(action, "limits/texts")
            .With("kind=a&code=abc&reference=" + Guid + "&day=2026-01-02&tags=abc"),
        "LimitsController_Many" => At(action, "limits/many").With("many=x"),
        "LimitsController_Ranged" => At(action, "limits/ranged/{code}").With("code=abc"),
        "CallersController_Who" => At(action, "callers/who"),
        "CallersController_Subject" => At(action, "callers/subject/{id}").With("id=" + Guid + "&page=1"),
        "GuardedController_Free" => At(action, "guarded/free/{id}").With("id=" + Guid + "&size=3"),
        "GuardedController_Noted" =>
            At(action, "guarded/t/{tenantId}/n/{id}").With("tenantId=" + Guid + "&id=" + Guid + "&size=3"),
        "GuardedController_Tenanted" => At(action, "guarded/t/{tenantId}").With("tenantId=" + Guid + "&size=3"),
        "GuardedController_Viewed" =>
            At(action, "guarded/t/{tenantId}/v/{view}").With("tenantId=" + Guid + "&view=a&size=3"),
        _ => throw new InvalidOperationException("no case: " + action),
    };

    private static ArgumentRequest At(string action, string route) => new(action, "/api/v1/" + route);
}
