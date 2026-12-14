using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal sealed record ModelDeclarations(
    EquatableArray<ModelDeclaration> Models, EquatableArray<GateDeclaration> Gates, FactsDeclaration? Facts,
    AuditDeclaration? Audit, EquatableArray<DeclarationProblem> Problems, bool Bridged = false,
    WriteAuditDeclaration? WriteAudit = null)
{
    internal static ModelDeclarations Empty { get; } = new(
        EquatableArray<ModelDeclaration>.Empty, EquatableArray<GateDeclaration>.Empty, null, null,
        EquatableArray<DeclarationProblem>.Empty);

    internal static ModelDeclarations Read(Compilation compilation)
    {
        var problems = new List<DeclarationProblem>();
        var all = ModelReader.Read(compilation);
        var declared = all.Select(c => c.Model.Token).ToHashSet(StringComparer.Ordinal);
        var models = ModelGraph.Settle(all, compilation, problems);
        var gates = GateReader.Read(compilation, models, declared, problems);
        var facts = FactsReader.Read(compilation, models, problems);
        var audit = AuditReader.Read(compilation, models, problems);
        var writeAudit = WriteAuditReader.Read(compilation, models, problems);
        return new ModelDeclarations(
            models.Select(c => c.Model).ToImmutableArray(), gates.ToImmutableArray(), facts, audit,
            problems.ToImmutableArray(), WriteAudit: writeAudit);
    }

    internal ModelDeclaration? Find(string token) => Models.FirstOrDefault(m => m.Token == token);

    internal ModelDeclaration? RootOf(string token)
    {
        var at = Find(token);
        for (var steps = 0; at?.Parent is { } parent; steps++)
        {
            if (steps >= Models.Count) return null;
            at = Find(parent);
        }

        return at;
    }
}
