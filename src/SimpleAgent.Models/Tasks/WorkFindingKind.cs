namespace SimpleAgent.Hosting;

/// <summary>Classifies findings that require distinct workflow or read-repair behavior.</summary>
internal enum WorkFindingKind
{
    Repair,
    Accept,
    Conflict,
    InputMismatch,
    InvalidRows,
    MissingCandidate,
    InvalidOperand
}
