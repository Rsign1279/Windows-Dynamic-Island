using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Principal;
using System.Text.Json;

namespace Island.Core.Ipc;

// This file is compiled into both Island.Core and island-hook.exe, so it must not use other Island types.

public enum HookKind { Event, Permission, StatusLine }

public enum HookVerdict { Defer, Allow, Deny }

/// <summary>One hook invocation, as relayed by island-hook.</summary>
public sealed record HookMessage
{
    /// <summary>"claude", "codex" or "gemini".</summary>
    public required string Provider { get; init; }
    public required HookKind Kind { get; init; }
    /// <summary>When the hook process started. Hooks may arrive out of order.</summary>
    public required DateTimeOffset Timestamp { get; init; }
    public int? AgentPid { get; init; }
    /// <summary>Start time of <see cref="AgentPid"/>; guards against a reused process id.</summary>
    public DateTimeOffset? AgentStarted { get; init; }
    /// <summary>The tool input was too large to relay and has been left out.</summary>
    public bool Truncated { get; init; }
    public required JsonElement Payload { get; init; }
}

/// <summary>
/// Wire format: a 4-byte little-endian length, then that many bytes of UTF-8 JSON. A connection carries one message;
/// for <see cref="HookKind.Permission"/> the server answers with one verdict.
/// </summary>
public static class HookProtocol
{
    public const int Version = 1;
    public const int MaxMessageBytes = 512 * 1024;
    private const int MaxReplyBytes = 256;

    /// <summary>
    /// How long Island may hold a permission request. Claude Code shows its own prompt meanwhile, so waiting costs the
    /// user nothing. Codex shows its prompt only after the hook has returned, so its user must not wait long.
    /// </summary>
    public static TimeSpan DecisionTime(string provider) => TimeSpan.FromSeconds(provider == "codex" ? 30 : 120);

    private static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false, MaxDepth = 64 };

    /// <summary>One pipe per user and logon session. ISLAND_PIPE overrides it for tests.</summary>
    public static string PipeName()
    {
        if (Environment.GetEnvironmentVariable("ISLAND_PIPE") is { } name && IsPlainName(name)) return name;
        if (!OperatingSystem.IsWindows()) return $"island-agents-{Version}-{Environment.UserName}";
        using var identity = WindowsIdentity.GetCurrent();
        using var self = Process.GetCurrentProcess();
        return $"island-agents-{Version}-{identity.User}-{self.SessionId}";
    }

    /// <summary>
    /// A project's agent settings can set environment variables. With a separator in it, the name could lead to a pipe on
    /// another computer, which would then receive the user's sign-in and could answer requests.
    /// </summary>
    internal static bool IsPlainName(string name) =>
        name.Length is > 0 and <= 64 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public static byte[] Encode(HookMessage m)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteNumber("v", Version);
            w.WriteString("provider", m.Provider);
            w.WriteString("kind", KindName(m.Kind));
            w.WriteNumber("ts", m.Timestamp.ToUnixTimeMilliseconds());
            if (m.AgentPid is { } pid) w.WriteNumber("pid", pid);
            if (m.AgentStarted is { } started) w.WriteNumber("started", started.ToUnixTimeMilliseconds());
            if (m.Truncated) w.WriteBoolean("truncated", true);
            w.WritePropertyName("payload");
            m.Payload.WriteTo(w);
            w.WriteEndObject();
        }
        return buffer.ToArray();
    }

    /// <summary>Null for anything that is not exactly a version 1 message.</summary>
    public static HookMessage? Decode(ReadOnlyMemory<byte> json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, Strict);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            int? version = null, pid = null;
            string? provider = null;
            HookKind? kind = null;
            DateTimeOffset? timestamp = null, started = null;
            var truncated = false;
            JsonElement? payload = null;
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                switch (p.Name)
                {
                    case "v": version = p.Value.GetInt32(); break;
                    case "provider": provider = p.Value.GetString(); break;
                    case "kind": kind = ParseKind(p.Value.GetString()); break;
                    case "ts": timestamp = DateTimeOffset.FromUnixTimeMilliseconds(p.Value.GetInt64()); break;
                    case "pid": pid = p.Value.GetInt32(); break;
                    case "started": started = DateTimeOffset.FromUnixTimeMilliseconds(p.Value.GetInt64()); break;
                    case "truncated": truncated = p.Value.GetBoolean(); break;
                    case "payload": payload = p.Value.Clone(); break;
                    default: return null;
                }
            }
            if (version != Version || provider is not { Length: > 0 and <= 24 } || kind is null || timestamp is null
                || pid <= 0 || payload is not { ValueKind: JsonValueKind.Object } body)
                return null;
            return new HookMessage
            {
                Provider = provider, Kind = kind.Value, Timestamp = timestamp.Value,
                AgentPid = pid, AgentStarted = started, Truncated = truncated, Payload = body,
            };
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    public static byte[] EncodeReply(HookVerdict verdict) => verdict switch
    {
        HookVerdict.Allow => """{"v":1,"verdict":"allow"}"""u8.ToArray(),
        HookVerdict.Deny => """{"v":1,"verdict":"deny"}"""u8.ToArray(),
        _ => """{"v":1,"verdict":"defer"}"""u8.ToArray(),
    };

    /// <summary>Anything but an exact allow or deny is a defer.</summary>
    public static HookVerdict DecodeReply(ReadOnlySpan<byte> json) =>
        json.SequenceEqual("""{"v":1,"verdict":"allow"}"""u8) ? HookVerdict.Allow
        : json.SequenceEqual("""{"v":1,"verdict":"deny"}"""u8) ? HookVerdict.Deny
        : HookVerdict.Defer;

    public static async Task WriteFrameAsync(Stream stream, ReadOnlyMemory<byte> body, CancellationToken ct)
    {
        var frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
        body.CopyTo(frame.AsMemory(4));
        await stream.WriteAsync(frame, ct).ConfigureAwait(false);
    }

    /// <summary>Null when the peer closed early or announced a size outside the limit.</summary>
    public static async Task<byte[]?> ReadFrameAsync(Stream stream, bool reply, CancellationToken ct)
    {
        var header = new byte[4];
        if (await stream.ReadAtLeastAsync(header, 4, throwOnEndOfStream: false, ct).ConfigureAwait(false) < 4) return null;
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > (reply ? MaxReplyBytes : MaxMessageBytes)) return null;
        // Grow with the data that really arrives, not with the announced size.
        using var body = new MemoryStream();
        var chunk = new byte[Math.Min(length, 16 * 1024)];
        while (body.Length < length)
        {
            var read = await stream.ReadAsync(chunk.AsMemory(0, (int)Math.Min(chunk.Length, length - body.Length)), ct).ConfigureAwait(false);
            if (read == 0) return null;
            body.Write(chunk, 0, read);
        }
        return body.ToArray();
    }

    private static string KindName(HookKind kind) => kind switch
    {
        HookKind.Permission => "permission",
        HookKind.StatusLine => "statusline",
        _ => "event",
    };

    private static HookKind? ParseKind(string? name) => name switch
    {
        "event" => HookKind.Event,
        "permission" => HookKind.Permission,
        "statusline" => HookKind.StatusLine,
        _ => null,
    };
}
