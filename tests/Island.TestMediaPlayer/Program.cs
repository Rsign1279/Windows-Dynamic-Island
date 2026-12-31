using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Media;

namespace Island.TestMediaPlayer;

/// <summary>
/// Test tool. Owns a hidden window, because Windows ties a media session to one, and prints one line per event:
/// READY, TRACK n, STATE s, COMMAND c, SEEK seconds.
/// </summary>
internal static partial class Program
{
    private static readonly Lock Gate = new();
    private static readonly Stopwatch Clock = new();
    private static Options _options = null!;
    private static SystemMediaTransportControls _controls = null!;
    private static TimeSpan _offset;
    private static int _track = 1;
    private static nint _tone;

    [STAThread]
    private static unsafe int Main(string[] args)
    {
        if (Options.Parse(args) is not { } options)
        {
            Console.Error.WriteLine(Options.Help);
            return 2;
        }
        _options = options;
        Console.WriteLine("ISLAND TEST MEDIA PLAYER - a test tool, not part of the product.");
        Marshal.ThrowExceptionForHR(SetCurrentProcessExplicitAppUserModelID("Island.TestMediaPlayer"));

        fixed (char* name = "IslandTestMediaPlayer")
        {
            var windowClass = new WindowClass { Procedure = &WindowProcedure, Instance = GetModuleHandleW(0), Name = name };
            if (RegisterClassW(&windowClass) == 0) throw new System.ComponentModel.Win32Exception();
        }
        const uint overlappedWindow = 0x00CF0000;
        var window = CreateWindowExW(0, "IslandTestMediaPlayer", "ISLAND test media player (test tool)", overlappedWindow, 0, 0, 300, 120, 0, 0, GetModuleHandleW(0), 0);
        if (window == 0) throw new System.ComponentModel.Win32Exception();

        _controls = SystemMediaTransportControlsInterop.GetForWindow(window);
        _controls.IsPlayEnabled = _controls.IsPauseEnabled = true;
        _controls.ButtonPressed += (_, e) => Command(e.Button.ToString());
        _controls.PlaybackPositionChangeRequested += (_, e) => Seek(e.RequestedPlaybackPosition);
        _controls.IsEnabled = true;
        SetTrack(1);
        SetPlaying(true);
        Console.WriteLine("READY");

        _ = Task.Run(ReadInput);
        _ = Task.Run(AdvanceAsync);
        if (options.Rapid) _ = Task.Run(RapidAsync);
        if (options.ExitAfterSeconds > 0) _ = Task.Delay(TimeSpan.FromSeconds(options.ExitAfterSeconds)).ContinueWith(_ => Environment.Exit(0));

        while (GetMessageW(out var message, 0, 0, 0) > 0) DispatchMessageW(message);
        return 0;
    }

    private static void ReadInput()
    {
        while (Console.ReadLine() is { } line)
        {
            switch (line.Trim().ToLowerInvariant())
            {
                case "next": Step(1); break;
                case "previous": Step(-1); break;
                case "again": SetTrack(_track); break;
                case "play": SetPlaying(true); break;
                case "pause": SetPlaying(false); break;
                case "rapid": _ = RapidAsync(); break;
                case "exit": Environment.Exit(0); break;
            }
        }
    }

    private static void Command(string button)
    {
        Console.WriteLine($"COMMAND {button}");
        switch (button)
        {
            case "Next": Step(1); break;
            case "Previous": Step(-1); break;
            case "Play": SetPlaying(true); break;
            case "Pause": SetPlaying(false); break;
        }
    }

