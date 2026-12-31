using System.IO.Pipes;
using Island.Core.Platform;

namespace Island.Core.Ipc;

/// <summary>Accepts connections from island-hook.</summary>
/// <param name="createPipe">
/// Creates a pipe instance, and with it decides who may connect. The argument is true for the first instance,
/// which must fail when the name is already taken.
/// </param>
/// <param name="handle">
/// Handles a message. The token is canceled when the hook process goes away. The verdict is only sent for permissions.
/// </param>
public sealed class HookServer(
    Func<bool, NamedPipeServerStream> createPipe,
    Func<HookMessage, CancellationToken, Task<HookVerdict>> handle,
    ILog log) : IAsyncDisposable
{
    /// <summary>Instances waiting at any time, so that hooks which start together all find one.</summary>
    private const int Listeners = 16;
    private const int MaxConnections = 64;
    /// <summary>Long, because a hook connects before it prepares its message, which can take seconds on a busy computer.</summary>
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(2);

    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _slots = new(MaxConnections);
    private Task _loops = Task.CompletedTask;

    /// <summary>False when the pipe could not be created, for example because another program holds its name.</summary>
    public bool Start()
    {
        NamedPipeServerStream first;
        try { first = createPipe(true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Error("agents", "The agent pipe could not be created; agent integrations are off", e);
            return false;
        }
        _loops = Task.WhenAll(Enumerable.Range(0, Listeners).Select(i => AcceptAsync(i == 0 ? first : null, _stop.Token)));
        return true;
    }

    private async Task AcceptAsync(NamedPipeServerStream? pipe, CancellationToken ct)
    {
        try
        {
            while (true)
            {
                await _slots.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    pipe ??= createPipe(false);
                    await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    _slots.Release();
                    // Either the client left before the connection completed, or no instance could be created.
                    if (pipe is null) await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
                    else await pipe.DisposeAsync().ConfigureAwait(false);
                    pipe = null;
                    continue;
                }
                _ = ServeAsync(pipe, ct);
                pipe = null;
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (pipe is not null) await pipe.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken stop)
    {
        try
        {
            await using var _ = pipe.ConfigureAwait(false);
            HookMessage? message;
            using (var read = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                read.CancelAfter(ReadTimeout);
                byte[]? body;
                try { body = await HookProtocol.ReadFrameAsync(pipe, reply: false, read.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested)
                {
                    log.Info("agents", "A hook connected but did not send its message in time");
                    return;
                }
                message = body is null ? null : HookProtocol.Decode(body);
                if (message is null)
                    log.Info("agents", body is null ? "A hook left before its message was complete, or announced one that is too large" : "Ignored a malformed hook message");
            }
            if (message is null) return;
            if (message.Kind != HookKind.Permission)
            {
                // Tells the hook that its message has arrived.
                await pipe.DisposeAsync().ConfigureAwait(false);
                await handle(message, stop).ConfigureAwait(false);
                return;
            }

            using var gone = CancellationTokenSource.CreateLinkedTokenSource(stop);
            var hangUp = WaitForHangUpAsync(pipe, gone);
            var verdict = await handle(message, gone.Token).ConfigureAwait(false);
            if (!gone.IsCancellationRequested)
            {
                using var write = CancellationTokenSource.CreateLinkedTokenSource(stop);
                write.CancelAfter(ReplyTimeout);
                await HookProtocol.WriteFrameAsync(pipe, HookProtocol.EncodeReply(verdict), write.Token).ConfigureAwait(false);
                // Closing first could discard the reply before the hook has read it.
                await Task.WhenAny(hangUp, Task.Delay(ReplyTimeout, stop)).ConfigureAwait(false);
            }
            await gone.CancelAsync().ConfigureAwait(false);
            await hangUp.ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
        catch (Exception e) { log.Error("agents", "Handling a hook message failed", e); }
        finally { _slots.Release(); }
    }

    /// <summary>A hook sends nothing after its message, so any completed read means that it is gone or misbehaving.</summary>
    private static async Task WaitForHangUpAsync(Stream pipe, CancellationTokenSource gone)
    {
        try { _ = await pipe.ReadAsync(new byte[1], gone.Token).ConfigureAwait(false); }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
        await gone.CancelAsync().ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _loops.ConfigureAwait(false);
    }
}
