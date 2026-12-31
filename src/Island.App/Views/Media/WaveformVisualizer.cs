using System.Numerics;
using Island.App.Controls;
using Island.App.Motion;
using Island.Core.Media;
using Island.Core.Settings;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;

namespace Island.App.Views.Media;

/// <summary>
/// Rounded bars that show real audio levels. When there is no audio to read, or motion is unwanted, it shows three
/// dots instead and calls itself "Playing", so that decoration is never presented as sound.
/// Audio is captured only while this control is active, playing and showing bars.
/// </summary>
public sealed partial class WaveformVisualizer : Grid
{
    private const float BarWidth = 3, Gap = 3, DotSize = 4, DotGap = 4;
    private static readonly TimeSpan FrameTime = TimeSpan.FromMilliseconds(16);
    private static readonly TimeSpan ProbeTime = TimeSpan.FromMilliseconds(500);
    private const int FramesUntilDots = 25; // opening the audio stream takes a moment

    private readonly ISpectrumService _spectrum;
    private readonly CompositionColorBrush _brush;
    private readonly Compositor _compositor;
    private readonly ShapeVisual _bars;
    private readonly ContainerVisual _dots, _root;
    private readonly List<CompositionRoundedRectangleGeometry> _geometry = [];
    private readonly float[] _bands;
    private readonly DispatcherQueueTimer _timer;
    private float[] _levels = [];
    private bool _active, _playing, _capturing, _showsBars, _breathing;
    private bool _audioExpected = true; // false once a stream turned out not to be available
    private int _emptyReads;
    private VisualizerMode _mode;
    private bool _still;

    public WaveformVisualizer(ISpectrumService spectrum, CompositionColorBrush brush)
    {
        (_spectrum, _brush) = (spectrum, brush);
        _bands = new float[spectrum.BandCount];
        _compositor = brush.Compositor;
        _root = _compositor.CreateContainerVisual();
        _bars = _compositor.CreateShapeVisual();
        _dots = _compositor.CreateContainerVisual();
        _root.Children.InsertAtTop(_bars);
        _root.Children.InsertAtTop(_dots);
        for (var i = 0; i < 3; i++)
        {
            var geometry = _compositor.CreateEllipseGeometry();
            geometry.Radius = new(DotSize / 2);
            geometry.Center = new(DotSize / 2);
            var shape = _compositor.CreateSpriteShape(geometry);
            shape.FillBrush = brush;
            var dot = _compositor.CreateShapeVisual();
            dot.Size = new(DotSize);
            dot.Offset = new(i * (DotSize + DotGap), 0, 0);
            dot.Shapes.Add(shape);
            _dots.Children.InsertAtTop(dot);
        }
        _dots.Size = new(3 * DotSize + 2 * DotGap, DotSize);
        ElementCompositionPreview.SetElementChildVisual(this, _root);
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Tick += (_, _) => Tick();
        ShowBars(false);
    }

    public static double WidthFor(int bars) => bars * BarWidth + (bars - 1) * Gap;

    /// <summary>Sets the size of the control to fit this many bars.</summary>
    public void SetShape(int bars, double height)
    {
        var size = new Vector2((float)WidthFor(bars), (float)height);
        (Width, Height) = (size.X, size.Y);
        _root.Size = _bars.Size = size;
        _dots.Offset = new((size.X - _dots.Size.X) / 2, (size.Y - _dots.Size.Y) / 2, 0);
        if (bars == _geometry.Count) { Draw(); return; }
        _bars.Shapes.Clear();
        _geometry.Clear();
        _levels = new float[bars];
        for (var i = 0; i < bars; i++)
        {
            var geometry = _compositor.CreateRoundedRectangleGeometry();
            geometry.CornerRadius = new(BarWidth / 2);
            var shape = _compositor.CreateSpriteShape(geometry);
            shape.FillBrush = _brush;
            _bars.Shapes.Add(shape);
            _geometry.Add(geometry);
        }
        Draw();
    }

    /// <param name="still">Reduced motion or energy saver: nothing moves and no audio is captured.</param>
    public void Configure(VisualizerMode mode, bool still)
    {
        (_mode, _still) = (mode, still);
        Visibility = mode == VisualizerMode.Off ? Microsoft.UI.Xaml.Visibility.Collapsed : Microsoft.UI.Xaml.Visibility.Visible;
        Update();
    }

    public void SetPlaying(bool playing)
    {
        if (_playing == playing) return;
        _playing = playing;
        Update();
    }

    public void Activate() { _active = true; Update(); }

    public void Deactivate()
    {
        _active = false;
        Update();
        _timer.Stop();
    }

