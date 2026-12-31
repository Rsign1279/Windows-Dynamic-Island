using System.Numerics;
using Island.App.Controls;
using Island.App.Motion;
using Island.App.Views;
using Island.Core.Activities;
using Island.Core.Agents;
using Island.Core.Motion;
using Island.Core.Platform;
using Island.Core.Settings;
using Island.Core.Shelf;
using Island.Windows.Shell;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Color = Windows.UI.Color;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using VirtualKey = Windows.System.VirtualKey;

namespace Island.App.Shell;

/// <summary>
/// Shows what the scheduler decides: picks the view, morphs the surface, keeps the window region, shadow and focus in
/// step, and turns pointer, keyboard, hotkey and drag input into scheduler calls. Everything here runs on the UI thread.
/// </summary>
internal sealed class IslandShell : IShellNavigator, IDisposable
{
    private static readonly TimeSpan HoverIn = TimeSpan.FromMilliseconds(90), HoverOut = TimeSpan.FromMilliseconds(280);

    private static readonly Activity s_home = new("shell:home", ActivityKind.Home, ActivityPriority.Ambient, IslandSize.Expanded, "Home");

    private readonly DispatcherQueue _ui = DispatcherQueue.GetForCurrentThread();
    private readonly ActivityScheduler _scheduler;
    private readonly ISettingsService _settings;
    private readonly ILog _log;
    private readonly SystemState _system;
    private readonly Func<AgentSession, bool> _focusHost;
    private readonly Dictionary<ActivityKind, Func<IslandView>> _factories = [];
    private readonly Dictionary<ActivityKind, IslandView> _views = [];
    private readonly HashSet<IslandView> _active = [];

    private readonly Grid _root = new() { RequestedTheme = ElementTheme.Dark, Background = Tokens.Brush(Color.FromArgb(0, 0, 0, 0)) };
    private readonly Grid _content = new();
    private readonly SatelliteBar _satellites = new();
    private readonly OverlayWindow _window;
    private readonly ShadowWindow _shadow = new();
    private readonly MorphSurface _surface;
    private readonly ContentTransition _transition;
    private readonly DispatcherQueueTimer _hoverTimer;
    private readonly System.Threading.Timer _regionCheck;
    private bool _regionReported;
    private readonly OneShot _leave = new();

    private IslandPresentation _shown = IslandPresentation.Dormant;
    private IslandView? _view;
    private Vector2 _target;
    private float _radius;
    private bool _pointerInside, _fullscreen, _disposed;
    private int _holds, _dragCount;
    private double _wheel;
    private nint _previousForeground;
    private FileDropTarget? _drop;
    private bool _contrast, _away;
    private MonitorInfo? _monitor;

    public IslandShell(ActivityScheduler scheduler, ISettingsService settings, SystemState system, Func<AgentSession, bool> focusHost, ILog log)
    {
        (_scheduler, _settings, _system, _focusHost, _log) = (scheduler, settings, system, focusHost, log);
        var background = new Border();
        _root.Children.Add(background);
        _root.Children.Add(_content);
        _root.Children.Add(_satellites);
        _root.Width = OverlayWindow.CanvasWidth;
        _root.Height = OverlayWindow.CanvasHeight;
        _root.HorizontalAlignment = HorizontalAlignment.Left;
        _root.VerticalAlignment = VerticalAlignment.Top;

        _window = new OverlayWindow(_root);
        _surface = new MorphSurface(background, _content);
        _surface.SetLayout(new((float)OverlayWindow.CanvasWidth, (float)OverlayWindow.CanvasHeight), (float)OverlayWindow.TopInset);
        _surface.Settled += OnSettled;
        _transition = new ContentTransition(_content);
        _transition.Exited += e => { if (e is IslandView v && v != _view) Deactivate(v); };
        _satellites.Clicked += OpenActivity;

        _hoverTimer = _ui.CreateTimer();
        _hoverTimer.IsRepeating = false;
        _hoverTimer.Tick += (_, _) => ApplyHover();
        _regionCheck = new(_ => _ui.TryEnqueue(CheckRegion));

        WireInput();
        _scheduler.Changed += OnScheduler;
        _settings.Changed += OnSettings;
        _system.Changed += OnSystem;
        _window.ActiveChanged += OnActiveChanged;
    }

