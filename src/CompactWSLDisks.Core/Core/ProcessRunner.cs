using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace CompactWSLDisks.Core;

internal sealed class ProcessResult
{
    public ProcessResult(int exitCode, string stdOut, string stdErr, bool timedOut, TimeSpan duration)
    {
        ExitCode = exitCode;
        StdOut = stdOut;
        StdErr = stdErr;
        TimedOut = timedOut;
        Duration = duration;
    }

    public int ExitCode { get; }

    public string StdOut { get; }

    public string StdErr { get; }

    public bool TimedOut { get; }

    public TimeSpan Duration { get; }

    public bool Success => ExitCode == 0 && !TimedOut;

    /// <summary>Combined output for logging.</summary>
    public string AllOutput => string.IsNullOrWhiteSpace(StdErr) ? StdOut : StdOut + Environment.NewLine + StdErr;
}

/// <summary>
/// Runs external processes and captures their output as raw bytes, because
/// wsl.exe writes UTF-16LE for its own messages but UTF-8 for Linux command
/// output. The encoding is detected per stream.
/// </summary>
internal static class ProcessRunner
{
    public static ProcessResult Run(string fileName, string arguments, TimeSpan timeout, Logger? log = null)
    {
        var psi = new ProcessStartInfo(fileName, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = false,
        };

        // Ask wsl.exe (>= 0.64) to emit UTF-8 instead of UTF-16; harmless for other tools.
        psi.EnvironmentVariables["WSL_UTF8"] = "1";

        log?.Debug($"$ {fileName} {arguments}");
        var sw = Stopwatch.StartNew();

        using var process = new Process { StartInfo = psi };
        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException($"Prozess konnte nicht gestartet werden: {fileName} ({ex.Message})", ex);
        }

        var stdOut = new MemoryStream();
        var stdErr = new MemoryStream();
        Task outTask = process.StandardOutput.BaseStream.CopyToAsync(stdOut);
        Task errTask = process.StandardError.BaseStream.CopyToAsync(stdErr);

        bool timedOut = false;
        if (!process.WaitForExit((int)Math.Min(int.MaxValue, timeout.TotalMilliseconds)))
        {
            timedOut = true;
            try
            {
                process.Kill();
            }
            catch
            {
                // Process may have exited in the meantime.
            }

            process.WaitForExit();
        }

        Task.WaitAll(outTask, errTask);
        sw.Stop();

        var result = new ProcessResult(
            timedOut ? -1 : process.ExitCode,
            Decode(stdOut.ToArray()),
            Decode(stdErr.ToArray()),
            timedOut,
            sw.Elapsed);

        log?.Debug($"  -> ExitCode {result.ExitCode}{(timedOut ? " (Timeout)" : string.Empty)} nach {result.Duration.TotalSeconds:0.0}s");
        return result;
    }

    /// <summary>Starts a process detached (no window, no waiting); returns the PID or null.</summary>
    public static int? StartDetached(string fileName, string arguments, Logger? log = null)
    {
        var psi = new ProcessStartInfo(fileName, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = false,
            RedirectStandardError = false,
            RedirectStandardInput = false,
        };
        psi.EnvironmentVariables["WSL_UTF8"] = "1";

        log?.Debug($"$ (detached) {fileName} {arguments}");
        try
        {
            using var process = Process.Start(psi);
            return process?.Id;
        }
        catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
        {
            log?.Warn($"Hintergrundprozess konnte nicht gestartet werden: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Decodes process output. Detects a UTF-16LE BOM or the typical "every second
    /// byte is zero" pattern of UTF-16LE text; everything else is treated as UTF-8.
    /// </summary>
    internal static string Decode(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0)
        {
            return string.Empty;
        }

        string text;
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            text = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }
        else if (LooksLikeUtf16Le(bytes))
        {
            text = Encoding.Unicode.GetString(bytes);
        }
        else
        {
            int offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            text = new UTF8Encoding(false).GetString(bytes, offset, bytes.Length - offset);
        }

        return text.Replace("\0", string.Empty);
    }

    private static bool LooksLikeUtf16Le(byte[] bytes)
    {
        if (bytes.Length < 2)
        {
            return false;
        }

        int pairs = bytes.Length / 2;
        int zeroHighBytes = 0;
        for (int i = 1; i < bytes.Length; i += 2)
        {
            if (bytes[i] == 0)
            {
                zeroHighBytes++;
            }
        }

        // ASCII-dominated UTF-16LE text has a zero high byte in almost every pair.
        return zeroHighBytes >= pairs * 0.8;
    }
}
