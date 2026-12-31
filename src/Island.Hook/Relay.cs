using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using Island.Core.Ipc;

namespace Island.Hook;

/// <summary>Passes one hook call to Island, and for permission requests the user's decision back to the agent.</summary>
internal static class Relay
{
    private const int MaxInputBytes = 16 * 1024 * 1024;
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ReceiptTimeout = TimeSpan.FromMilliseconds(500);

    public static void Run(string provider)
    {
        var started = DateTimeOffset.UtcNow;
        if (ReadInput() is not { } input) return;
        using var pipe = Connect();
        if (pipe is null) return;

        using var doc = JsonDocument.Parse(input, new() { AllowDuplicateProperties = false });
        // Gemini CLI has no hook that can answer a permission prompt.
        var asks = provider != "gemini" && doc.RootElement.TryGetProperty("hook_event_name", out var name)
            && name.ValueKind == JsonValueKind.String && name.GetString() == "PermissionRequest";
        var kind = asks ? HookKind.Permission : HookKind.Event;
        Send(pipe, provider, kind, started, doc.RootElement);
        if (!asks) return;

        using var wait = new CancellationTokenSource(HookProtocol.DecisionTime(provider) + TimeSpan.FromSeconds(3));
        var reply = HookProtocol.ReadFrameAsync(pipe, reply: true, wait.Token).GetAwaiter().GetResult();
        // Claude Code and Codex share this output format. Codex rejects unknown fields, so nothing may be added.
        ReadOnlySpan<byte> output = HookProtocol.DecodeReply(reply) switch
        {
            HookVerdict.Allow => """{"hookSpecificOutput":{"hookEventName":"PermissionRequest","decision":{"behavior":"allow"}}}"""u8,
            HookVerdict.Deny => """{"hookSpecificOutput":{"hookEventName":"PermissionRequest","decision":{"behavior":"deny","message":"The user denied this request in ISLAND."}}}"""u8,
            _ => [],
        };
        if (output.IsEmpty) return;
        using var stdout = Console.OpenStandardOutput();
        stdout.Write(output);
    }

    public static void Send(Stream pipe, string provider, HookKind kind, DateTimeOffset started, JsonElement payload)
    {
        var agent = ProcessTree.FindAgent();
        var body = HookProtocol.Encode(new HookMessage
        {
            Provider = provider, Kind = kind, Timestamp = started,
            AgentPid = agent?.Pid, AgentStarted = agent?.Started,
            Payload = PayloadFilter.Apply(payload, kind),
        });
        if (body.Length > HookProtocol.MaxMessageBytes)
            body = HookProtocol.Encode(new HookMessage
            {
                Provider = provider, Kind = kind, Timestamp = started, Truncated = true,
                AgentPid = agent?.Pid, AgentStarted = agent?.Started,
                Payload = PayloadFilter.Apply(payload, HookKind.Event),
            });
        using var timeout = new CancellationTokenSource(SendTimeout);
        HookProtocol.WriteFrameAsync(pipe, body, timeout.Token).GetAwaiter().GetResult();
        if (kind == HookKind.Permission) return;

        // Island closes the connection when it has the message. Leaving earlier loses it if Island was about to accept
        // the connection: Windows reports that as an error to a server whose client is already gone.
        using var receipt = new CancellationTokenSource(ReceiptTimeout);
        try { _ = pipe.ReadAsync(new byte[1], receipt.Token).AsTask().GetAwaiter().GetResult(); }
        catch (Exception e) when (e is IOException or OperationCanceledException) { }
    }

    /// <summary>
    /// Always reads to the end, because some agents report an error when a hook closes its input early.
    /// Null when there is more than any agent should send.
    /// </summary>
    public static byte[]? ReadInput()
    {
        using var stdin = Console.OpenStandardInput();
        using var data = new MemoryStream();
        var chunk = new byte[64 * 1024];
        var tooLarge = false;
        while (stdin.Read(chunk) is > 0 and var n)
        {
            if (data.Length + n > MaxInputBytes) tooLarge = true;
            if (!tooLarge) data.Write(chunk, 0, n);
        }
        return tooLarge ? null : data.ToArray();
    }

    /// <summary>Null when Island is not running, is not accepting, or the pipe belongs to somebody else.</summary>
    public static NamedPipeClientStream? Connect()
    {
        // The anonymous level keeps whoever owns the pipe from acting as this user.
        var pipe = new NamedPipeClientStream(".", HookProtocol.PipeName(), PipeDirection.InOut, PipeOptions.Asynchronous,
            TokenImpersonationLevel.Anonymous);
        try
        {
            // 0 = a single attempt. With any other value .NET keeps retrying for that long while Island is closed,
            // which would slow down every tool call.
            pipe.Connect(0);
            if (IsOwnedByCurrentUser(pipe)) return pipe;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException) { }
        pipe.Dispose();
        return null;
    }

    /// <summary>
    /// Compares with the user, not the token's owner as PipeOptions.CurrentUserOnly does: in an elevated terminal
    /// the owner is the Administrators group.
    /// </summary>
    private static bool IsOwnedByCurrentUser(NamedPipeClientStream pipe)
    {
        if (!OperatingSystem.IsWindows()) return true;
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User is { } user && user.Equals(pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)));
    }
}
