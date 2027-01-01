using System;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

// Where the statements that read a caller's arguments take their values from, and where a refusal goes. REST's own is
// EndpointEmit.Rest.
//   Route    the sent text of a route token, "" when none was sent
//   Gated    the id a model gate holds for the route token it hooks, which is read from no sent text here
//   Query    the query values: indexed by name, an absent name giving no text, and asked through TryGetValue, as
//            IQueryCollection answers, which also matches a name without case
//   Caller   what is known of who called: User, the identifier as text, and Pat, what a [CurrentPat] parameter is
//            handed
//   Refuse   the statements that answer a refusal's text and leave the method
internal sealed record ArgumentSource(
    Func<string, CsExpression> Route, Func<ModelHookPlan, CsExpression> Gated, CsExpression Query,
    ArgumentSource.CallerValues Caller, ArgumentSource.Refusal Refuse)
{
    internal sealed record CallerValues(CsExpression User, CsExpression Pat);

    internal delegate CsStatement[] Refusal(string text);
}
