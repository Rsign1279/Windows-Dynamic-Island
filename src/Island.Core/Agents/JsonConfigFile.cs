using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Island.Core.Agents;

/// <summary>The file cannot be changed without risk to what is in it. The message is shown to the user.</summary>
internal sealed class ConfigException(string message) : Exception(message);

/// <summary>
/// A JSON file that belongs to another program. Values, order, indentation, line endings and byte order mark survive an
/// edit. A file that is not strict JSON is refused rather than repaired; that includes comments, which would be lost.
/// </summary>
internal sealed class JsonConfigFile
{
    private const long MaxBytes = 8 * 1024 * 1024;
    private const int MaxBackups = 5;
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    private readonly string _path;
    private readonly byte[]? _original;

    public JsonObject Root { get; }

    private JsonConfigFile(string path, byte[]? original, JsonObject root) => (_path, _original, Root) = (path, original, root);

    public static JsonConfigFile Load(string path)
    {
        // Write to the file that a symbolic link points to; replacing the link would break a dotfiles setup.
        if (new FileInfo(path).LinkTarget is not null && File.ResolveLinkTarget(path, returnFinalTarget: true) is { } target) path = target.FullName;
        if (!File.Exists(path)) return new(path, null, []);
        if (new FileInfo(path).Length > MaxBytes) throw new ConfigException("The file is unexpectedly large.");
        var bytes = File.ReadAllBytes(path);
        var json = Content(bytes);
        if (json.Trim(" \t\r\n"u8).IsEmpty) return new(path, bytes, []);
        try
        {
            var root = JsonNode.Parse(json, documentOptions: new() { AllowDuplicateProperties = false });
            return new(path, bytes, root as JsonObject ?? throw new ConfigException("The file does not contain a JSON object."));
        }
        catch (JsonException e)
        {
            throw new ConfigException($"The file is not valid JSON (line {e.LineNumber + 1}). Files with comments are not supported.");
        }
    }

    /// <summary>Backs up the original, then replaces it in one step. Returns the backup's path.</summary>
    public string? Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = $"{_path}.island-{Guid.NewGuid():N}.tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                file.Write(Serialize());
                file.Flush(flushToDisk: true);
            }
            if (_original is null)
            {
                File.Move(temporary, _path, overwrite: false);
                return null;
            }
            // The agent itself writes this file too.
            if (!File.Exists(_path) || !File.ReadAllBytes(_path).AsSpan().SequenceEqual(_original))
                throw new ConfigException("The file was changed by another program at the same time. Try again.");
            var backup = $"{_path}.island-backup-{DateTime.UtcNow:yyyyMMddHHmmssfff}";
            File.Replace(temporary, _path, backup); // Keeps the permissions of the original.
            PruneBackups();
            return backup;
        }
        finally { File.Delete(temporary); }
    }

    private byte[] Serialize()
    {
        var original = _original is null ? "" : Encoding.UTF8.GetString(_original);
        var indent = original.Split('\n').Skip(1).Select(l => l[..^l.TrimStart(' ', '\t').Length]).FirstOrDefault(i => i.Length > 0) ?? "  ";
        var newLine = original.Contains("\r\n") ? "\r\n" : "\n";
        using var buffer = new MemoryStream();
        if (_original.AsSpan().StartsWith(Bom)) buffer.Write(Bom);
        using (var w = new Utf8JsonWriter(buffer, new()
        {
            Indented = true, IndentCharacter = indent[0], IndentSize = Math.Min(indent.Length, 8), NewLine = newLine,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        })) Root.WriteTo(w);
        if (_original is null || original.EndsWith('\n')) buffer.Write(Encoding.UTF8.GetBytes(newLine));
        return buffer.ToArray();
    }

    private void PruneBackups()
    {
        var old = Directory.GetFiles(Path.GetDirectoryName(_path)!, Path.GetFileName(_path) + ".island-backup-*").OrderDescending(StringComparer.Ordinal).Skip(MaxBackups);
        foreach (var path in old)
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static ReadOnlySpan<byte> Content(byte[] bytes) => bytes.AsSpan().StartsWith(Bom) ? bytes.AsSpan(3) : bytes;
}
