using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Cdwm.Core.Manager;
using Cdwm.Core.Settings;

namespace Cdwm.App.Hosting;

// The running instance listens; a second launch sends one line ("open" / "quit") and exits.
public sealed class ActivationPipe : IDisposable
{
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(2);

    private const string Area = "activation";
    private const int MaxLineBytes = 64;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);
    private const int ReportEvery = 60;

    private readonly Action<ActivationCommand> _received;
    private readonly ILog _log;
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;
    private int _failures;

    private ActivationPipe(Action<ActivationCommand> received, ILog log)
    {
        _received = received;
        _log = log;
    }

    // Per user, so another account's session can never reach this instance.
    public static string PipeName => "CosmicDWM." + CurrentUserSid();

    // received runs on a pool thread.
    public static ActivationPipe Listen(Action<ActivationCommand> received, ILog log)
    {
        ArgumentNullException.ThrowIfNull(received);
        ArgumentNullException.ThrowIfNull(log);
        var pipe = new ActivationPipe(received, log);
        pipe._loop = Task.Run(pipe.ServeAsync);
        return pipe;
    }

    public static bool TrySend(ActivationCommand command, ILog log)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(log);
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.None);
            client.Connect(ConnectTimeout);
            client.Write(Encoding.UTF8.GetBytes(command.Line + "\n"));
            client.Flush();
            return true;
        }
        catch (Exception ex)
        {
            log.Error(Area, $"the running instance did not take the '{command.Line}' command ({ex.GetType().Name}: {ex.Message})");
            return false;
        }
    }

    public void Dispose()
    {
        if (_stop.IsCancellationRequested)
            return;

        _stop.Cancel();
        try
        {
            _loop?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception ex)
        {
            _log.Warn(Area, $"stopping the activation pipe failed ({ex.GetType().Name})");
        }

        _stop.Dispose();
    }

    private async Task ServeAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = Create();
                _failures = 0;
                while (!_stop.IsCancellationRequested)
                    await ServeOneAsync(server).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                if (_failures++ % ReportEvery == 0)
                    _log.Error(Area, $"activation pipe unavailable (attempt {_failures}); retrying", ex);
                await DelayAsync().ConfigureAwait(false);
            }
            finally
            {
                server?.Dispose();
            }
        }
    }

    private async Task ServeOneAsync(NamedPipeServerStream server)
    {
        await server.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
        try
        {
            var line = await ReadLineAsync(server).ConfigureAwait(false);
            if (ActivationCommand.TryParseLine(line, out var command))
            {
                _log.Info(Area, $"received '{command.Line}'");
                _received(command);
            }
            else
            {
                _log.Warn(Area, $"ignored an unknown activation message ({line?.Length ?? 0} chars)");
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException && !_stop.IsCancellationRequested)
        {
            _log.Warn(Area, $"activation client went away ({ex.GetType().Name})");
        }
        finally
        {
            if (server.IsConnected)
                server.Disconnect();
        }
    }

    private async Task<string?> ReadLineAsync(NamedPipeServerStream server)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        timeout.CancelAfter(ReadTimeout);
        var buffer = new byte[MaxLineBytes];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await server.ReadAsync(buffer.AsMemory(length), timeout.Token).ConfigureAwait(false);
            if (read == 0)
                break;
            length += read;
            if (Array.IndexOf(buffer, (byte)'\n', 0, length) >= 0)
                break;
        }

        if (length == 0)
            return null;
        var text = Encoding.UTF8.GetString(buffer, 0, length);
        var end = text.IndexOf('\n');
        return end < 0 ? text : text[..end];
    }

    // DACL: this user (and SYSTEM) only. Medium label without no-write-up, so a non-elevated Start menu launch
    // can reach an elevated instance. One instance, created first, so nobody can squat the name meanwhile.
    private NamedPipeServerStream Create()
    {
        var sid = CurrentUserSid();
        try
        {
            return Create($"D:P(A;;FRFW;;;{sid})(A;;FA;;;SY)S:(ML;;NW;;;ME)");
        }
        catch (Exception ex) when (ex is not IOException)
        {
            _log.Warn(Area, $"activation pipe label rejected ({ex.GetType().Name}); using the user-only access list alone");
            return Create($"D:P(A;;FRFW;;;{sid})(A;;FA;;;SY)");
        }
    }

    private static NamedPipeServerStream Create(string sddl)
    {
        var security = new PipeSecurity();
        security.SetSecurityDescriptorSddlForm(sddl);
        return NamedPipeServerStreamAcl.Create(
            PipeName,
            PipeDirection.In,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance,
            MaxLineBytes,
            MaxLineBytes,
            security);
    }

    private async Task DelayAsync()
    {
        try
        {
            await Task.Delay(RetryDelay, _stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static string CurrentUserSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value ?? throw new InvalidOperationException("The current user has no SID.");
    }
}
