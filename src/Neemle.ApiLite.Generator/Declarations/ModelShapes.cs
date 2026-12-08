using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class ModelShapes
{
    internal static bool Valid(
        ModelCandidate candidate, List<ModelCandidate> all, Compilation compilation, List<DeclarationProblem> problems)
    {
        var issues = Issues(candidate, all, compilation).ToList();
        var subject = "model '" + candidate.Model.Token + "'";
        problems.AddRange(issues.Select(i => DeclarationProblem.Of(
            DeclarationDiagnostics.HostMethod, candidate.Where, i.Member, subject, i.Text)));
        return issues.Count == 0;
    }

    private static IEnumerable<(string Member, string Text)> Issues(
        ModelCandidate candidate, List<ModelCandidate> all, Compilation compilation)
    {
        foreach (var issue in Pairing(candidate.Model)) yield return issue;
        foreach (var (member, name, shape) in Named(candidate, all, compilation))
        {
            if (name is null || shape is null) continue;
            var text = HostMethods.Check(compilation, candidate.Service, name, shape);
            if (text is not null) yield return (member, text);
        }
    }

    private static (string Member, string? Name, HostShape? Shape)[] Named(
        ModelCandidate candidate, List<ModelCandidate> all, Compilation compilation)
    {
        var methods = candidate.Model.Methods;
        var parent = all.FirstOrDefault(x => x.Model.Token == candidate.Model.Parent);
        return
        [
            ("Reach", methods.Reach, HostShapes.Reach(compilation, candidate.Id)),
            ("ParentOf", methods.ParentOf,
                parent is null ? null : HostShapes.ParentOf(compilation, candidate.Id, parent.Id)),
            ("Permission", methods.Permission, HostShapes.Permission(compilation, candidate.Id)),
            ("Resolve", methods.Resolve, HostShapes.Resolve(compilation, candidate.Id)),
        ];
    }

    private static IEnumerable<(string Member, string Text)> Pairing(ModelDeclaration model)
    {
        if (model.Parent is not null && model.Methods.ParentOf is null)
            yield return ("Parent", "Parent is declared without ParentOf, so no parent id can be found");
        if (model.Parent is null && model.Methods.ParentOf is not null)
            yield return ("ParentOf", "ParentOf is declared without Parent, so it names no parent model");
        if (model.Parent is not null && model.Methods.Permission is not null)
            yield return ("Permission", "Permission is asked of the root model of a chain; this model has a Parent");
    }
}
