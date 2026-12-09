using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Neemle.ApiLite.Generator;

internal static class ModelGraph
{
    internal static List<ModelCandidate> Settle(
        List<ModelCandidate> all, Compilation compilation, List<DeclarationProblem> problems)
    {
        var declared = all.Select(c => c.Model.Token).ToHashSet(StringComparer.Ordinal);
        var order = Tokened(all, problems)
            .Where(c => ReadableId(c, problems))
            .Where(c => KnownParent(c, declared, problems))
            .Where(c => ModelShapes.Valid(c, all, compilation, problems))
            .ToList();
        var alive = order.ToDictionary(c => c.Model.Token, StringComparer.Ordinal);
        DropCycles(order, alive, problems);
        DropOrphans(alive);
        return order.Where(c => alive.ContainsKey(c.Model.Token)).ToList();
    }

    private static List<ModelCandidate> Tokened(List<ModelCandidate> all, List<DeclarationProblem> problems)
    {
        var bad = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in all.GroupBy(c => c.Model.Token, StringComparer.Ordinal))
            if (TokenProblem(group.ToList()) is { } problem)
            {
                bad.Add(group.Key);
                problems.Add(problem);
            }

        return all.Where(c => !bad.Contains(c.Model.Token)).ToList();
    }

    private static DeclarationProblem? TokenProblem(List<ModelCandidate> members)
    {
        var token = members[0].Model.Token;
        if (members.Count == 1)
            return IsIdentifier(token) ? null : BadToken(members[0], "is not an identifier");
        return members.Skip(1).All(m => m.Model == members[0].Model)
            ? DeclarationProblem.Of(
                DeclarationDiagnostics.DuplicateDeclaration, members[1].Where, "model", token, "ApiLiteModel")
            : BadToken(members[1], "is shared by two different models");
    }

    private static bool IsIdentifier(string token) =>
        SyntaxFacts.IsValidIdentifier(token) && SyntaxFacts.GetKeywordKind(token) == SyntaxKind.None;

    private static DeclarationProblem BadToken(ModelCandidate candidate, string reason) =>
        DeclarationProblem.Of(DeclarationDiagnostics.ModelToken, candidate.Where, candidate.Model.Token, reason);

    private static bool ReadableId(ModelCandidate candidate, List<DeclarationProblem> problems)
    {
        if (candidate.Id.SpecialType is SpecialType.System_String or SpecialType.System_Int32 or SpecialType.System_Int64
            || candidate.Id.ToDisplayString() == "System.Guid")
            return true;
        problems.Add(BadToken(candidate, "has the id type '" + DeclaredTypes.Short(candidate.Id)
            + "', which the generators read only as Guid, string, int or long"));
        return false;
    }

    private static bool KnownParent(
        ModelCandidate candidate, HashSet<string> declared, List<DeclarationProblem> problems)
    {
        if (candidate.Model.Parent is not { } parent || declared.Contains(parent)) return true;
        var subject = "The Parent of model '" + candidate.Model.Token + "'";
        problems.Add(DeclarationProblem.Of(DeclarationDiagnostics.UnknownModel, candidate.Where, subject, parent));
        return false;
    }

    private static void DropCycles(
        List<ModelCandidate> order, Dictionary<string, ModelCandidate> alive, List<DeclarationProblem> problems)
    {
        var done = new HashSet<string>(StringComparer.Ordinal);
        foreach (var candidate in order)
        {
            var path = Walk(candidate.Model.Token, alive, done);
            done.UnionWith(path);
            if (path.Count == 0) continue;
            var next = alive[path[^1]].Model.Parent;
            var start = next is null ? -1 : path.IndexOf(next);
            if (start >= 0) Cycle(path.GetRange(start, path.Count - start), alive, problems);
        }
    }

    private static List<string> Walk(string start, Dictionary<string, ModelCandidate> alive, HashSet<string> done)
    {
        var path = new List<string>();
        for (string? at = start; at is not null && alive.ContainsKey(at) && !done.Contains(at) && !path.Contains(at);
             at = alive[at].Model.Parent)
            path.Add(at);
        return path;
    }

    private static void Cycle(
        List<string> members, Dictionary<string, ModelCandidate> alive, List<DeclarationProblem> problems)
    {
        var text = string.Join(" -> ", members.Append(members[0]));
        problems.Add(DeclarationProblem.Of(DeclarationDiagnostics.ParentCycle, alive[members[0]].Where, text));
        foreach (var member in members) alive.Remove(member);
    }

    private static void DropOrphans(Dictionary<string, ModelCandidate> alive)
    {
        for (var orphans = Orphans(alive); orphans.Count > 0; orphans = Orphans(alive))
            foreach (var token in orphans) alive.Remove(token);
    }

    private static List<string> Orphans(Dictionary<string, ModelCandidate> alive) =>
        alive.Where(p => p.Value.Model.Parent is { } parent && !alive.ContainsKey(parent)).Select(p => p.Key).ToList();
}
