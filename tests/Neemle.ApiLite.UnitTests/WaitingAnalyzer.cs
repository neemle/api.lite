using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Neemle.ApiLite.Tests;

// An analyzer whose one compilation action does nothing but wait, up to `wait`, for the cancellation it is given: it
// stands for a walk that does not end, and lets a test see whether the deadline of PeerTestDoubles.Analyze reaches it.
// Used directly, never discovered: it needs no DiagnosticAnalyzer attribute (RS1001).
#pragma warning disable RS1001
internal sealed class WaitingAnalyzer(TimeSpan wait) : DiagnosticAnalyzer
{
#pragma warning disable RS2008
    private static readonly DiagnosticDescriptor Rule =
        new("WAIT001", "waits", "waits", "Test", DiagnosticSeverity.Warning, isEnabledByDefault: true);
#pragma warning restore RS2008

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterCompilationAction(c => c.CancellationToken.WaitHandle.WaitOne(wait));
    }
}
#pragma warning restore RS1001
