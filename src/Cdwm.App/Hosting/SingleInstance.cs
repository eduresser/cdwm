using System.Threading;

namespace Cdwm.App.Hosting;

// Local\ is per session and shared by the elevated and non-elevated processes of that session.
public sealed class SingleInstance : IDisposable
{
    public const string MutexName = @"Local\CosmicDWM.Instance";

    private Mutex? _mutex;

    private SingleInstance(Mutex mutex) => _mutex = mutex;

    // Null when another CDWM of this session holds it. Must be released on the thread that acquired it.
    public static SingleInstance? TryAcquire()
    {
        Mutex mutex;
        try
        {
            mutex = new Mutex(false, MutexName);
        }
        catch (UnauthorizedAccessException)
        {
            // An elevated instance's mutex cannot be opened from a non-elevated process: it exists.
            return null;
        }

        try
        {
            if (mutex.WaitOne(0))
                return new SingleInstance(mutex);
        }
        catch (AbandonedMutexException)
        {
            // The previous instance died without releasing it; ownership passes to us.
            return new SingleInstance(mutex);
        }

        mutex.Dispose();
        return null;
    }

    public void Dispose()
    {
        if (_mutex is null)
            return;

        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
        }

        _mutex.Dispose();
        _mutex = null;
    }
}
