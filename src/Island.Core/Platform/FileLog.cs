using System.Threading.Channels;

namespace Island.Core.Platform;

/// <summary>
/// Appends to a size-capped log file when diagnostics are on. Exceptions are reduced to type, HRESULT and stack,
/// because messages can contain paths or content.
/// </summary>
public sealed class FileLog : ILog, IDisposable
{
    private const long MaxBytes = 1_000_000;
    private readonly string _file;
    private readonly Channel<string> _lines = Channel.CreateBounded<string>(new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    private readonly Task _writer;

    public FileLog(AppPaths paths)
    {
        _file = Path.Combine(paths.Logs, "island.log");
        _writer = Task.Run(WriteAsync);
    }

    public bool Enabled { get; set; }

    public void Info(string area, string message) { if (Enabled) Add("INFO ", area, message); }

    public void Error(string area, string message, Exception? ex = null)
    {
        if (Enabled) Add("ERROR", area, ex is null ? message : $"{message} [{ex.GetType().Name} 0x{ex.HResult:X8}]{Environment.NewLine}{ex.StackTrace}");
    }

    private void Add(string level, string area, string message) =>
        _lines.Writer.TryWrite($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {area}: {message}{Environment.NewLine}");

    private async Task WriteAsync()
    {
        await foreach (var line in _lines.Reader.ReadAllAsync())
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                if (new FileInfo(_file) is { Exists: true, Length: > MaxBytes }) File.Move(_file, _file + ".old", true);
                await File.AppendAllTextAsync(_file, line);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* logging must never take the app down */ }
        }
    }

    public void Dispose()
    {
        _lines.Writer.TryComplete();
        _writer.Wait(TimeSpan.FromSeconds(1));
    }
}
