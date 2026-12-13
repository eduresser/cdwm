using System.Globalization;
using System.IO;
using System.Text;
using Cdwm.Core.Manager;

namespace Cdwm.App.Hosting;

// One file per day; thread-safe; never throws (a log that fails must not take CDWM down with it).
public sealed class FileLog : ILog, IDisposable
{
    public const long MaxBytesPerDay = 10L * 1024 * 1024;

    private const string Prefix = "cdwm-";
    private const string Extension = ".log";
    private const string DayFormat = "yyyyMMdd";
    private const int RetentionDays = 7;

    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly string _directory;
    private readonly object _gate = new();
    private StreamWriter? _writer;
    private DateTime _day;
    private long _written;
    private bool _full;
    private bool _disposed;

    public FileLog(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = directory;
        DeleteOldFiles(DateTime.Now.Date);
    }

    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CosmicDWM", "logs");

    public void Info(string area, string message) => Write("INFO", area, message, null);

    public void Warn(string area, string message) => Write("WARN", area, message, null);

    public void Error(string area, string message, Exception? exception = null) => Write("ERROR", area, message, exception);

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            CloseWriter();
        }
    }

    private void Write(string level, string area, string message, Exception? exception)
    {
        try
        {
            var now = DateTimeOffset.Now;
            var line = Format(now, level, area, message, exception);
            lock (_gate)
            {
                if (_disposed || !EnsureWriter(now.Date) || _full)
                    return;

                var bytes = Utf8.GetByteCount(line) + Environment.NewLine.Length;
                if (_written + bytes > MaxBytesPerDay)
                {
                    _full = true;
                    return;
                }

                // A forwarding launch writes to the same file; append after whatever it wrote.
                _writer!.BaseStream.Seek(0, SeekOrigin.End);
                _writer.WriteLine(line);
                _written += bytes;
            }
        }
        catch (Exception)
        {
            // Nowhere left to report it; the next line tries a fresh file.
            lock (_gate)
                CloseWriter();
        }
    }

    // One event per line: exception text has its line breaks folded.
    private static string Format(DateTimeOffset now, string level, string area, string message, Exception? exception)
    {
        var text = new StringBuilder()
            .Append(now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture))
            .Append(' ').Append(level)
            .Append(' ').Append(Fold(string.IsNullOrWhiteSpace(area) ? "-" : area.Replace(' ', '-')))
            .Append(' ').Append(Fold(message));
        if (exception is not null)
            text.Append(" | ").Append(Fold(exception.ToString()));
        return text.ToString();
    }

    private static string Fold(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : text.ReplaceLineEndings(" | ");

    private bool EnsureWriter(DateTime day)
    {
        if (_writer is not null && day == _day)
            return true;

        CloseWriter();
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, Prefix + day.ToString(DayFormat, CultureInfo.InvariantCulture) + Extension);
        var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        _writer = new StreamWriter(stream, Utf8) { AutoFlush = true };
        _day = day;
        _written = stream.Length;
        _full = _written >= MaxBytesPerDay;
        return true;
    }

    private void CloseWriter()
    {
        try
        {
            _writer?.Dispose();
        }
        catch (Exception)
        {
        }

        _writer = null;
    }

    private void DeleteOldFiles(DateTime today)
    {
        try
        {
            if (!Directory.Exists(_directory))
                return;

            var oldest = today.AddDays(-RetentionDays);
            foreach (var path in Directory.EnumerateFiles(_directory, Prefix + "*" + Extension))
            {
                var stamp = Path.GetFileNameWithoutExtension(path)[Prefix.Length..];
                if (DateTime.TryParseExact(stamp, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                    && day < oldest)
                {
                    TryDelete(path);
                }
            }
        }
        catch (Exception)
        {
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception)
        {
        }
    }
}
