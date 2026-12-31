using System.Security.AccessControl;
using System.Security.Principal;
using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Island.Core.Ipc;
using Island.Core.Platform;

namespace Island.Core.Tests.Agents;

public class HookProtocolTests
{
    private static HookMessage Message(HookKind kind = HookKind.Event) => new()
    {
        Provider = "claude", Kind = kind, Timestamp = DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_123), AgentPid = 42,
        AgentStarted = DateTimeOffset.FromUnixTimeMilliseconds(1_600_000_000_000), Payload = JsonDocument.Parse("""{"a":"é"}""").RootElement,
    };

    [Fact]
    public void Round_trips()
    {
        var m = HookProtocol.Decode(HookProtocol.Encode(Message(HookKind.Permission)))!;
        Assert.Equal(("claude", HookKind.Permission, 42, false), (m.Provider, m.Kind, m.AgentPid, m.Truncated));
        Assert.Equal(1_700_000_000_123, m.Timestamp.ToUnixTimeMilliseconds());
        Assert.Equal("é", m.Payload.GetProperty("a").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"v":2,"provider":"claude","kind":"event","ts":1,"payload":{}}""")]
    [InlineData("""{"v":1,"provider":"claude","kind":"decide","ts":1,"payload":{}}""")]
    [InlineData("""{"v":1,"provider":"claude","kind":"event","ts":1,"payload":[]}""")]
    [InlineData("""{"v":1,"provider":"claude","kind":"event","ts":1e300,"payload":{}}""")]
    [InlineData("""{"v":1,"provider":"claude","kind":"event","ts":9223372036854775807,"payload":{}}""")]
    [InlineData("""{"v":1,"provider":"claude","kind":"event","ts":1,"pid":-1,"payload":{}}""")]
    [InlineData("""{"v":1,"provider":7,"kind":"event","ts":1,"payload":{}}""")]
    [InlineData("""{"v":1,"provider":"claude","kind":"event","ts":1,"payload":{},"extra":1}""")]
    [InlineData("""{"v":1,"provider":"claude","kind":"event","ts":1,"payload":{},"payload":{}}""")]
    [InlineData("""{"v":1,"provider":"claude","kind":"event","ts":1,"payload":{"c":"shown","c":"run"}}""")]
    [InlineData("""{"v":1,"provider":"claude","kind":"event","ts":1,"payload":{}} trailing""")]
    public void Rejects_anything_unexpected(string json) => Assert.Null(HookProtocol.Decode(Encoding.UTF8.GetBytes(json)));

    [Theory]
    [InlineData("""{"v":1,"verdict":"allow"} """)]
    [InlineData("""{"v":2,"verdict":"allow"}""")]
    [InlineData("""{"verdict":"allow"}""")]
    [InlineData("allow")]
    [InlineData("")]
    public void Only_an_exact_reply_allows(string reply) => Assert.Equal(HookVerdict.Defer, HookProtocol.DecodeReply(Encoding.UTF8.GetBytes(reply)));

    [Theory]
    [InlineData(HookVerdict.Allow)]
    [InlineData(HookVerdict.Deny)]
    [InlineData(HookVerdict.Defer)]
    public void Reply_round_trips(HookVerdict v) => Assert.Equal(v, HookProtocol.DecodeReply(HookProtocol.EncodeReply(v)));

    [Theory]
    [InlineData("it-0123abcd", true)]
    [InlineData("", false)]
    [InlineData(@"..\..\server\pipe\x", false)]
    [InlineData("a/b", false)]
    [InlineData("a.b", false)]
    public void A_pipe_name_cannot_lead_elsewhere(string name, bool plain) => Assert.Equal(plain, HookProtocol.IsPlainName(name));

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(HookProtocol.MaxMessageBytes + 1)]
    [InlineData(int.MaxValue)]
    public async Task Refuses_bad_lengths(int length)
    {
        var header = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(header, length);
        Assert.Null(await HookProtocol.ReadFrameAsync(new MemoryStream(header), false, default));
    }

    [Fact]
    public async Task Refuses_a_frame_that_ends_early()
    {
        var stream = new MemoryStream();
        await HookProtocol.WriteFrameAsync(stream, new byte[100], default);
        Assert.Null(await HookProtocol.ReadFrameAsync(new MemoryStream(stream.ToArray()[..50]), false, default));
    }
}

/// <summary>A server on a pipe name of its own, with test clients.</summary>
internal sealed class TestPipe : IAsyncDisposable
{
    public string Name { get; } = "it-" + Guid.NewGuid().ToString("N")[..12];
    /// <summary>What the server logged.</summary>
    public System.Collections.Concurrent.ConcurrentQueue<string> Log { get; } = new();
    private readonly HookServer _server;

    private sealed class Lines(System.Collections.Concurrent.ConcurrentQueue<string> lines) : ILog
    {
        public void Info(string area, string message) => lines.Enqueue(message);
        public void Error(string area, string message, Exception? ex = null) => lines.Enqueue($"{message} {ex}");
    }

    public TestPipe(Func<HookMessage, CancellationToken, Task<HookVerdict>> handle)
    {
        _server = new(_ => Create(Name), handle, new Lines(Log));
        Assert.True(_server.Start());
    }

    /// <summary>
    /// Owned by the current user, as the hook demands; an elevated process otherwise leaves it to the Administrators.
    /// Buffers as in the app: without one the hook has to wait until this process reads, and gives up when it is too busy.
    /// </summary>
    public static NamedPipeServerStream Create(string name)
    {
        const int max = NamedPipeServerStream.MaxAllowedServerInstances;
        if (!OperatingSystem.IsWindows()) return new(name, PipeDirection.InOut, max, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 64 * 1024, 1024);
        using var identity = WindowsIdentity.GetCurrent();
        var security = new PipeSecurity();
        security.SetOwner(identity.User!);
        security.AddAccessRule(new(identity.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, max, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 64 * 1024, 1024, security);
    }

    public async Task<NamedPipeClientStream> ConnectAsync()
    {
        var client = new NamedPipeClientStream(".", Name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(5000);
        return client;
    }

    public ValueTask DisposeAsync() => _server.DisposeAsync();
}

public class HookServerTests
{
    private static readonly byte[] Permission =
        """{"v":1,"provider":"claude","kind":"permission","ts":1,"payload":{"session_id":"s"}}"""u8.ToArray();
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Answers_a_permission_request()
    {
        await using var pipe = new TestPipe((_, _) => Task.FromResult(HookVerdict.Allow));
        using var client = await pipe.ConnectAsync();
        await HookProtocol.WriteFrameAsync(client, Permission, default);
        Assert.Equal(HookVerdict.Allow, HookProtocol.DecodeReply(await HookProtocol.ReadFrameAsync(client, true, default)));
    }

    [Fact]
    public async Task Malformed_input_gets_no_answer_and_the_server_goes_on()
    {
        var handled = 0;
        await using var pipe = new TestPipe((_, _) => { handled++; return Task.FromResult(HookVerdict.Allow); });
        foreach (var junk in new[] { "{}"u8.ToArray(), [0xFF, 0xFE], "GET / HTTP/1.1"u8.ToArray() })
        {
            using var bad = await pipe.ConnectAsync();
            await HookProtocol.WriteFrameAsync(bad, junk, default);
            Assert.Null(await HookProtocol.ReadFrameAsync(bad, true, default).WaitAsync(Wait));
        }
        Assert.Equal(0, handled);
        using var good = await pipe.ConnectAsync();
        await HookProtocol.WriteFrameAsync(good, Permission, default);
        Assert.NotNull(await HookProtocol.ReadFrameAsync(good, true, default).WaitAsync(Wait));
    }

    [Fact]
    public async Task A_client_that_sends_nothing_is_dropped()
    {
        await using var pipe = new TestPipe((_, _) => Task.FromResult(HookVerdict.Allow));
        using var client = await pipe.ConnectAsync();
        Assert.Equal(0, await client.ReadAsync(new byte[1]).AsTask().WaitAsync(Wait));
    }

    [Fact]
    public async Task Cancels_the_request_when_the_hook_goes_away()
    {
        var seen = new TaskCompletionSource();
        var canceled = new TaskCompletionSource();
        await using var pipe = new TestPipe(async (_, ct) =>
        {
            seen.SetResult();
            try { await Task.Delay(Timeout.Infinite, ct); }
            catch (OperationCanceledException) { canceled.SetResult(); }
            return HookVerdict.Defer;
        });
        using (var client = await pipe.ConnectAsync())
        {
            await HookProtocol.WriteFrameAsync(client, Permission, default);
            await seen.Task.WaitAsync(Wait);
        }
        await canceled.Task.WaitAsync(Wait);
    }

    [Fact]
    public async Task Serves_many_hooks_at_once()
    {
        await using var pipe = new TestPipe(async (_, _) => { await Task.Delay(50); return HookVerdict.Deny; });
        await Task.WhenAll(Enumerable.Range(0, 40).Select(async _ =>
        {
            using var client = await pipe.ConnectAsync();
            await HookProtocol.WriteFrameAsync(client, Permission, default);
            Assert.Equal(HookVerdict.Deny, HookProtocol.DecodeReply(await HookProtocol.ReadFrameAsync(client, true, default).WaitAsync(Wait)));
        }));
    }

    [Fact]
    public async Task Survives_a_handler_that_throws()
    {
        await using var pipe = new TestPipe((_, _) => throw new InvalidOperationException());
        for (var i = 0; i < 8; i++)
        {
            using var client = await pipe.ConnectAsync();
            await HookProtocol.WriteFrameAsync(client, Permission, default);
            Assert.Null(await HookProtocol.ReadFrameAsync(client, true, default).WaitAsync(Wait));
        }
    }

    [Fact]
    public async Task Start_reports_a_name_that_is_taken()
    {
        await using var server = new HookServer(_ => throw new UnauthorizedAccessException(), (_, _) => Task.FromResult(HookVerdict.Defer), NullLog.Instance);
        Assert.False(server.Start());
    }
}
