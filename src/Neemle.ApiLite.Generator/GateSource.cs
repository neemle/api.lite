using System;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal sealed record GateSource(
    GateSource.CallerValues Caller, GateSource.IdValues Ids, Func<string, CsExpression> Service,
    Func<string, CsExpression> Facts)
{
    internal sealed record CallerValues(CsExpression Actor, CsExpression User, CsExpression Authorizer);

    internal sealed record IdValues(
        Func<ModelDeclaration, CsExpression> Asked, Func<ModelDeclaration, string> Access,
        Func<ModelDeclaration, string> Parent, Func<string, CsExpression, CsExpression> Found, bool ParentsDeclared);
}
