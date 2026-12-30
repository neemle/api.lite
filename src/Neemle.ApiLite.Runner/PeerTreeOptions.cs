using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Runner;

// Marks the added trees as generated, as the compiler marks a generator's output whatever its name: the project's
// nullable context does not reach them unless the text enables it.
internal sealed class PeerTreeOptions(IReadOnlySet<string> added) : SyntaxTreeOptionsProvider
{
    public override GeneratedKind IsGenerated(SyntaxTree tree, CancellationToken cancellationToken) =>
        added.Contains(tree.FilePath) ? GeneratedKind.MarkedGenerated : GeneratedKind.Unknown;

    public override bool TryGetDiagnosticValue(
        SyntaxTree tree, string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic severity)
    {
        severity = ReportDiagnostic.Default;
        return false;
    }

    public override bool TryGetGlobalDiagnosticValue(
        string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic severity)
    {
        severity = ReportDiagnostic.Default;
        return false;
    }
}