    public OverlayWindow Window => _window;
    public MonitorInfo? Monitor => _monitor;
    /// <summary>Raised with the file paths the user dropped.</summary>
    public Func<IReadOnlyList<string>, Task>? FilesDropped { get; set; }
    /// <summary>Lets the owner react to each presentation, e.g. to measure frames.</summary>
    public event Action<IslandPresentation>? Presented;
    /// <summary>The island may be on another monitor now.</summary>
    public event Action? Placed;

    public void Register(ActivityKind kind, Func<IslandView> factory) => _factories[kind] = factory;

    public void Start()
    {
        ApplyProfile();
        ApplyContrast();
        Place();
        var (size, radius) = DormantGeometry();
        (_target, _radius) = (size, radius);
        _surface.JumpTo(size, radius);
        UpdateRegion();
        _window.SetTopmost(_settings.Current.AlwaysOnTop);
        Render(_scheduler.Current);
        _window.SetVisible(ShouldBeVisible(_scheduler.Current));
    }

    // ---- presentation -------------------------------------------------------------------------------------------

    private void OnScheduler(IslandPresentation _) => _ui.TryEnqueue(() =>
    {
        // Events can overtake each other on the way here, so always render the latest state.
        if (!_disposed) Render(_scheduler.Current);
    });

    private void Render(IslandPresentation p)
    {
        var previous = _shown;
        _shown = p;
        try
        {
            var next = p.Primary is { } a ? GetView(a.Kind) : null;
            if (next is not null)
            {
                if (next != _view || previous.Size != p.Size) next.ApplySize(p.Size);
                next.Bind(p.Primary!);
                if (next is IDropTarget shelf) shelf.SetDropState(_dragCount > 0, _dragCount);
            }
            if (next != _view)
            {
                if (_view is not null) _view.PreferredSizeChanged -= Remorph;
                _view = next;
                if (next is not null)
                {
                    next.PreferredSizeChanged += Remorph;
                    if (!_away)
                    {
                        Deactivate(next); // reopened while it was still fading out: it has to start afresh all the same
                        _active.Add(next);
                        next.Activate();
                    }
                }
                _transition.Show(next);
            }
        }
        catch (Exception e)
        {
            // One broken view must not take the island down with it.
            _log.Error("shell", $"view {p.Primary?.Kind} failed", e);
            if (_view is not null) _view.PreferredSizeChanged -= Remorph;
            _view = null;
            _transition.Show(null);
        }
        Remorph();
        if (ShouldBeVisible(p)) _window.SetVisible(true); // first, because a hidden window cannot take the keyboard
        UpdateFocus(previous, p);
        if (p.Primary is { Priority: ActivityPriority.Approval } && previous.Primary?.Id != p.Primary.Id && !p.IsUserSession) _surface.Pulse();
        Presented?.Invoke(p);
    }

    private IslandView? GetView(ActivityKind kind)
    {
        if (_views.TryGetValue(kind, out var v)) return v;
        if (!_factories.TryGetValue(kind, out var make)) return null;
        v = make();
        v.HorizontalAlignment = HorizontalAlignment.Center;
        v.VerticalAlignment = VerticalAlignment.Top;
        v.Margin = new Thickness(0, OverlayWindow.TopInset, 0, 0);
        return _views[kind] = v;
    }

    private void Deactivate(IslandView v)
    {
        if (!_active.Remove(v)) return;
        try { v.Deactivate(); }
        catch (Exception e) { _log.Error("shell", "view deactivation failed", e); }
    }

    private (Vector2, float) DormantGeometry()
    {
        // With auto-hide only a sliver stays, so there is still something to point at.
        double w = Tokens.DormantWidth, h = _settings.Current.AutoHide ? 3 : Tokens.DormantHeight;
        return (new((float)w, (float)h), (float)h / 2);
    }

    /// <summary>An open panel also gets a way to every other one.</summary>
    private IReadOnlyList<Activity> Beside(IslandPresentation p) =>
        p.IsUserSession && _dragCount == 0 && p.Primary?.Kind is not (null or ActivityKind.Home) ? [.. p.Satellites, s_home] : p.Satellites;

