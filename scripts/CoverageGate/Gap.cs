namespace CoverageGate;

// The gap a self-test plant puts into one assembly of a Cobertura report; None is a complete assembly.
internal enum Gap
{
    None,
    Line,
    Branch,
    Method,
    SecondMethod,
    SharedLine,
    Empty,
    NearLine,
    NearBranch,
    NearMethod,
}
