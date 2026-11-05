using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace CompactWSLDisks.Core;

internal enum LogLevel
{
    Debug,
    Info,
    Step,
    Success,
    Warn,
    Error,
    DryRun,

    /// <summary>Unformatted line (tables, headings, JSON).</summary>
    Raw,
}

/// <summary>Receives formatted log events – console, WPF window, test output ...</summary>
internal interface ILogSink
{
    void Write(LogLevel level, string message);
}

/// <summary>Colour-coded console output.</summary>
internal sealed class ConsoleLogSink : ILogSink
{
    private readonly bool _useColor = !Console.IsOutputRedirected;

    public void Write(LogLevel level, string message)
    {
        string text;
        ConsoleColor? color;
        switch (level)
        {
            case LogLevel.Step:
                text = "==> " + message;
                color = ConsoleColor.Cyan;
                break;
            case LogLevel.Success:
                text = "  ✔ " + message;
                color = ConsoleColor.Green;
                break;
            case LogLevel.Warn:
                text = "  ! " + message;
                color = ConsoleColor.Yellow;
                break;
            case LogLevel.Error:
                text = "  ✖ " + message;
                color = ConsoleColor.Red;
                break;
            case LogLevel.DryRun:
                text = "  [DRY-RUN] würde ausführen: " + message;
                color = ConsoleColor.Magenta;
                break;
            case LogLevel.Debug:
                text = "      " + message;
                color = ConsoleColor.DarkGray;
                break;
            case LogLevel.Raw:
                text = message;
                color = null;
                break;
            default:
                text = "    " + message;
                color = null;
                break;
        }

        if (_useColor && color.HasValue)
        {
            ConsoleColor previous = Console.ForegroundColor;
            Console.ForegroundColor = color.Value;
            Console.WriteLine(text);
            Console.ForegroundColor = previous;
        }
        else
        {
            Console.WriteLine(text);
        }
    }
}

/// <summary>Logger that fans out to a sink and an optional log file.</summary>
internal sealed class Logger : IDisposable
{
    private readonly object _sync = new object();
    private readonly bool _verbose;
    private readonly ILogSink _sink;
    private StreamWriter? _file;

    public Logger(bool verbose, string? logFile, ILogSink? sink = null)
    {
        _verbose = verbose;
        _sink = sink ?? new ConsoleLogSink();

        if (!string.IsNullOrWhiteSpace(logFile))
        {
            string full = Path.GetFullPath(logFile);
            string? dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            // Shared read/write so that a second instance (e.g. the elevated child) can still open the file.
            // UTF-8 with BOM so that Notepad/PowerShell display umlauts correctly.
            // Each line is written with a single Write call (see AppendLine) so that two processes
            // (main process and elevated helper) appending concurrently cannot interleave within a line.
            var stream = new FileStream(full, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            _file = new StreamWriter(stream, new UTF8Encoding(true), 1 << 16) { AutoFlush = true };
            AppendLine(string.Empty);
            AppendLine("===== CompactWSLDisks gestartet: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                       + " (" + Environment.UserName + ", PID " + System.Diagnostics.Process.GetCurrentProcess().Id + ") =====");
            LogFilePath = full;
        }
    }

    public string? LogFilePath { get; }

    public bool IsVerbose => _verbose;

    public void Step(string message) => Write(LogLevel.Step, message);

    public void Info(string message) => Write(LogLevel.Info, message);

    public void Success(string message) => Write(LogLevel.Success, message);

    public void Warn(string message) => Write(LogLevel.Warn, message);

    public void Error(string message) => Write(LogLevel.Error, message);

    public void DryRun(string message) => Write(LogLevel.DryRun, message);

    public void Debug(string message)
    {
        if (_verbose)
        {
            Write(LogLevel.Debug, message);
        }
        else
        {
            WriteFileOnly(LogLevel.Debug, message);
        }
    }

    /// <summary>Writes a line without prefix or colour (tables, headings).</summary>
    public void Raw(string message = "") => Write(LogLevel.Raw, message);

    /// <summary>Writes multi-line command output indented, only in verbose mode (always to file).</summary>
    public void CommandOutput(string output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return;
        }

        foreach (string line in output.Replace("\r\n", "\n").Split('\n'))
        {
            if (line.Trim().Length == 0)
            {
                continue;
            }

            Debug("| " + line.TrimEnd());
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_file != null)
            {
                AppendLine("===== Ende: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                           + " (PID " + System.Diagnostics.Process.GetCurrentProcess().Id + ") =====");
                _file.Dispose();
                _file = null;
            }
        }
    }

    private void Write(LogLevel level, string message)
    {
        lock (_sync)
        {
            try
            {
                _sink.Write(level, message);
            }
            catch
            {
                // A failing sink must never break the run; the file still gets the line.
            }

            WriteFileOnly(level, message);
        }
    }

    private void WriteFileOnly(LogLevel level, string message)
    {
        lock (_sync)
        {
            if (_file == null)
            {
                return;
            }

            if (level == LogLevel.Raw)
            {
                AppendLine(message);
                return;
            }

            string tag = level switch
            {
                LogLevel.Debug => "DBG ",
                LogLevel.Step => "STEP",
                LogLevel.Success => "OK  ",
                LogLevel.Warn => "WARN",
                LogLevel.Error => "ERR ",
                LogLevel.DryRun => "DRY ",
                _ => "INFO",
            };

            string prefix = level == LogLevel.DryRun ? "würde ausführen: " : string.Empty;
            AppendLine(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " [" + tag + "] " + prefix + message);
        }
    }

    /// <summary>Writes one complete line (including newline) with a single Write call.</summary>
    private void AppendLine(string line)
    {
        if (_file == null)
        {
            return;
        }

        // Multi-line messages are flattened to keep one event per line.
        if (line.IndexOf('\n') >= 0)
        {
            line = line.Replace("\r\n", "\n").Replace('\n', ' ');
        }

        _file.Write(line + Environment.NewLine);
    }
}
