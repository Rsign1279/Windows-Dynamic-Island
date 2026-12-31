using System.Diagnostics;
using System.Runtime.InteropServices;
using Island.Core.Motion;
using Microsoft.UI.Xaml.Media;

namespace Island.App.Motion;

/// <summary>See docs/MOTION.md for what these numbers do and do not say.</summary>
public static partial class FrameProbe
{
    /// <summary>Measures UI-thread frame callbacks and DWM counters for <paramref name="window"/>. Call on the UI thread.</summary>
    public static async Task<FrameReport> MeasureAsync(TimeSpan window)
    {
        var intervals = new List<double>(512);
        long previous = 0;
        void OnRendering(object? sender, object e)
        {
            var now = Stopwatch.GetTimestamp();
            if (previous != 0) intervals.Add(Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds);
            previous = now;
        }

        var hasDwm = TryReadDwm(out var before);
        // Rendering makes XAML produce a frame per refresh, so it is attached only while measuring.
        CompositionTarget.Rendering += OnRendering;
        try { await Task.Delay(window); }
        finally { CompositionTarget.Rendering -= OnRendering; }

        if (!hasDwm || !TryReadDwm(out var after)) return FrameReport.From(intervals, 0);
        var refreshMs = after.RefreshPeriod * 1000.0 / Stopwatch.Frequency;
        return FrameReport.From(intervals, refreshMs, new(
            refreshMs > 0 ? 1000 / refreshMs : 0,
            (long)(after.Refresh - before.Refresh),
            (long)(after.FramesLate - before.FramesLate),
            (long)(after.FramesDropped - before.FramesDropped),
            (long)(after.FramesMissed - before.FramesMissed)));
    }

    private static bool TryReadDwm(out DwmTimingInfo info)
    {
        info = new() { Size = (uint)Marshal.SizeOf<DwmTimingInfo>() };
        return DwmGetCompositionTimingInfo(0, ref info) >= 0; // null window: the only value allowed since Windows 8.1
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetCompositionTimingInfo(nint hwnd, ref DwmTimingInfo info);

    /// <summary>DWM_TIMING_INFO from dwmapi.h, which is declared with 1-byte packing.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct DwmTimingInfo
    {
        public uint Size;
        public ulong RateRefresh;          // two UINT32
        public ulong RefreshPeriod;        // QPC ticks
        public ulong RateCompose;          // two UINT32
        public ulong VBlank;
        public ulong Refresh;
        public uint DxRefresh;
        public ulong ComposeTime;
        public ulong Frame;
        public uint DxPresent;
        public ulong RefreshFrame;
        public ulong FrameSubmitted;
        public uint DxPresentSubmitted;
        public ulong FrameConfirmed;
        public uint DxPresentConfirmed;
        public ulong RefreshConfirmed;
        public uint DxRefreshConfirmed;
        public ulong FramesLate;
        public uint FramesOutstanding;
        public ulong FrameDisplayed;
        public ulong FrameDisplayedTime;
        public ulong RefreshFrameDisplayed;
        public ulong FrameComplete;
        public ulong FrameCompleteTime;
        public ulong FramePending;
        public ulong FramePendingTime;
        public ulong FramesDisplayed;
        public ulong FramesComplete;
        public ulong FramesPending;
        public ulong FramesAvailable;
        public ulong FramesDropped;
        public ulong FramesMissed;
        public ulong RefreshNextDisplayed;
        public ulong RefreshNextPresented;
        public ulong RefreshesDisplayed;
        public ulong RefreshesPresented;
        public ulong RefreshStarted;
        public ulong PixelsReceived;
        public ulong PixelsDrawn;
        public ulong BuffersEmpty;
    }
}
