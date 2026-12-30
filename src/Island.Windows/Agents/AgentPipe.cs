using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using Island.Core.Ipc;

namespace Island.Windows.Agents;

/// <summary>Creates the pipe that island-hook connects to. Pass <see cref="Create"/> to <see cref="HookServer"/>.</summary>
public static class AgentPipe
{
    /// <summary>
    /// Only the current user may connect, elevated or not, and nobody over the network. The user is also the owner, which
    /// the hook checks before it sends anything; an elevated process would otherwise leave that to the Administrators group.
    /// </summary>
    public static NamedPipeServerStream Create(bool first) => Create(HookProtocol.PipeName(), first);

    internal static NamedPipeServerStream Create(string name, bool first)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var security = new PipeSecurity();
        security.SetOwner(identity.User!);
        security.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new(identity.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        // The buffer lets a hook leave as soon as it has written an event of ordinary size.
        // FirstPipeInstance fails when another program has already claimed the name.
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | (first ? PipeOptions.FirstPipeInstance : PipeOptions.None), inBufferSize: 64 * 1024, outBufferSize: 1024, security);
    }
}