    private static async Task AdvanceAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync())
            if (Position >= TimeSpan.FromSeconds(_options.TrackSeconds)) Step(1);
    }

    private static async Task RapidAsync()
    {
        for (var i = 1; i < _options.Tracks; i++)
        {
            await Task.Delay(60);
            Step(1);
        }
    }

    private static void Step(int by)
    {
        lock (Gate)
        {
            if (_options.Gap)
            {
                _controls.DisplayUpdater.ClearAll();
                _controls.DisplayUpdater.Update();
                Thread.Sleep(150);
            }
            SetTrack((_track - 1 + by + _options.Tracks) % _options.Tracks + 1);
        }
    }

    private static void SetTrack(int track)
    {
        lock (Gate)
        {
            _track = track;
            var display = _controls.DisplayUpdater;
            display.Type = MediaPlaybackType.Music;
            display.MusicProperties.Title = $"Test Track {track}";
            display.MusicProperties.Artist = $"Test Artist {track}";
            display.MusicProperties.AlbumTitle = "Generated for testing";
            display.Thumbnail = Generated.ArtworkAsync(track).GetAwaiter().GetResult();
            display.Update();
            _controls.IsNextEnabled = _controls.IsPreviousEnabled = _options.Tracks > 1;
            _offset = TimeSpan.Zero;
            if (Clock.IsRunning) { Clock.Restart(); PlayTone(); } else Clock.Reset();
            UpdateTimeline();
            Console.WriteLine($"TRACK {track}");
        }
    }

    private static void SetPlaying(bool playing)
    {
        lock (Gate)
        {
            if (playing) { Clock.Start(); PlayTone(); }
            else { Clock.Stop(); PlaySoundW(0, 0, 0); }
            _controls.PlaybackStatus = playing ? MediaPlaybackStatus.Playing : MediaPlaybackStatus.Paused;
            UpdateTimeline();
            Console.WriteLine($"STATE {(playing ? "Playing" : "Paused")}");
        }
    }

    private static void Seek(TimeSpan position)
    {
        lock (Gate)
        {
            _offset = position;
            if (Clock.IsRunning) Clock.Restart(); else Clock.Reset();
            UpdateTimeline();
            Console.WriteLine(FormattableString.Invariant($"SEEK {position.TotalSeconds:0.0}"));
        }
    }

    private static TimeSpan Position => _offset + Clock.Elapsed;

    private static void UpdateTimeline()
    {
        var length = TimeSpan.FromSeconds(_options.TrackSeconds);
        _controls.UpdateTimelineProperties(new()
        {
            StartTime = TimeSpan.Zero, MinSeekTime = TimeSpan.Zero, EndTime = length, MaxSeekTime = length,
            Position = Position < length ? Position : length,
        });
    }

    private static void PlayTone()
    {
        if (!_options.Tone) return;
        const uint async = 1, noDefault = 2, memory = 4, loop = 8;
        PlaySoundW(0, 0, 0); // the previous buffer is in use until here
        Marshal.FreeHGlobal(_tone);
        var wav = Generated.Tone(_track);
        _tone = Marshal.AllocHGlobal(wav.Length);
        Marshal.Copy(wav, 0, _tone, wav.Length);
        if (PlaySoundW(_tone, 0, async | noDefault | memory | loop) == 0) Console.Error.WriteLine("No tone: there is no usable audio device.");
    }

    [UnmanagedCallersOnly]
    private static nint WindowProcedure(nint window, uint message, nint w, nint l) => DefWindowProcW(window, message, w, l);

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct WindowClass
    {
        public uint Style;
        public delegate* unmanaged<nint, uint, nint, nint, nint> Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public char* Menu, Name;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message { public nint Window; public uint Id; public nint W, L; public uint Time; public int X, Y; }

    [LibraryImport("shell32", StringMarshalling = StringMarshalling.Utf16)] private static partial int SetCurrentProcessExplicitAppUserModelID(string id);
    [LibraryImport("kernel32")] private static partial nint GetModuleHandleW(nint name);
    [LibraryImport("user32", SetLastError = true)] private static unsafe partial ushort RegisterClassW(WindowClass* windowClass);
    [LibraryImport("user32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(uint exStyle, string className, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);
    [LibraryImport("user32")] private static partial nint DefWindowProcW(nint window, uint message, nint w, nint l);
    [LibraryImport("user32")] private static partial int GetMessageW(out Message message, nint window, uint min, uint max);
    [LibraryImport("user32")] private static partial nint DispatchMessageW(in Message message);
    [LibraryImport("winmm")] private static partial int PlaySoundW(nint sound, nint module, uint flags);
}
