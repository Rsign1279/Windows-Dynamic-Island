using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Island.Core.Platform;

namespace Island.Core.Usage;

/// <summary>A small JSON file that is replaced atomically. Losing it is harmless, so failures are only logged.</summary>
internal sealed class StateFile<T>(string path, JsonTypeInfo<T> type, ILog log) where T : class
{
    private readonly Lock _gate = new();

    public T? Load()
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 1024 * 1024) return null;
            return JsonSerializer.Deserialize(File.ReadAllBytes(path), type);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log.Error("usage", $"Could not read {Path.GetFileName(path)}", ex);
            return null;
        }
    }

    public void Save(T value)
    {
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(value, type));
                File.Move(path + ".tmp", path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Error("usage", $"Could not save {Path.GetFileName(path)}", ex);
            }
        }
    }
}

[JsonSerializable(typeof(Dictionary<string, AlertState>))]
[JsonSerializable(typeof(ClaudeLimits))]
internal sealed partial class UsageJson : JsonSerializerContext;
