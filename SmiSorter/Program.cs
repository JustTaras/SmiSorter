using System.Globalization;
using System.Text;

namespace SmiSorter;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            var options = Options.Parse(args);
            if (options.ShowHelp)
            {
                Options.PrintHelp();
                return 0;
            }

            var sorter = new ExternalSorter(options);
            sorter.Run();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ERROR: {ex.Message}");
            return 1;
        }
    }
}

internal sealed record Options(
    string InputPath,
    string OutputPath,
    long MemoryMb,
    int FanIn,
    bool Descending,
    bool Overwrite,
    bool ShowHelp)
{
    public static Options Parse(string[] args)
    {
        if (args.Length == 0 || args.Contains("--help") || args.Contains("-h"))
            return new Options("", "", 1024, 64, false, false, true);

        string? input = null;
        string? output = null;
        long memory = 1024;
        int fanIn = 64;
        bool descending = false;
        bool overwrite = false;

        for (int i = 0; i < args.Length; i++)
        {
            string NextValue()
            {
                if (++i >= args.Length) throw new ArgumentException($"Missing value after {args[i - 1]}");
                return args[i];
            }

            switch (args[i])
            {
                case "--input": input = NextValue(); break;
                case "--output": output = NextValue(); break;
                case "--memory-mb":
                    if (!long.TryParse(NextValue(), out memory) || memory < 64)
                        throw new ArgumentException("--memory-mb must be an integer >= 64.");
                    break;
                case "--fanin":
                    if (!int.TryParse(NextValue(), out fanIn) || fanIn < 2 || fanIn > 256)
                        throw new ArgumentException("--fanin must be between 2 and 256.");
                    break;
                case "--order":
                    string order = NextValue();
                    if (order.Equals("asc", StringComparison.OrdinalIgnoreCase)) descending = false;
                    else if (order.Equals("desc", StringComparison.OrdinalIgnoreCase)) descending = true;
                    else throw new ArgumentException("--order must be asc or desc.");
                    break;
                case "--overwrite": overwrite = true; break;
                default: throw new ArgumentException($"Unknown argument: {args[i]}");
            }
        }

        if (string.IsNullOrWhiteSpace(input) || string.IsNullOrWhiteSpace(output))
            throw new ArgumentException("Both --input and --output are required. Use --help for usage.");

        input = Path.GetFullPath(input);
        output = Path.GetFullPath(output);
        if (!File.Exists(input)) throw new FileNotFoundException("Input file was not found.", input);
        if (string.Equals(input, output, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new ArgumentException("Input and output paths must be different.");
        if (File.Exists(output) && !overwrite)
            throw new IOException($"Output already exists: {output}. Use --overwrite to replace it.");

        return new Options(input, output, memory, fanIn, descending, overwrite, false);
    }

    public static void PrintHelp()
    {
        Console.WriteLine("SMI External Sorter (.NET 8)");
        Console.WriteLine("Sorts tab-separated: SMILES<TAB>ID<TAB>VALUE by numeric VALUE.");
        Console.WriteLine();
        Console.WriteLine("Usage:");
        Console.WriteLine("  SmiSorter --input input.smi --output sorted.smi [options]");
        Console.WriteLine();
        Console.WriteLine("Options:");
        Console.WriteLine("  --memory-mb N   Approximate RAM budget for a sort chunk (default 1024; min 64)");
        Console.WriteLine("  --order asc|desc (default asc)");
        Console.WriteLine("  --fanin N       Maximum simultaneously merged runs (default 64; 2..256)");
        Console.WriteLine("  --overwrite     Replace an existing output file");
        Console.WriteLine("  --help          Show this help");
        Console.WriteLine();
        Console.WriteLine("Example:");
        Console.WriteLine("  SmiSorter --input data.smi --output data_sorted.smi --memory-mb 1024 --order asc");
    }
}

internal sealed class ExternalSorter
{
    // Only 60% of the configured budget is used for the estimated chunk payload,
    // leaving room for the runtime, buffers, sorting and temporary allocations.
    private const double MemorySafetyFactor = 0.60;
    private const int IoBufferSize = 1024 * 1024;
    private readonly Options _options;
    private readonly string _tempDirectory;
    private long _lineNumber;
    private long _rowsWritten;

    public ExternalSorter(Options options)
    {
        _options = options;
        _tempDirectory = options.OutputPath + ".sorttmp-" + Guid.NewGuid().ToString("N");
    }

    public void Run()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_options.OutputPath)!);
        Directory.CreateDirectory(_tempDirectory);
        string partialOutput = _options.OutputPath + ".partial-" + Guid.NewGuid().ToString("N");

        try
        {
            Console.WriteLine($"Input:  {_options.InputPath}");
            Console.WriteLine($"Output: {_options.OutputPath}");
            Console.WriteLine($"Sort:   VALUE {(_options.Descending ? "descending" : "ascending")}");
            Console.WriteLine($"RAM budget: {_options.MemoryMb} MiB (conservative chunk estimate)");

            List<string> runs = CreateSortedRuns();
            Console.WriteLine($"Initial sorted runs: {runs.Count}");
            runs = ReduceRunCount(runs);
            WriteFinalOutput(runs, partialOutput);

            File.Move(partialOutput, _options.OutputPath, _options.Overwrite);
            Directory.Delete(_tempDirectory, recursive: true);
            Console.WriteLine($"Done. Rows written: {_rowsWritten:N0}");
            Console.WriteLine($"Result: {_options.OutputPath}");
        }
        catch
        {
            if (File.Exists(partialOutput)) File.Delete(partialOutput);
            Console.Error.WriteLine($"Temporary data was retained for inspection: {_tempDirectory}");
            throw;
        }
    }

    private List<string> CreateSortedRuns()
    {
        var runs = new List<string>();
        var chunk = new List<Record>();
        long estimatedBytes = 0;
        long budgetBytes = checked((long)(_options.MemoryMb * 1024L * 1024L * MemorySafetyFactor));

        using var reader = new StreamReader(_options.InputPath, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true, IoBufferSize);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            _lineNumber++;
            if (line.Length == 0) throw new InvalidDataException($"Empty line at input row {_lineNumber}.");

            Record record = ParseLine(line, _lineNumber);
            chunk.Add(record);
            estimatedBytes += (2L * line.Length) + 256; // conservative estimate for string + record + list slot

            if (estimatedBytes >= budgetBytes)
            {
                runs.Add(WriteSortedRun(chunk, runs.Count));
                chunk.Clear();
                estimatedBytes = 0;
                PrintProgress("Read and sorted", _lineNumber);
            }
        }

        if (chunk.Count > 0) runs.Add(WriteSortedRun(chunk, runs.Count));
        if (_lineNumber == 0) throw new InvalidDataException("Input file is empty.");
        Console.WriteLine($"Read {_lineNumber:N0} rows.");
        return runs;
    }

    private static Record ParseLine(string line, long ordinal)
    {
        int firstTab = line.IndexOf('\t');
        int secondTab = firstTab < 0 ? -1 : line.IndexOf('\t', firstTab + 1);
        if (firstTab <= 0 || secondTab <= firstTab + 1 || secondTab == line.Length - 1 || line.IndexOf('\t', secondTab + 1) >= 0)
            throw new InvalidDataException($"Invalid row format at line {ordinal}. Expected exactly 3 tab-separated columns.");

        string valueText = line[(secondTab + 1)..];
        if (!decimal.TryParse(valueText, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal value))
            throw new InvalidDataException($"Invalid numeric VALUE at line {ordinal}: '{valueText}'.");

        return new Record(value, ordinal, line);
    }

    private string WriteSortedRun(List<Record> chunk, int runNumber)
    {
        chunk.Sort((a, b) => CompareRecords(a, b, _options.Descending));
        string path = Path.Combine(_tempDirectory, $"run_{runNumber:D6}.bin");
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, IoBufferSize, FileOptions.SequentialScan);
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: false);
        foreach (Record record in chunk) WriteRecord(writer, record);
        Console.WriteLine($"Created {Path.GetFileName(path)} ({chunk.Count:N0} rows)");
        return path;
    }

    private List<string> ReduceRunCount(List<string> runs)
    {
        int pass = 1;
        while (runs.Count > _options.FanIn)
        {
            Console.WriteLine($"Merge pass {pass}: {runs.Count} runs...");
            var nextRuns = new List<string>();
            for (int start = 0; start < runs.Count; start += _options.FanIn)
            {
                List<string> group = runs.Skip(start).Take(_options.FanIn).ToList();
                string mergedPath = Path.Combine(_tempDirectory, $"merge_{pass:D3}_{nextRuns.Count:D6}.bin");
                MergeBinaryRuns(group, mergedPath);
                nextRuns.Add(mergedPath);
                foreach (string oldPath in group) File.Delete(oldPath);
            }
            runs = nextRuns;
            pass++;
        }
        return runs;
    }

    private void MergeBinaryRuns(IReadOnlyList<string> paths, string outputPath)
    {
        var readers = new List<BinaryReader>(paths.Count);
        try
        {
            var queue = new PriorityQueue<RunHead, SortKey>();
            foreach (string path in paths)
            {
                var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, IoBufferSize, FileOptions.SequentialScan);
                var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: false);
                readers.Add(reader);
                if (TryReadRecord(reader, out Record first)) queue.Enqueue(new RunHead(reader, first), SortKey.From(first, _options.Descending));
            }

            using var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, IoBufferSize, FileOptions.SequentialScan);
            using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: false);
            while (queue.TryDequeue(out RunHead? head, out _))
            {
                WriteRecord(writer, head.Record);
                if (TryReadRecord(head.Reader, out Record next))
                    queue.Enqueue(new RunHead(head.Reader, next), SortKey.From(next, _options.Descending));
            }
        }
        finally
        {
            foreach (BinaryReader reader in readers) reader.Dispose();
        }
    }

    private void WriteFinalOutput(IReadOnlyList<string> runs, string outputPath)
    {
        Console.WriteLine("Writing final text file...");
        var readers = new List<BinaryReader>(runs.Count);
        try
        {
            var queue = new PriorityQueue<RunHead, SortKey>();
            foreach (string path in runs)
            {
                var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, IoBufferSize, FileOptions.SequentialScan);
                var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: false);
                readers.Add(reader);
                if (TryReadRecord(reader, out Record first)) queue.Enqueue(new RunHead(reader, first), SortKey.From(first, _options.Descending));
            }

            using var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, IoBufferSize, FileOptions.SequentialScan);
            using var writer = new StreamWriter(output, new UTF8Encoding(false), IoBufferSize);
            while (queue.TryDequeue(out RunHead? head, out _))
            {
                writer.WriteLine(head.Record.Line);
                _rowsWritten++;
                if (TryReadRecord(head.Reader, out Record next))
                    queue.Enqueue(new RunHead(head.Reader, next), SortKey.From(next, _options.Descending));
                if (_rowsWritten % 1_000_000 == 0) PrintProgress("Merged", _rowsWritten);
            }
        }
        finally
        {
            foreach (BinaryReader reader in readers) reader.Dispose();
        }
    }

    private static bool TryReadRecord(BinaryReader reader, out Record record)
    {
        if (reader.BaseStream.Position >= reader.BaseStream.Length)
        {
            record = default;
            return false;
        }
        double value = reader.ReadDouble();
        long ordinal = reader.ReadInt64();
        string line = reader.ReadString();
        record = new Record(value, ordinal, line);
        return true;
    }

    private static void WriteRecord(BinaryWriter writer, Record record)
    {
        writer.Write(record.Value);
        writer.Write(record.Ordinal);
        writer.Write(record.Line);
    }

    private static int CompareRecords(Record a, Record b, bool descending)
    {
        int byValue = a.Value.CompareTo(b.Value);
        if (descending) byValue = -byValue;
        return byValue != 0 ? byValue : a.Ordinal.CompareTo(b.Ordinal);
    }

    private void PrintProgress(string label, long rows)
    {
        Console.WriteLine($"{label}: {rows:N0} rows...");
    }

    private readonly record struct Record(decimal Value, long Ordinal, string Line);
    private sealed record RunHead(BinaryReader Reader, Record Record);

    private readonly record struct SortKey(decimal Value, long Ordinal) : IComparable<SortKey>
    {
        public static SortKey From(Record record, bool descending) =>
            new(descending ? -record.Value : record.Value, record.Ordinal);

        public int CompareTo(SortKey other)
        {
            int byValue = Value.CompareTo(other.Value);
            return byValue != 0 ? byValue : Ordinal.CompareTo(other.Ordinal);
        }
    }
}
