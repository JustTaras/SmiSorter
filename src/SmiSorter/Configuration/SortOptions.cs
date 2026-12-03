namespace SmiSorter.Configuration;

public sealed class SortOptions
{
    public required string InputPath { get; init; }
    public required string OutputPath { get; init; }
    public string? TempDirectory { get; init; }
    public int MemoryLimitMb { get; init; } = 1024;
    public int MergeFanIn { get; init; } = 32;
}
