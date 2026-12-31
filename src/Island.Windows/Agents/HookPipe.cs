using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using Island.Core.Agents;
using Island.Core.Ipc;
using Island.Core.Platform;

namespace Island.Windows.Agents;

/// <summary>Receives what island-hook sends and gives it to the agent service.</summary>
public sealed class HookPipe(AgentService agents, ILog log) : IDisposable
{
    private readonly HookServer _server = new(first => Create(HookProtocol.PipeName(), first), agents.HandleAsync, log);

    /// <summary>False, with a line in the log, when the pipe could not be created. Agents then work as if Island were closed.</summary>
    public bool Start() => _server.Start();

    /// <summary>Hooks that still wait get no answer, so that their agents show their own prompt.</summary>
    public void Dispose() => _server.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2));

    /// <summary>
    /// Only the current user may connect, elevated or not, and nobody over the network. The user is also the owner, which
    /// the hook checks before it sends anything; an elevated process would otherwise leave that to the Administrators group.
    /// </summary>
    internal static NamedPipeServerStream Create(string name, bool first)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var security = new PipeSecurity();
        security.SetOwner(identity.User!);
        security.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new(identity.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        // The buffer takes a message of ordinary size, so that a hook does not depend on when Island reads.
        // FirstPipeInstance fails when another program has already claimed the name.
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | (first ? PipeOptions.FirstPipeInstance : PipeOptions.None), inBufferSize: 64 * 1024, outBufferSize: 1024, security);
    }
}