    /// <summary>Morphs to the current view's size. Safe to call at any time, including in the middle of a morph.</summary>
    private void Remorph()
    {
        var (size, radius) = DormantGeometry();
        if (_view is { } view)
        {
            var want = view.PreferredSize(_shown.Size);
            var w = Math.Clamp(want.Width, Tokens.CompactHeight, OverlayWindow.CanvasWidth - 24);
            var h = Math.Clamp(want.Height, Tokens.DormantHeight, OverlayWindow.CanvasHeight - 24);
            (view.Width, view.Height) = (w, h);
            size = new((float)w, (float)h);
            radius = (float)(_shown.Size switch
            {
                IslandSize.Expanded => Tokens.ExpandedRadius,
                IslandSize.Peek => Tokens.PeekRadius,
                _ => h / 2,
            });
        }
        _satellites.Update(Beside(_shown), size.X);
        if (size != _target || radius != _radius)
        {
            var expanding = size.X * size.Y > _target.X * _target.Y;
            (_target, _radius) = (size, radius);
            _shadow.Hide();
            _surface.MorphTo(size, radius, expanding);
        }
        UpdateRegion();
        CheckRegionIn(_surface.TimeToSettle + TimeSpan.FromMilliseconds(30)); // the region has to outlive the motion
    }

    private void CheckRegionIn(TimeSpan delay)
    {
        if (!_disposed) _regionCheck.Change(delay, Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    /// A region that stays too large is an invisible area that takes the user's clicks. So this does not rely on
    /// <see cref="MorphSurface.Settled"/>, looks only at how things are now, and asks Windows whether the region is really in place.
    /// </summary>
    private void CheckRegion()
    {
        if (_disposed) return;
        if (_surface.TimeToSettle is var left && left > TimeSpan.Zero)
        {
            CheckRegionIn(left + TimeSpan.FromMilliseconds(30));
            return;
        }
        OnSettled();
        if (_window.IsRegionInPlace) return;
        if (!_regionReported) _log.Error("shell", "Windows did not apply the window region; trying again");
        _regionReported = true;
        _window.ApplyRegion();
        CheckRegionIn(TimeSpan.FromMilliseconds(500));
    }

    private void OnSettled()
    {
        if (_disposed) return;
        UpdateRegion();
        if (_shown.Size is IslandSize.Peek or IslandSize.Expanded && _view is not null && _window.IsVisible)
        {
            var b = _window.Bounds;
            int left = b.Left + _window.Px((OverlayWindow.CanvasWidth - _target.X) / 2), top = b.Top + _window.Px(OverlayWindow.TopInset);
            _shadow.Show(new(left, top, left + _window.Px(_target.X), top + _window.Px(_target.Y)), _radius * _window.PixelScale, _window.PixelScale, _window.Hwnd);
        }
        if (ShouldBeVisible(_shown) || !_window.IsVisible) return;
        _window.SetVisible(false);
        if (_pointerInside) { _pointerInside = false; ApplyHover(); } // a hidden window is not told that the pointer left
    }

    private void UpdateRegion()
    {
        // While moving, allow for everything the springs will reach, so nothing is cut off; at rest this is the exact shape.
        var peak = Vector2.Max(_surface.PeakSize, _target);
        var moving = _surface.TimeToSettle > TimeSpan.Zero;
        var radius = moving ? Math.Min(_radius, Tokens.CompactHeight / 2) : Math.Min(_radius, peak.Y / 2);
        var island = new RegionShape((OverlayWindow.CanvasWidth - peak.X) / 2, OverlayWindow.TopInset, peak.X, peak.Y, radius);
        _window.SetRegion([island, .. _satellites.Shapes]);
    }

    private bool ShouldBeVisible(IslandPresentation p) => p.Primary is not null || !_fullscreen || _settings.Current.Fullscreen == FullscreenBehavior.AlwaysShow;

    // ---- focus --------------------------------------------------------------------------------------------------

    /// <summary>Only an expanded panel the user asked for may take the keyboard. During a drag the source keeps it.</summary>
    private static bool WantsFocus(IslandPresentation p) => p.IsUserSession && p.Size == IslandSize.Expanded;

    private void UpdateFocus(IslandPresentation before, IslandPresentation now)
    {
        if (WantsFocus(now))
        {
            // Updates to a panel that is already open must not move the focus the user has put somewhere.
            if (WantsFocus(before) && before.Primary?.Kind == now.Primary?.Kind) return;
            var foreground = Win32.GetForegroundWindow();
            if (foreground != _window.Hwnd) _previousForeground = foreground;
            _window.SetActivatable(true);
            Win32.SetForegroundWindow(_window.Hwnd); // Windows may refuse, for example while the Start menu is open
            _ui.TryEnqueue(DispatcherQueuePriority.Low, FocusView);
        }
        else if (WantsFocus(before))
        {
            var hadFocus = Win32.GetForegroundWindow() == _window.Hwnd;
            _window.SetActivatable(false);
            if (hadFocus) Win32.SetForegroundWindow(Win32.IsWindowVisible(_previousForeground) ? _previousForeground : Win32.GetShellWindow());
        }
    }

    /// <summary>
    /// Puts the keyboard focus into the open panel. A panel that was only just built refuses it until it is loaded, and
    /// without a focus the first key, usually Escape, would do nothing.
    /// </summary>
    private async void FocusView()
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            if (_disposed || !WantsFocus(_shown) || _view is not { } view) return;
            // The user, or the view itself, may have put the focus somewhere in the meantime.
            if (attempt > 0 && view.XamlRoot is { } root && IsWithin(FocusManager.GetFocusedElement(root), view)) return;
            // Not every view names an element, and the one it names can be disabled.
            var target = attempt < 5 ? view.InitialFocus : null;
            if ((target ?? FocusManager.FindFirstFocusableElement(view) as UIElement)?.Focus(FocusState.Programmatic) == true) return;
            await Task.Delay(25);
        }
        _log.Info("shell", $"{_shown.Primary?.Kind} did not take the keyboard focus");
    }

