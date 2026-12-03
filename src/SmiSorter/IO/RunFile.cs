using System.Text;
using SmiSorter.Core;

namespace SmiSorter.IO;

/// <summary>Binary temporary-run format: sequence, decimal key, UTF-8 line length, UTF-8 line.</summary>
public static class RunFile
{
    public static void Write(BinaryWriter writer, SortRecord record)
    {
        writer.Write(record.Sequence);
        writer.Write(record.Key);
        byte[] bytes = Encoding.UTF8.GetBytes(record.Line);
        writer.Write(bytes.Length);
        writer.Write(bytes);
    }

    public static bool TryRead(BinaryReader reader, out SortRecord? record)
    {
        if (reader.BaseStream.Position >= reader.BaseStream.Length)
        {
            record = null;
            return false;
        }

        long sequence = reader.ReadInt64();
        decimal key = reader.ReadDecimal();
        int length = reader.ReadInt32();
        if (length < 0 || length > reader.BaseStream.Length - reader.BaseStream.Position)
            throw new InvalidDataException("Corrupted temporary run file.");
        byte[] bytes = reader.ReadBytes(length);
        if (bytes.Length != length) throw new EndOfStreamException("Unexpected end of temporary run file.");
        record = new SortRecord(Encoding.UTF8.GetString(bytes), key, sequence);
        return true;
    }
}
