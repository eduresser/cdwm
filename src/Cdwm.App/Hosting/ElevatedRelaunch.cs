using System.IO;
using Cdwm.Core.Manager;
using Cdwm.Platform.Windows.Windowing;

namespace Cdwm.App.Hosting;

// A non-elevated start (Start menu, Explorer) hands over to the installer's logon task, which runs elevated.
public static class ElevatedRelaunch
{
    private const string Area = "elevation";

    // If the task itself came back non-elevated, asking again would relaunch forever.
    private static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(1);

    private static string StampPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CosmicDWM", "relaunch.stamp");

    // An elevated start clears the guard, so quitting and starting again soon after still elevates.
    public static void Arrived(bool elevated, ILog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        if (!elevated)
            return;

        try
        {
            File.Delete(StampPath);
        }
        catch (Exception ex)
        {
            log.Warn(Area, $"clearing the relaunch guard failed ({ex.GetType().Name})");
        }
    }

    // True when the elevated instance is on its way and this process must exit. releaseInstance runs just before
    // the task is asked, so the new process does not find this one's mutex; on false the caller takes it back.
    public static bool TryHandOver(bool elevated, Action releaseInstance, ILog log)
    {
        ArgumentNullException.ThrowIfNull(releaseInstance);
        ArgumentNullException.ThrowIfNull(log);
        if (elevated)
            return false;

        var stamp = StampPath;
        try
        {
            if (File.Exists(stamp) && DateTime.UtcNow - File.GetLastWriteTimeUtc(stamp) < Cooldown)
            {
                log.Warn(Area, "the logon task was asked moments ago and CDWM is still not elevated; continuing without elevation");
                return false;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(stamp)!);
            File.WriteAllBytes(stamp, []);
            File.SetLastWriteTimeUtc(stamp, DateTime.UtcNow);
        }
        catch (Exception ex)
        {
            log.Warn(Area, $"relaunch guard unavailable ({ex.GetType().Name}); not asking for the logon task");
            return false;
        }

        releaseInstance();
        return LogonTaskRunner.TryRun(log);
    }
}
