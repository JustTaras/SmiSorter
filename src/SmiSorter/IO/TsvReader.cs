using System.Globalization;
using SmiSorter.Core;

namespace SmiSorter.IO;

public sealed class TsvReader : IDisposable
{
    private readonly StreamReader _reader;
    private long _lineNumber;

    public TsvReader(string path)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 1 << 20, options: FileOptions.SequentialScan);
        _reader = new StreamReader(stream, detectEncodingFromByteOrderMarks: true);
    }

    public bool TryRead(out SortRecord? record)
    {
        string? line = _reader.ReadLine();
        if (line is null)
        {
            record = null;
            return false;
        }

        _lineNumber++;
        int firstTab = line.IndexOf('\t');
        int secondTab = firstTab < 0 ? -1 : line.IndexOf('\t', firstTab + 1);
        if (firstTab < 0 || secondTab < 0 || secondTab == line.Length - 1)
            throw new InvalidDataException($"Invalid TSV row at line {_lineNumber}: expected at least 3 tab-separated columns.");

        ReadOnlySpan<char> keyText = line.AsSpan(secondTab + 1);
        int nextTab = keyText.IndexOf('\t');
        if (nextTab >= 0) keyText = keyText[..nextTab];

        if (!decimal.TryParse(keyText, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal key))
            throw new InvalidDataException($"Invalid numeric sort key in column 3 at line {_lineNumber}: '{keyText.ToString()}'. Expected invariant-culture number, e.g. -22.9931.");

        record = new SortRecord(line, key, _lineNumber - 1);
        return true;
    }

    public void Dispose() => _reader.Dispose();
}
