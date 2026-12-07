namespace PackCheck;

// What a record self-test needs: the record as written, the lines the check is meant to compare, and the check.
internal sealed record PlantTarget(
    string Code, string Path, string[] Lines, string[] Keys, Action<SourceRecord, List<string>> Check);
