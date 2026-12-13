using System.Diagnostics;
using Cdwm.Core.Animation;
using Cdwm.Core.Geometry;
using Cdwm.Core.Manager;
using Cdwm.Platform.Windows.Interop;

namespace Cdwm.Platform.Windows.Windowing;

// Slides real windows in steps on its own thread so neither the manager nor the UI thread waits for apps.
// Frames are issued under the lock: once Cancel returns, no older step can be posted after the caller's placement.
internal sealed class WindowAnimator : IDisposable
{
    private const string Area = "animator";
    private const int FallbackFrameMs = 16;
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(2);

    private readonly WindowPlacer _placer;
    private readonly ILog _log;
    private readonly Dictionary<WindowId, Slide> _slides = [];
    private readonly List<WindowId> _finished = [];
    private readonly AutoResetEvent _wake = new(false);
    private readonly object _gate = new();

    private Thread? _thread;
    private bool _disposed;

    public WindowAnimator(WindowPlacer placer, ILog log)
    {
        ArgumentNullException.ThrowIfNull(placer);
        ArgumentNullException.ThrowIfNull(log);
        _placer = placer;
        _log = log;
    }

    // Windows' "Animation effects" switch; read per placement because it is cheap and can change at any time.
    public static unsafe bool EffectsOn()
    {
        int on;
        return !Native.SystemParametersInfoW(Native.SPI_GETCLIENTAREAANIMATION, 0, &on, 0) || on != 0;
    }

    // False when the window cannot slide (gone, minimized, maximized, frame unreadable): the caller places it at once.
    public bool Animate(WindowId window, Rect target, int durationMs)
    {
        lock (_gate)
        {
            if (_disposed)
                return false;

            var now = NowMs();
            if (_slides.TryGetValue(window, out var sliding))
            {
                sliding.Timeline = sliding.Timeline.Retarget(target, now, durationMs);
                return true;
            }

            if (WindowPlacer.ReadFrame((nint)window.Value) is not var (visible, shadow))
                return false;

            _slides[window] = new Slide(new PlacementAnimation(visible, target, now, durationMs), shadow);
            EnsureThread();
        }

        _wake.Set();
        return true;
    }

    public void Cancel(WindowId window)
    {
        lock (_gate)
            _slides.Remove(window);
    }

    // Windows stay wherever the last step left them.
    public void Dispose()
    {
        Thread? thread;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _slides.Clear();
            thread = _thread;
        }

        _wake.Set();
        if (thread is not null && thread != Thread.CurrentThread && !thread.Join(StopTimeout))
            _log.Warn(Area, "animator thread did not stop in time");
    }

    private void EnsureThread()
    {
        if (_thread is not null)
            return;
        _thread = new Thread(Run) { IsBackground = true, Name = "cdwm-animator" };
        _thread.Start();
    }

    private void Run()
    {
        while (true)
        {
            bool idle;
            lock (_gate)
            {
                if (_disposed)
                    return;
                idle = _slides.Count == 0;
            }

            try
            {
                if (idle)
                    _wake.WaitOne();
                else
                    WaitForFrame();
                StepAll();
            }
            catch (Exception ex)
            {
                _log.Error(Area, "animation frame failed", ex);
                Thread.Sleep(FallbackFrameMs);
            }
        }
    }

    // Paced by the compositor; DwmFlush fails without composition and can return at once in some VMs.
    private static void WaitForFrame()
    {
        var started = Stopwatch.GetTimestamp();
        if (Native.Failed(Native.DwmFlush()) || Stopwatch.GetElapsedTime(started).TotalMilliseconds < 1)
            Thread.Sleep(FallbackFrameMs);
    }

    private void StepAll()
    {
        lock (_gate)
        {
            if (_disposed || _slides.Count == 0)
                return;

            var now = NowMs();
            _finished.Clear();
            foreach (var (window, slide) in _slides)
            {
                if (!StepOne(window, slide, now))
                    _finished.Add(window);
            }

            foreach (var window in _finished)
                _slides.Remove(window);
        }
    }

    // False when the slide is over: landed, window gone, or the step failed.
    private bool StepOne(WindowId window, Slide slide, long now)
    {
        var hwnd = (nint)window.Value;
        try
        {
            if (!Native.IsWindow(hwnd))
                return false;

            if (slide.Timeline.IsDone(now))
            {
                _placer.Place(window, slide.Timeline.To, restoreFirst: false);
                return false;
            }

            var rect = slide.Timeline.At(now);
            if (rect == slide.Shown)
                return true;

            slide.Shown = rect;
            if (WindowPlacer.Step(hwnd, rect, slide.Shadow))
                return true;

            _placer.Place(window, slide.Timeline.To, restoreFirst: false);
            return false;
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"sliding window {window} to {slide.Timeline.To} failed", ex);
            return false;
        }
    }

    private static long NowMs() => (long)Stopwatch.GetElapsedTime(0).TotalMilliseconds;

    private sealed class Slide(PlacementAnimation timeline, WindowPlacer.Shadow shadow)
    {
        public PlacementAnimation Timeline { get; set; } = timeline;

        public WindowPlacer.Shadow Shadow { get; } = shadow;

        public Rect Shown { get; set; } = timeline.From;
    }
}
