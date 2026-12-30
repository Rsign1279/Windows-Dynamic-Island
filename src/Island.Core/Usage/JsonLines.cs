using System.Buffers;

namespace Island.Core.Usage;

/// <summary>Bounded-memory access to JSONL files that another process may be appending to.</summary>
internal static class JsonLines
{
    /// <summary>Longer lines are skipped. Sessions can embed images, so this is generous.</summary>
    private const int MaxLine = 32 * 1024 * 1024;

    /// <summary>
    /// Passes each complete line after <paramref name="offset"/> to <paramref name="onLine"/> and returns the
    /// offset to continue from. A trailing line without a newline is still being written, so it is left for next time.
    /// </summary>
    public static long ReadFrom(string path, long offset, Action<ReadOnlyMemory<byte>> onLine, CancellationToken ct)
    {
        using var file = Open(path);
        if (file.Length < offset) offset = 0; // truncated or replaced
        file.Position = offset;
        var buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
        try
        {
            int kept = 0;          // bytes of an unfinished line at the start of the buffer
            long discarded = 0;    // bytes already dropped from an oversized line
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                int read = file.Read(buffer, kept, buffer.Length - kept);
                if (read == 0) return offset;
                int end = kept + read, start = 0;
                for (int from = kept; buffer.AsSpan(from, end - from).IndexOf((byte)'\n') is >= 0 and var i; from = start)
                {
                    int newline = from + i;
                    if (discarded == 0 && newline > start) onLine(buffer.AsMemory(start, newline - start));
                    offset += discarded + newline + 1 - start;
                    discarded = 0;
                    start = newline + 1;
                }
                kept = end - start;
                if (kept >= MaxLine || (discarded > 0 && kept > 0))
                {
                    discarded += kept;
                    kept = 0;
                }
                else if (start > 0)
                {
                    buffer.AsSpan(start, kept).CopyTo(buffer);
                }
                else if (kept == buffer.Length)
                {
                    var larger = ArrayPool<byte>.Shared.Rent(buffer.Length * 2);
                    buffer.AsSpan(0, kept).CopyTo(larger);
                    ArrayPool<byte>.Shared.Return(buffer);
                    buffer = larger;
                }
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    /// <summary>
    /// Passes lines to <paramref name="onLine"/> from the last one backwards until it returns true,
    /// looking at no more than <paramref name="maxBytes"/> from the end of the file.
    /// </summary>
    public static void ReadBackwards(string path, int maxBytes, Func<ReadOnlyMemory<byte>, bool> onLine, CancellationToken ct)
    {
        using var file = Open(path);
        long length = file.Length;
        // An unfinished last line is passed too; it fails to parse and is ignored.
        for (long size = 256 * 1024, seen = 0; ; size *= 4)
        {
            ct.ThrowIfCancellationRequested();
            size = Math.Min(Math.Min(size, maxBytes), length);
            var buffer = new byte[size];
            file.Position = length - size;
            file.ReadExactly(buffer);
            // Lines that end inside the part already seen were passed on in the previous round.
            int end = (int)(size - seen);
            while (true)
            {
                int newline = buffer.AsSpan(0, end).LastIndexOf((byte)'\n');
                if (newline < 0 && size < length) break; // the first line is cut off
                if (end > newline + 1 && onLine(buffer.AsMemory(newline + 1, end - newline - 1))) return;
                if (newline < 0) return;
                end = newline;
            }
            if (size >= maxBytes || size >= length) return;
            seen = size - end;
        }
    }

    private static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0, FileOptions.SequentialScan);
}
