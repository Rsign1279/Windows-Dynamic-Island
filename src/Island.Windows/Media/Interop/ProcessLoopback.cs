using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Island.Windows.Media.Interop;

/// <summary>Opens a loopback stream of one process and its children (Windows build 20348 and later).</summary>
internal static unsafe partial class ProcessLoopback
{
    [StructLayout(LayoutKind.Sequential)]
    private struct ActivationParameters
    {
        public int ActivationType;   // 1 = AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK
        public uint ProcessId;
        public int Mode;             // 0 = PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlobVariant // PROPVARIANT holding a BLOB, 64-bit layout
    {
        public ushort Type, Reserved1, Reserved2, Reserved3;
        public uint Size;
        public void* Data;
    }

    [GeneratedComClass]
    private sealed partial class Completion : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        private readonly TaskCompletionSource<IAudioClient> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _abandoned;

        public IAudioClient Wait(TimeSpan timeout)
        {
            if (((IAsyncResult)_done.Task).AsyncWaitHandle.WaitOne(timeout)) return _done.Task.GetAwaiter().GetResult();
            lock (_done)
            {
                if (_done.Task.IsCompletedSuccessfully) return _done.Task.Result;
                _abandoned = true;
            }
            throw new TimeoutException("Process loopback did not activate in time.");
        }

        public int ActivateCompleted(nint operation)
        {
            try
            {
                Marshal.AddRef(operation);
                var op = ComRef.Take<IActivateAudioInterfaceAsyncOperation>(operation);
                try
                {
                    var hr = op.GetActivateResult(out var result, out var pointer);
                    if (hr >= 0) hr = result;
                    if (hr < 0) { _done.TrySetException(Marshal.GetExceptionForHR(hr)!); return 0; }
                    var client = ComRef.Take<IAudioClient>(pointer);
                    lock (_done)
                    {
                        if (_abandoned) ComRef.Release(client);
                        else _done.TrySetResult(client);
                    }
                }
                finally { ComRef.Release(op); }
            }
            catch (Exception ex) { _done.TrySetException(ex); } // must not cross into native code
            return 0;
        }
    }

    public static IAudioClient Open(uint processId, TimeSpan timeout)
    {
        var parameters = new ActivationParameters { ActivationType = 1, ProcessId = processId, Mode = 0 };
        var variant = new BlobVariant { Type = 65 /* VT_BLOB */, Size = (uint)sizeof(ActivationParameters), Data = &parameters };
        var completion = new Completion();
        Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync(
            @"VAD\Process_Loopback", typeof(IAudioClient).GUID, &variant, completion, out var operation));
        try { return completion.Wait(timeout); } // the parameters live on this stack frame until then
        finally { Marshal.Release(operation); }
    }

    [LibraryImport("mmdevapi", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int ActivateAudioInterfaceAsync(
        string path, in Guid iid, BlobVariant* parameters, IActivateAudioInterfaceCompletionHandler handler, out nint operation);
}
