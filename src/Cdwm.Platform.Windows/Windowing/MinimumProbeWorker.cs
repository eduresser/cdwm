using System.Collections.Concurrent;
using System.Diagnostics;
using Cdwm.Core.Geometry;
using Cdwm.Core.Manager;

namespace Cdwm.Platform.Windows.Windowing;

// The probe waits for the app, which is often still busy right after it opened its window: on its own thread, a slow
// app delays only its own minimum, never the placement of other windows.
internal sealed class MinimumProbeWorker : IDisposable
{
    private const string Area = "minimums";
    private const int SlowProbeMs = 100;
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(2);

    private readonly MinimumProbe _probe;
    private readonly WindowSnapshotReader _reader;
    private readonly Action<CoreEvent> _report;
    private readonly ILog _log;
    private readonly BlockingCollection<(WindowId Window, Rect RestoreTo)> _queue = new();
    private readonly object _startLock = new();

    private Thread? _thread;

    public MinimumProbeWorker(MinimumProbe probe, WindowSnapshotReader reader, Action<CoreEvent> report, ILog log)
    {
        _probe = probe;
        _reader = reader;
        _report = report;
        _log = log;
    }

    public void Enqueue(WindowId window, Rect restoreTo)
    {
        lock (_startLock)
        {
            if (_queue.IsAddingCompleted)
                return;
            _thread ??= StartThread();
            _queue.Add((window, restoreTo));
        }
    }

    public void Dispose()
    {
        Thread? thread;
        lock (_startLock)
        {
            if (_queue.IsAddingCompleted)
                return;
            _queue.CompleteAdding();
            thread = _thread;
        }

        if (thread is not null && thread != Thread.CurrentThread && !thread.Join(StopTimeout))
            _log.Warn(Area, "probe thread did not stop in time");
    }

    private Thread StartThread()
    {
        var thread = new Thread(Run) { IsBackground = true, Name = "cdwm-minimums" };
        thread.Start();
        return thread;
    }

    private void Run()
    {
        foreach (var (window, restoreTo) in _queue.GetConsumingEnumerable())
        {
            try
            {
                ProbeOne(window, restoreTo);
            }
            catch (Exception ex)
            {
                _log.Error(Area, $"probing window {window} failed", ex);
            }
        }
    }

    private void ProbeOne(WindowId window, Rect restoreTo)
    {
        if (_probe.WasProbed(window) || _reader.Read(window) is not { } snapshot)
            return;

        // Another window of its kind was measured while this one waited.
        if (snapshot.DeclaredLimits is { } shared)
        {
            if (shared.Min.Width > 0)
                _report(new MinimumMeasured(window, shared));
            return;
        }

        var started = Stopwatch.GetTimestamp();
        var limits = _probe.Probe(snapshot, restoreTo);
        var elapsedMs = (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (elapsedMs >= SlowProbeMs)
            _log.Info(Area, $"probing window {window} ({snapshot.ProcessName}, {snapshot.ClassName}) took {elapsedMs} ms");
        if (limits is { Min.Width: > 0 } found)
            _report(new MinimumMeasured(window, found));
    }
}
