namespace SmiSorter.Core;

/// <summary>A complete original TSV line plus its parsed third-column sort key.</summary>
public sealed record SortRecord(string Line, decimal Key, long Sequence);
