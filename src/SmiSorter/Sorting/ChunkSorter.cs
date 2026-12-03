using SmiSorter.Core;
using SmiSorter.IO;

namespace SmiSorter.Sorting;

public sealed class ChunkSorter
{
    // Reserve headroom for the CLR, buffers, list capacity and temporary allocations.
    private const double RecordBudgetFraction = 0.65;
    private const long PerRecordOverheadEstimate = 160;

    public List<string> CreateRuns(string inputPath, string tempDirectory, int memoryLimitMb,
        CancellationToken cancellationToken = default)
    {
        long recordBudget = checked((long)memoryLimitMb * 1024 * 1024);
        recordBudget = (long)(recordBudget * RecordBudgetFraction);
        var paths = new List<string>();
        var chunk = new List<SortRecord>();
        long estimatedBytes = 0;
        long runNumber = 0;

        using var reader = new TsvReader(inputPath);
        while (reader.TryRead(out SortRecord? record))
        {
            cancellationToken.ThrowIfCancellationRequested();
            long estimate = System.Text.Encoding.UTF8.GetByteCount(record!.Line) + PerRecordOverheadEstimate;
            if (chunk.Count > 0 && estimatedBytes + estimate > recordBudget)
            {
                paths.Add(WriteRun(chunk, tempDirectory, ++runNumber));
                chunk.Clear();
                estimatedBytes = 0;
            }
            chunk.Add(record);
            estimatedBytes += estimate;
        }

        if (chunk.Count > 0)
            paths.Add(WriteRun(chunk, tempDirectory, ++runNumber));

        return paths;
    }

    private static string WriteRun(List<SortRecord> records, string directory, long number)
    {
        records.Sort(RecordComparer.Instance);
        string path = Path.Combine(directory, $"run_{number:D8}.bin");
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            1 << 20, FileOptions.SequentialScan);
        using var writer = new BinaryWriter(stream);
        foreach (SortRecord record in records) RunFile.Write(writer, record);
        return path;
    }
}
