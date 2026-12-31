using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Island.Windows.Media.Interop;

// Hand-written Core Audio declarations, in vtable order (mmdeviceapi.h, audioclient.h, audiopolicy.h). Members that
// are never called keep their slot with a simplified signature. Interface results are raw pointers, wrapped by
// ComRef.Take, so that every object is released at a known time instead of by the garbage collector.

internal static partial class ComRef
{
    private static readonly StrategyBasedComWrappers Wrappers = new();

    /// <summary>Takes ownership of a pointer that the callee already counted for us.</summary>
    public static T Take<T>(nint pointer) where T : class
    {
        try { return (T)Wrappers.GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.UniqueInstance); }
        finally { Marshal.Release(pointer); }
    }

    public static void Release(object? wrapper) => (wrapper as ComObject)?.FinalRelease();

    public static T Create<T>(Guid clsid) where T : class
    {
        Marshal.ThrowExceptionForHR(CoCreateInstance(clsid, 0, 23 /* CLSCTX_ALL */, typeof(T).GUID, out var pointer));
        return Take<T>(pointer);
    }

    [LibraryImport("ole32")]
    private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint result);
}

internal static class CoreAudio
{
    public static readonly Guid DeviceEnumeratorClass = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    public const int Render = 0, Multimedia = 1; // EDataFlow, ERole

    public const uint StreamLoopback = 0x00020000, StreamEventCallback = 0x00040000;
    public const uint StreamAutoConvertPcm = 0x80000000, StreamDefaultQuality = 0x08000000;
    public const uint BufferSilent = 2;

    public static IMMDeviceEnumerator CreateEnumerator() => ComRef.Create<IMMDeviceEnumerator>(DeviceEnumeratorClass);

    /// <summary>Activates an interface on the default output device; null when the machine has none.</summary>
    public static T? ActivateOnDefaultDevice<T>(IMMDeviceEnumerator enumerator) where T : class
    {
        const int notFound = unchecked((int)0x80070490);
        var hr = enumerator.GetDefaultAudioEndpoint(Render, Multimedia, out var devicePointer);
        if (hr == notFound) return null;
        Marshal.ThrowExceptionForHR(hr);
        return Activate<T>(devicePointer);
    }

