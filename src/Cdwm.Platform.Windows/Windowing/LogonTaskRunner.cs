using System.Diagnostics;
using Cdwm.Core.Manager;

namespace Cdwm.Platform.Windows.Windowing;

// Asks Task Scheduler to start the installer's logon task, which runs CDWM with the user's highest privileges.
public static class LogonTaskRunner
{
    public const string TaskName = "CosmicDWM";

    private const string Area = "elevation";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    // False when the task is missing, disabled or refused; the caller then keeps running as it is.
    public static bool TryRun(ILog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        try
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            start.ArgumentList.Add("/Run");
            start.ArgumentList.Add("/TN");
            start.ArgumentList.Add(TaskName);

            using var process = Process.Start(start);
            if (process is null)
            {
                log.Warn(Area, "Task Scheduler could not be asked to start the logon task");
                return false;
            }

            // Drained so a chatty schtasks never blocks on a full pipe.
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(Timeout))
            {
                log.Warn(Area, "Task Scheduler did not answer in time; continuing without elevation");
                TryKill(process);
                return false;
            }

            Task.WaitAll([output, error], Timeout);
            if (process.ExitCode == 0)
            {
                log.Info(Area, "logon task started; handing over to the elevated instance");
                return true;
            }

            log.Info(Area, $"logon task not started (schtasks exit code {process.ExitCode}); continuing without elevation");
            return false;
        }
        catch (Exception ex)
        {
            log.Warn(Area, $"starting the logon task failed ({ex.GetType().Name}: {ex.Message}); continuing without elevation");
            return false;
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            process.Kill();
        }
        catch (Exception)
        {
        }
    }
}