    private void Update()
    {
        var capture = _active && _playing && !_still && _mode == VisualizerMode.Automatic;
        if (capture != _capturing)
        {
            _capturing = capture;
            _emptyReads = 1; // the first levels count as news, see Tick
            if (capture) _spectrum.Start(); else _spectrum.Stop();
            if (capture && _audioExpected) ShowBars(true); // flat until the first levels arrive
        }
        if (capture || (_showsBars && !_still && _mode == VisualizerMode.Automatic))
        {
            // After a pause the timer runs on until the bars have settled.
            _timer.Interval = FrameTime;
            _timer.Start();
        }
        else
        {
            _timer.Stop();
            ShowBars(false);
        }
        Breathe();
        Describe();
    }

    private void Tick()
    {
        var live = _capturing && _spectrum.TryRead(_bands);
        if (live)
        {
            if (_emptyReads > 0) Describe();
            _emptyReads = 0;
            _audioExpected = true;
            _timer.Interval = FrameTime;
            ShowBars(true);
            for (var i = 0; i < _levels.Length; i++) _levels[i] = LevelOf(i);
        }
        else if (_capturing && ++_emptyReads > FramesUntilDots)
        {
            ShowBars(_audioExpected = false);
            _timer.Interval = ProbeTime; // only to notice when audio becomes readable
            return;
        }
        else
        {
            float peak = 0;
            foreach (ref var level in _levels.AsSpan()) peak = Math.Max(peak, level *= 0.8f);
            if (!_capturing && peak < 0.01f)
            {
                Array.Clear(_levels);
                _timer.Stop();
            }
        }
        Draw();
    }

    /// <summary>A few bars run from bass to treble; a wide row has the bass in the middle and falls off to both sides.</summary>
    private float LevelOf(int bar)
    {
        var count = _levels.Length;
        double at, width;
        if (count <= 8) (at, width) = ((double)bar / count, 1.0 / count);
        else
        {
            var half = (count - 1) / 2.0;
            (at, width) = (Math.Abs(bar - half) / (half + 1), 1 / (half + 1));
        }
        int from = (int)(at * _bands.Length), to = Math.Max(from + 1, (int)((at + width) * _bands.Length));
        float sum = 0;
        for (var b = from; b < to; b++) sum += _bands[Math.Min(b, _bands.Length - 1)];
        return sum / (to - from);
    }

    private void Draw()
    {
        for (var i = 0; i < _geometry.Count; i++)
        {
            var height = MathF.Round((BarWidth + (_bars.Size.Y - BarWidth) * _levels[i]) * 2) / 2;
            if (_geometry[i].Size.Y == height && _geometry[i].Offset.Y == (_bars.Size.Y - height) / 2) continue;
            _geometry[i].Size = new(BarWidth, height);
            _geometry[i].Offset = new(i * (BarWidth + Gap), (_bars.Size.Y - height) / 2);
        }
    }

    private void ShowBars(bool show)
    {
        _bars.IsVisible = show;
        _dots.IsVisible = !show;
        if (show == _showsBars) return;
        _showsBars = show;
        Breathe();
        Describe();
    }

    /// <summary>The dots fade in turn, run by the compositor alone.</summary>
    private void Breathe()
    {
        var breathe = _active && _playing && !_still && !_showsBars && _mode != VisualizerMode.Off;
        _dots.Opacity = _playing ? 1 : 0.5f;
        if (breathe == _breathing) return;
        _breathing = breathe;
        var i = 0;
        foreach (var dot in _dots.Children)
        {
            if (breathe)
            {
                var fade = _compositor.CreateScalarKeyFrameAnimation();
                fade.InsertKeyFrame(0, 0.35f);
                fade.InsertKeyFrame(0.5f, 1);
                fade.InsertKeyFrame(1, 0.35f);
                fade.Duration = TimeSpan.FromSeconds(1.8);
                fade.DelayTime = TimeSpan.FromSeconds(0.25 * i++);
                fade.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
                fade.IterationBehavior = AnimationIterationBehavior.Forever;
                dot.StartAnimation("Opacity", fade);
            }
            else
            {
                dot.StopAnimation("Opacity");
                dot.Opacity = 1;
            }
        }
    }

    private void Describe()
    {
        var text = !_playing ? "Paused" : _showsBars ? _spectrum.Source switch
        {
            SpectrumSource.ProcessLoopback => "Audio levels of this app",
            SpectrumSource.SystemLoopback => "Audio levels of all sound on this PC",
            _ => "Playing",
        } : "Playing";
        if (AutomationProperties.GetName(this) == text) return;
        AutomationProperties.SetName(this, text);
        ToolTipService.SetToolTip(this, text);
    }
}