    /// <summary>Consumes the device pointer.</summary>
    public static T Activate<T>(nint devicePointer) where T : class
    {
        var device = ComRef.Take<IMMDevice>(devicePointer);
        try
        {
            Marshal.ThrowExceptionForHR(device.Activate(typeof(T).GUID, 23, 0, out var result));
            return ComRef.Take<T>(result);
        }
        finally { ComRef.Release(device); }
    }
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct WaveFormat
{
    public ushort Tag, Channels;
    public uint SampleRate, BytesPerSecond;
    public ushort BlockAlign, BitsPerSample, ExtraSize;

    public static WaveFormat Float(int sampleRate, int channels) => new()
    {
        Tag = 3, // WAVE_FORMAT_IEEE_FLOAT
        Channels = (ushort)channels, SampleRate = (uint)sampleRate, BitsPerSample = 32,
        BlockAlign = (ushort)(4 * channels), BytesPerSecond = (uint)(4 * channels * sampleRate),
    };
}

[GeneratedComInterface, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
internal partial interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(int flow, uint states, out nint devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out nint device);
    [PreserveSig] int GetDevice(nint id, out nint device);
    [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
    [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
}

[GeneratedComInterface, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
internal partial interface IMMDeviceCollection
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int Item(uint index, out nint device);
}

[GeneratedComInterface, Guid("D666063F-1587-4E43-81F1-B948E807363F")]
internal partial interface IMMDevice
{
    [PreserveSig] int Activate(in Guid iid, uint context, nint parameters, out nint result);
}

[GeneratedComInterface, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0")]
internal partial interface IMMNotificationClient
{
    [PreserveSig] int OnDeviceStateChanged(nint id, uint state);
    [PreserveSig] int OnDeviceAdded(nint id);
    [PreserveSig] int OnDeviceRemoved(nint id);
    [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, nint id);
    [PreserveSig] int OnPropertyValueChanged(nint id, PropertyKey key);
}

[StructLayout(LayoutKind.Sequential)]
internal struct PropertyKey { public Guid FormatId; public uint PropertyId; }

[GeneratedComInterface, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2")]
internal unsafe partial interface IAudioClient
{
    [PreserveSig] int Initialize(int shareMode, uint flags, long bufferDuration, long periodicity, WaveFormat* format, Guid* session);
    [PreserveSig] int GetBufferSize(out uint frames);
    [PreserveSig] int GetStreamLatency(out long latency);
    [PreserveSig] int GetCurrentPadding(out uint frames);
    [PreserveSig] int IsFormatSupported(int shareMode, WaveFormat* format, nint* closest);
    [PreserveSig] int GetMixFormat(out nint format);
    [PreserveSig] int GetDevicePeriod(out long standard, out long minimum);
    [PreserveSig] int Start();
    [PreserveSig] int Stop();
    [PreserveSig] int Reset();
    [PreserveSig] int SetEventHandle(nint handle);
    [PreserveSig] int GetService(in Guid iid, out nint service);
}

[GeneratedComInterface, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317")]
internal unsafe partial interface IAudioCaptureClient
{
    [PreserveSig] int GetBuffer(out float* data, out uint frames, out uint flags, ulong* devicePosition, ulong* clock);
    [PreserveSig] int ReleaseBuffer(uint frames);
    [PreserveSig] int GetNextPacketSize(out uint frames);
}

[GeneratedComInterface, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D")]
internal partial interface IActivateAudioInterfaceAsyncOperation
{
    [PreserveSig] int GetActivateResult(out int result, out nint activated);
}

[GeneratedComInterface, Guid("41D949AB-9862-444A-80F6-C261334DA5EB")]
internal partial interface IActivateAudioInterfaceCompletionHandler
{
    [PreserveSig] int ActivateCompleted(nint operation);
}

/// <summary>Marker. ActivateAudioInterfaceAsync refuses completion handlers that are not agile.</summary>
[GeneratedComInterface, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90")]
internal partial interface IAgileObject;

[GeneratedComInterface, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
internal partial interface IAudioSessionManager2
{
    [PreserveSig] int GetAudioSessionControl(nint session, uint flags, out nint control);
    [PreserveSig] int GetSimpleAudioVolume(nint session, uint flags, out nint volume);
    [PreserveSig] int GetSessionEnumerator(out nint sessions);
}

[GeneratedComInterface, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
internal partial interface IAudioSessionEnumerator
{
    [PreserveSig] int GetCount(out int count);
    [PreserveSig] int GetSession(int index, out nint control);
}

[GeneratedComInterface, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D")]
internal partial interface IAudioSessionControl2
{
    [PreserveSig] int GetState(out int state);
    [PreserveSig] int GetDisplayName(out nint name);
    [PreserveSig] int SetDisplayName(nint name, nint context);
    [PreserveSig] int GetIconPath(out nint path);
    [PreserveSig] int SetIconPath(nint path, nint context);
    [PreserveSig] int GetGroupingParam(out Guid group);
    [PreserveSig] int SetGroupingParam(nint group, nint context);
    [PreserveSig] int RegisterAudioSessionNotification(nint events);
    [PreserveSig] int UnregisterAudioSessionNotification(nint events);
    [PreserveSig] int GetSessionIdentifier(out nint id);
    [PreserveSig] int GetSessionInstanceIdentifier(out nint id);
    [PreserveSig] int GetProcessId(out uint processId);
    [PreserveSig] int IsSystemSoundsSession();
}

[GeneratedComInterface, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8")]
internal partial interface ISimpleAudioVolume
{
    [PreserveSig] int SetMasterVolume(float level, nint context);
    [PreserveSig] int GetMasterVolume(out float level);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, nint context);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}