    private static bool IsWithin(object? element, DependencyObject ancestor)
    {
        for (var e = element as DependencyObject; e is not null; e = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(e))
            if (e == ancestor) return true;
        return false;
    }

    private void OnActiveChanged(bool active)
    {
        if (!active) CloseLikeFlyout(Win32.GetForegroundWindow());
        // When the last window closes, Windows picks another one, in spite of WS_EX_NOACTIVATE. Keys typed then are not for us.
        else if (!WantsFocus(_shown)) Win32.SetForegroundWindow(Win32.GetShellWindow());
    }

    /// <summary>
    /// Another application came to the front. Being deactivated is not enough to notice it: a panel that Windows did not
    /// let have the keyboard is never deactivated either.
    /// </summary>
    public void OnForegroundChanged(nint window)
    {
        if (Win32.GetWindowThreadProcessId(window, out var pid) != 0 && pid != Environment.ProcessId) CloseLikeFlyout(window);
    }

    /// <summary>
    /// Going anywhere else closes the panel, as with any flyout. A background program can take the front for a
    /// moment, though; OneDrive was seen to while it installed itself. That must not fold away a request while it is read,
    /// so the panel closes only if the front is still somewhere else a moment later.
    /// </summary>
    private void CloseLikeFlyout(nint inFront)
    {
        if (_holds != 0 || _dragCount != 0 || !_shown.IsUserSession) return;
        var kind = Win32.ClassName(inFront); // now, because the window may be gone in a moment; never its title, which is content
        _leave.After(TimeSpan.FromMilliseconds(50), () =>
        {
            if (_disposed || _holds != 0 || _dragCount != 0 || !_shown.IsUserSession) return;
            var stays = Win32.GetForegroundWindow() == _window.Hwnd;
            _log.Info("shell", $"{_shown.Primary?.Kind} {(stays ? "stays open, a window of class" : "closed, a window of class")} {kind} came to the front{(stays ? " for a moment" : "")}");
            if (!stays) _scheduler.CloseUser();
        });
    }

    public void Open(ActivityKind kind) => _scheduler.OpenUser(kind);
    public void Close() => _scheduler.CloseUser();
    public void Toggle(ActivityKind kind)
    {
        if (_scheduler.UserKind == kind) Close(); else Open(kind);
    }

    /// <summary>Opens whatever is on the island now, or home.</summary>
    public void ToggleCurrent()
    {
        if (_shown.IsUserSession) Close(); else OpenShown();
    }

    /// <summary>For a second start of the program: it shows the island, and never closes what is open.</summary>
    public void OpenCurrent()
    {
        if (!_shown.IsUserSession) OpenShown();
    }

    public void Notify(string title, string? detail = null) =>
        _scheduler.Post(new("shell:message", ActivityKind.Notification, ActivityPriority.Completion, IslandSize.Peek, title, detail, TimeSpan.FromSeconds(4)));

