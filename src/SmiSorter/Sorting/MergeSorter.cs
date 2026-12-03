using SmiSorter.Core;
using SmiSorter.IO;

namespace SmiSorter.Sorting;

public sealed class MergeSorter
{
    private readonly int _fanIn;
    public MergeSorter(int fanIn) => _fanIn = Math.Clamp(fanIn, 2, 128);

    public string MergeToText(List<string> runs, string outputTempPath, CancellationToken cancellationToken = default)
    {
        List<string> current = runs;
        int pass = 0;
        while (current.Count > _fanIn)
        {
            var next = new List<string>();
            for (int i = 0; i < current.Count; i += _fanIn)
            {
                cancellationToken.ThrowIfCancellationRequested();
                List<string> group = current.Skip(i).Take(_fanIn).ToList();
                string merged = Path.Combine(Path.GetDirectoryName(outputTempPath)!, $"merge_{pass}_{next.Count:D8}.bin");
                MergeGroupToBinary(group, merged, cancellationToken);
                foreach (string old in group) File.Delete(old);
                next.Add(merged);
            }
            current = next;
            pass++;
        }

        WriteFinalText(current, outputTempPath, cancellationToken);
        foreach (string run in current) File.Delete(run);
        return outputTempPath;
    }

    private static void MergeGroupToBinary(List<string> paths, string output, CancellationToken token)
    {
        using var outputStream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20, FileOptions.SequentialScan);
        using var writer = new BinaryWriter(outputStream);
        Merge(paths, (record) => RunFile.Write(writer, record), token);
    }

    private static void WriteFinalText(List<string> paths, string output, CancellationToken token)
    {
        using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20, FileOptions.SequentialScan);
        using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false), 1 << 20);
        Merge(paths, record => writer.WriteLine(record.Line), token);
    }

    private static void Merge(List<string> paths, Action<SortRecord> emit, CancellationToken token)
    {
        var readers = new List<BinaryReader>(paths.Count);
        var queue = new PriorityQueue<(int ReaderIndex, SortRecord Record), (decimal Key, long Sequence)>();
        try
        {
            for (int i = 0; i < paths.Count; i++)
            {
                var stream = new FileStream(paths[i], FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
                var reader = new BinaryReader(stream);
                readers.Add(reader);
                if (RunFile.TryRead(reader, out SortRecord? record))
                    queue.Enqueue((i, record!), (record!.Key, record.Sequence));
            }

            while (queue.TryDequeue(out var item, out _))
            {
                token.ThrowIfCancellationRequested();
                emit(item.Record);
                if (RunFile.TryRead(readers[item.ReaderIndex], out SortRecord? next))
                    queue.Enqueue((item.ReaderIndex, next!), (next!.Key, next.Sequence));
            }
        }
        finally
        {
            foreach (BinaryReader reader in readers) reader.Dispose();
        }
    }
}
