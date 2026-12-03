using SmiSorter.Configuration;
using SmiSorter.Core;

static string? GetArg(string[] args, string name)
{
    for (int i = 0; i < args.Length - 1; i++)
        if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
    return null;
}

if (args.Length == 0 || args.Contains("--help", StringComparer.OrdinalIgnoreCase))
{
    Console.WriteLine("SmiSorter - external stable merge sort for TSV files (numeric third column)");
    Console.WriteLine("Usage: SmiSorter --input <file.tsv> --output <sorted.tsv> [--memory-mb 1024] [--temp-dir <directory>] [--fan-in 32]");
    return;
}

string? input = GetArg(args, "--input");
string? output = GetArg(args, "--output");
if (string.IsNullOrWhiteSpace(input) || string.IsNullOrWhiteSpace(output))
{
    Console.Error.WriteLine("ERROR: --input and --output are required. Use --help for usage.");
    Environment.ExitCode = 2;
    return;
}

int memoryMb = int.TryParse(GetArg(args, "--memory-mb"), out int parsedMemory) ? parsedMemory : 1024;
int fanIn = int.TryParse(GetArg(args, "--fan-in"), out int parsedFanIn) ? parsedFanIn : 32;
string? tempDirectory = GetArg(args, "--temp-dir");

try
{
    var options = new SortOptions
    {
        InputPath = input,
        OutputPath = output,
        MemoryLimitMb = memoryMb,
        MergeFanIn = fanIn,
        TempDirectory = tempDirectory
    };
    new ExternalSortEngine().Sort(options);
}
catch (Exception ex)
{
    Console.Error.WriteLine($"ERROR: {ex.Message}");
    Environment.ExitCode = 1;
}