    public bool FocusAgentHost(AgentSession session) => _focusHost(session);

    public IDisposable HoldOpen()
    {
        _holds++;
        return new Hold(this);
    }

    private sealed class Hold(IslandShell shell) : IDisposable
    {
        private IslandShell? _shell = shell;
        public void Dispose()
        {
            if (_shell is not { } shell) return;
            _shell = null;
            shell._holds--;
            shell.OnForegroundChanged(Win32.GetForegroundWindow()); // whatever came to the front meanwhile was ignored
        }
    }

    // ---- input --------------------------------------------------------------------------------------------------

    private void WireInput()
    {
        _root.PointerEntered += (_, _) => Hover(true);
        _root.PointerExited += (_, _) => Hover(false);
        _root.PointerCanceled += (_, _) => Hover(false);
        _content.Background = _root.Background;
        _content.Tapped += (_, e) =>
        {
            if (!_shown.IsUserSession && !IsInButton(e.OriginalSource)) OpenShown();
            e.Handled = true;
        };
        _content.RightTapped += (_, e) =>
        {
            if (_shown.IsUserSession) return;
            Open(ActivityKind.Home);
            e.Handled = true;
        };
        _root.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape) return;
            Close();
            e.Handled = true;
        };
        _root.PointerWheelChanged += OnWheel;

        try
        {
            _drop = new FileDropTarget(_window.Hwnd, e => _log.Error("shell", "drag and drop failed", e))
            {
                Entered = OnDragEntered, Left = () => EndDrag(false), Dropped = OnDropped,
            };
        }
        catch (Exception e) { _log.Error("shell", "files cannot be dropped on the island", e); } // everything else still works
    }

    /// <summary>A click on a control inside the island is not a click on the island.</summary>
    private static bool IsInButton(object source)
    {
        for (var e = source as DependencyObject; e is not null; e = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(e))
            if (e is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase) return true;
        return false;
    }

    private void Hover(bool inside)
    {
        _pointerInside = inside;
        _hoverTimer.Stop();
        _hoverTimer.Interval = inside ? HoverIn : HoverOut; // short delays so passing over the island does nothing
        _hoverTimer.Start();
    }

    private void ApplyHover()
    {
        if (_disposed) return;
        _surface.SetHover(_pointerInside && !_shown.IsUserSession);
        _scheduler.SetHover(_pointerInside);
        Remorph();
    }

    private void OpenShown() => OpenActivity(_shown.Primary ?? s_home);

    /// <summary>Opens the panel behind an activity. A notification has none of its own; it leads to what it is about.</summary>
    private void OpenActivity(Activity a)
    {
        var target = a switch
        {
            { Kind: ActivityKind.Notification, Payload: AgentSession } => ActivityKind.Agents,
            { Kind: ActivityKind.Notification, Payload: Core.Usage.UsageWarning } => ActivityKind.Usage,
            { Kind: ActivityKind.Notification } => ActivityKind.None,
            _ => a.Kind,
        };
        if (a.Kind == ActivityKind.Notification) _scheduler.Dismiss(a.Id);
        if (target != ActivityKind.None) Open(target);
    }

    /// <summary>Wheel or two-finger swipe: down expands, up puts away.</summary>
    private void OnWheel(object sender, PointerRoutedEventArgs e)
    {
        if (e.Handled) return; // a list inside the panel is scrolling
        var delta = e.GetCurrentPoint(_root).Properties.MouseWheelDelta;
        if (Math.Sign(delta) != Math.Sign(_wheel)) _wheel = 0;
        _wheel += delta;
        if (Math.Abs(_wheel) < 120) return;
        var down = _wheel < 0;
        _wheel = 0;
        if (_shown.IsUserSession) { if (!down && _shown.Primary?.Kind is ActivityKind.Media or ActivityKind.Home) Close(); }
        else if (down) OpenShown();
        else if (_shown.Primary is { } a) _scheduler.Dismiss(a.Id);
        e.Handled = true;
    }

    /// <summary>Files came over the island. False refuses them.</summary>
    private bool OnDragEntered(int count)
    {
        if (_holds > 0) return false; // our own shelf items being dragged out
        _dragCount = count;
        _scheduler.BeginDrag();
        if (_view is IDropTarget shelf) shelf.SetDropState(true, count);
        return true;
    }

    private async void OnDropped(IReadOnlyList<string> paths)
    {
        EndDrag(paths.Count > 0);
        try
        {
            // The source program waits until this returns, so nothing that can take time may run before the first await.
            if (paths.Count > 0 && FilesDropped is { } handler) await handler(paths);
        }
        catch (Exception ex)
        {
            _log.Error("shell", "adding files failed", ex);
            Notify("Could not add the files");
        }
    }

    private void EndDrag(bool dropped)
    {
        if (_dragCount == 0) return;
        _dragCount = 0;
        if (_view is IDropTarget shelf) shelf.SetDropState(false, 0);
        _scheduler.EndDrag(dropped);
    }

    // ---- environment --------------------------------------------------------------------------------------------

    public void SetFullscreen(bool fullscreen)
    {
        _fullscreen = fullscreen;
        _scheduler.SetFullscreen(fullscreen);
        if (ShouldBeVisible(_shown)) _window.SetVisible(true); else Remorph();
        _log.Info("shell", $"fullscreen={fullscreen}");
    }

    /// <summary>Displays, DPI or work area changed, or Explorer restarted.</summary>
    public void Place()
    {
        var s = _settings.Current;
        // Nothing is connected for a moment while docking; the next display event brings a monitor.
        if (Monitors.Resolve(s.MonitorId) is not { } monitor) return;
        _monitor = monitor;
        _window.Place(monitor, s.Scale, s.OffsetX, s.OffsetY);
        _root.RenderTransform = s.Scale == 1 ? null : new Microsoft.UI.Xaml.Media.ScaleTransform { ScaleX = s.Scale, ScaleY = s.Scale };
        _shadow.Hide();
        OnSettled();
        Placed?.Invoke();
    }

    private void OnSettings(IslandSettings old, IslandSettings now) => _ui.TryEnqueue(() =>
    {
        if (_disposed) return;
        if ((old.AnimationIntensity, old.ReducedMotion, old.BatterySaver) != (now.AnimationIntensity, now.ReducedMotion, now.BatterySaver)) ApplyProfile();
        if ((old.MonitorId, old.OffsetX, old.OffsetY, old.Scale) != (now.MonitorId, now.OffsetX, now.OffsetY, now.Scale)) Place();
        if (old.AlwaysOnTop != now.AlwaysOnTop) _window.SetTopmost(now.AlwaysOnTop);
        if (old.AutoHide != now.AutoHide) Remorph();
        if (old.Fullscreen != now.Fullscreen) SetFullscreen(_fullscreen);
    });

    /// <summary>Animations, contrast or energy saver may have changed. Any thread.</summary>
    public void OnSystem() => _ui.TryEnqueue(() =>
    {
        if (_disposed) return;
        ApplyProfile();
        if (_system.HighContrast == _contrast) return;
        ApplyContrast();
        _views.Clear(); // views read their colors when they are built; the current one is replaced here and leaves as usual
        _satellites.Rebuild();
        Render(_scheduler.Current);
    });

    private void ApplyContrast()
    {
        Tokens.HighContrast = _contrast = _system.HighContrast;
        _surface.SetOutline(Tokens.SurfaceOutline, Tokens.SurfaceOutlineThickness);
    }

    /// <summary>While the PC is locked nobody sees the island, so nothing on it may listen to audio or animate.</summary>
    public void SetAway(bool away)
    {
        if (_disposed || _away == away) return;
        _away = away;
        if (_view is not { } view) return;
        if (away) Deactivate(view);
        else if (_active.Add(view)) view.Activate();
    }

    private void ApplyProfile()
    {
        _surface.Profile = MotionProfile.From(_settings.Current, !SystemState.AnimationsEnabled || (_settings.Current.BatterySaver && _system.EnergySaver));
        _log.Info("probe", $"profile: {_surface.Profile}");
    }

    public void Dispose()
    {
        _disposed = true;
        _scheduler.Changed -= OnScheduler;
        _settings.Changed -= OnSettings;
        _system.Changed -= OnSystem;
        _drop?.Dispose();
        _hoverTimer.Stop();
        _regionCheck.Dispose();
        _leave.Cancel();
        foreach (var v in _active.ToList()) Deactivate(v);
        _transition.Dispose();
        _surface.Dispose();
        _shadow.Dispose();
        _window.Close();
    }
}
