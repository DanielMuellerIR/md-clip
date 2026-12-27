using System.Buffers.Binary;
using System.Text;

namespace MdClip;

internal enum ClipboardCommand
{
    Prepare = 1,
    Replace,
    Cancel,
    Undo,
    Status,
    StopForSetup,
    UndoPreview,
    PreviewStatus,
}

internal sealed class ClipboardWire(Stream stream, CancellationToken cancellation = default)
{
    internal const int Version = 1;
    private readonly byte[] _word = new byte[8];

    internal void WriteInt(int value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(_word, value);
        Write(_word.AsMemory(0, 4));
    }

    internal int ReadInt()
    {
        Read(_word.AsMemory(0, 4));
        return BinaryPrimitives.ReadInt32LittleEndian(_word);
    }

    internal void WriteStamp(ClipboardStamp stamp)
    {
        WriteInt(unchecked((int)stamp.Sequence));
        BinaryPrimitives.WriteInt64LittleEndian(_word, stamp.Owner);
        Write(_word);
    }

    internal ClipboardStamp ReadStamp()
    {
        var sequence = unchecked((uint)ReadInt());
        Read(_word);
        return new ClipboardStamp(sequence, BinaryPrimitives.ReadInt64LittleEndian(_word));
    }

    internal void WriteText(string value) => WriteBytes(Encoding.UTF8.GetBytes(value));
    internal string ReadText(int maximum = 1024) => Encoding.UTF8.GetString(ReadBytes(maximum) ?? throw Invalid());

    internal void WriteBytes(byte[]? bytes)
    {
        WriteInt(bytes?.Length ?? -1);
        if (bytes is not null)
            Write(bytes);
    }

    internal byte[]? ReadBytes(int maximum)
    {
        var size = ReadInt();
        if (size == -1)
            return null;
        if (size < 0 || size > maximum)
            throw Invalid();
        var bytes = new byte[size];
        Read(bytes);
        return bytes;
    }

    internal void WriteEntries(IReadOnlyCollection<ClipboardEntry> entries)
    {
        WriteInt(entries.Count);
        foreach (var entry in entries)
        {
            WriteInt(checked((int)entry.Format));
            WriteBytes(entry.Bytes);
        }
    }

    internal ClipboardEntry[] ReadEntries(int remaining, int maxCount = ClipboardNative.MaxFormats)
    {
        int count = ReadInt();
        if (count < 0 || count > maxCount || remaining < 0)
            throw Invalid();
        var entries = new ClipboardEntry[count];
        for (int i = 0; i < count; i++)
        {
            var format = ReadInt();
            if (format <= 0 || format > ushort.MaxValue)
                throw Invalid();
            var bytes = ReadBytes(Math.Min(remaining, ClipboardNative.MaxBytes)) ?? throw Invalid();
            entries[i] = new ClipboardEntry((uint)format, bytes);
            remaining -= bytes.Length;
        }
        return entries;
    }

    internal void WriteError(ClipException error)
    {
        WriteInt(error.ExitCode);
        WriteText(error.Message);
    }

    internal void CheckResult()
    {
        var code = ReadInt();
        if (code != 0)
            ReadError(code);
    }

    internal void ReadError(int code) => throw new ClipException(code is 1 or 3 ? code : 1, ReadText());

    internal static InvalidDataException Invalid() => new("Ungültige Windows-Zwischenablageanfrage.");

    private void Read(Memory<byte> bytes)
    {
        if (cancellation.CanBeCanceled)
            stream.ReadExactlyAsync(bytes, cancellation).AsTask().GetAwaiter().GetResult();
        else
            stream.ReadExactly(bytes.Span);
    }

    private void Write(ReadOnlyMemory<byte> bytes)
    {
        if (cancellation.CanBeCanceled)
            stream.WriteAsync(bytes, cancellation).AsTask().GetAwaiter().GetResult();
        else
            stream.Write(bytes.Span);
    }
}
