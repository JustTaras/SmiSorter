using SmiSorter.Configuration;
using SmiSorter.Sorting;

namespace SmiSorter.Core;

public sealed class ExternalSortEngine
{
    public void Sort(SortOptions options, CancellationToken cancellationToken = default)
    {
        string input = Path.GetFullPath(options.InputPath);
        string output = Path.GetFullPath(options.OutputPath);
        if (!File.Exists(input)) throw new FileNotFoundException("Input file was not found.", input);
        if (string.Equals(input, output, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Input and output paths must be different.");
        if (options.MemoryLimitMb < 64) throw new ArgumentOutOfRangeException(nameof(options.MemoryLimitMb), "Memory limit must be at least 64 MB.");

        string outputDirectory = Path.GetDirectoryName(output)!;
        Directory.CreateDirectory(outputDirectory);
        string tempRoot = options.TempDirectory is null ? Path.Combine(outputDirectory, ".smisorter-temp") : Path.GetFullPath(options.TempDirectory);
        Directory.CreateDirectory(tempRoot);
        string workDirectory = Path.Combine(tempRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workDirectory);
        string outputTemp = Path.Combine(outputDirectory, $".{Path.GetFileName(output)}.{Guid.NewGuid():N}.tmp");
        bool success = false;

        try
        {
            Console.WriteLine("[1/2] Creating sorted runs...");
            var chunkSorter = new ChunkSorter();
            List<string> runs = chunkSorter.CreateRuns(input, workDirectory, options.MemoryLimitMb, cancellationToken);
            Console.WriteLine($"Created {runs.Count:N0} sorted run(s).");

            Console.WriteLine("[2/2] Merging runs...");
            if (runs.Count == 0)
            {
                using var empty = new FileStream(outputTemp, FileMode.CreateNew, FileAccess.Write);
            }
            else
            {
                new MergeSorter(options.MergeFanIn).MergeToText(runs, outputTemp, cancellationToken);
            }

            File.Move(outputTemp, output, overwrite: true);
            success = true;
            Console.WriteLine($"Completed: {output}");
        }
        finally
        {
            if (File.Exists(outputTemp)) File.Delete(outputTemp);
            if (success && Directory.Exists(workDirectory)) Directory.Delete(workDirectory, recursive: true);
            if (success && Directory.Exists(tempRoot) && !Directory.EnumerateFileSystemEntries(tempRoot).Any()) Directory.Delete(tempRoot);
            if (!success) Console.WriteLine($"Temporary files retained for diagnostics: {workDirectory}");
        }
    }
}
