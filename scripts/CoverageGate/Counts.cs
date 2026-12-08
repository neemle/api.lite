namespace CoverageGate;

// The measured items of one assembly: lines, branch conditions and methods, each as valid and hit.
internal sealed record Counts(int Lines, int LinesHit, int Branches, int BranchesHit, int Methods, int MethodsHit);
