namespace SmiSorter.Core;

public sealed class RecordComparer : IComparer<SortRecord>
{
    public static RecordComparer Instance { get; } = new();

    public int Compare(SortRecord? x, SortRecord? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        int keyComparison = x.Key.CompareTo(y.Key);
        return keyComparison != 0 ? keyComparison : x.Sequence.CompareTo(y.Sequence);
    }
}
