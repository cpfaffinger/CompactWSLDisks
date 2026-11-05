using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using CompactWSLDisks.Cli;
using CompactWSLDisks.Core;
using CompactWSLDisks.VirtualDisk;

namespace CompactWSLDisks.Engine;

/// <summary>
/// Parent side of the elevated helper: starts the helper via UAC, signals it
/// once WSL is stopped, relays its progress and collects the results.
/// </summary>
internal sealed class ElevatedHelperSession : IDisposable
{
    private const int ErrorCancelled = 1223;
    private readonly Logger _log;
    private readonly HelperJob _job;
    private Process? _process;

    private ElevatedHelperSession(Logger log, HelperJob job)
    {
        _log = log;
        _job = job;
    }

    public static string HelperExecutable =>
        Assembly.GetEntryAssembly()?.Location ?? Process.GetCurrentProcess().MainModule?.FileName ?? "CompactWSLDisks.exe";

    public static string DescribeLaunch(string jobDirectory = "<Auftragsverzeichnis>") =>
        Util.PathUtil.QuoteArgument(HelperExecutable) + " " + HelperJob.BuildHelperArguments(jobDirectory) + "  (per UAC erhöht)";

    /// <summary>
    /// Starts the elevated helper. Returns null when the UAC prompt was declined or
    /// the helper could not be started (the error is logged).
    /// </summary>
    public static ElevatedHelperSession? Start(Logger log, IEnumerable<string> vhdxPaths, CompactMethod method, string? logFile, int waitSeconds)
    {
        string dir = HelperJob.CreateJobDirectory();
        var job = new HelperJob(dir);
        var request = new HelperJob.Request
        {
            Method = method,
            LogFile = logFile,
            ParentPid = Process.GetCurrentProcess().Id,
            WaitSeconds = waitSeconds,
        };
        request.Paths.AddRange(vhdxPaths);
        job.WriteRequest(request);

        var psi = new ProcessStartInfo(HelperExecutable, HelperJob.BuildHelperArguments(dir))
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Environment.CurrentDirectory,
        };

        log.Info("Administratorrechte für den Kompaktierungs-Helfer werden per UAC angefordert ...");
        log.Debug("$ (runas) " + DescribeLaunch(dir));
        try
        {
            Process? process = Process.Start(psi);
            if (process == null)
            {
                log.Error("Der erhöhte Helfer konnte nicht gestartet werden.");
                job.TryDelete();
                return null;
            }

            log.Success($"Erhöhter Helfer läuft (PID {process.Id}); er wartet, bis WSL gestoppt ist.");
            return new ElevatedHelperSession(log, job) { _process = process };
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            log.Error("Die Rechteerhöhung wurde abgelehnt (UAC).");
            job.TryDelete();
            return null;
        }
        catch (Exception ex)
        {
            log.Error("Der erhöhte Helfer konnte nicht gestartet werden: " + ex.Message);
            job.TryDelete();
            return null;
        }
    }

    public bool IsAlive => _process != null && !_process.HasExited;

    /// <summary>Tells the helper to compact and waits for the results.</summary>
    public IReadOnlyDictionary<string, CompactResult> Compact(Action<string, double>? progress, TimeSpan timeout, CancellationToken cancellation)
    {
        var results = new Dictionary<string, CompactResult>(StringComparer.OrdinalIgnoreCase);
        if (_process == null || _process.HasExited)
        {
            _log.Error($"Der erhöhte Helfer läuft nicht mehr (Exitcode {_process?.ExitCode}).");
            return results;
        }

        _job.SignalGo();
        DateTime deadline = DateTime.UtcNow + timeout;
        string lastPath = string.Empty;
        double lastPct = -1;

        while (true)
        {
            if (_job.HasResults)
            {
                break;
            }

            if (_process.HasExited)
            {
                // Give the file system a moment: the result file may have been written right before exit.
                Thread.Sleep(300);
                if (!_job.HasResults)
                {
                    _log.Error($"Der erhöhte Helfer hat sich ohne Ergebnis beendet (Exitcode {_process.ExitCode}).");
                    return results;
                }

                break;
            }

            if (cancellation.IsCancellationRequested)
            {
                _job.SignalCancel();
            }

            if (DateTime.UtcNow > deadline)
            {
                _log.Error("Zeitüberschreitung beim Warten auf den erhöhten Helfer.");
                _job.SignalCancel();
                return results;
            }

            if (_job.TryReadProgress(out string path, out double pct) && (path != lastPath || pct != lastPct))
            {
                lastPath = path;
                lastPct = pct;
                progress?.Invoke(path, pct);
            }

            Thread.Sleep(500);
        }

        foreach (HelperJob.Result r in _job.ReadResults())
        {
            results[r.Path] = new CompactResult
            {
                Success = r.Success,
                Error = r.Error,
                Duration = TimeSpan.FromSeconds(r.DurationSeconds),
                WasAttached = r.Attached,
                Method = "erhöhter Helfer",
            };
        }

        _process.WaitForExit(5000);
        return results;
    }

    /// <summary>Tells a waiting helper to exit without compacting.</summary>
    public void Cancel()
    {
        try
        {
            _job.SignalCancel();
        }
        catch
        {
            // best effort
        }
    }

    public void Dispose()
    {
        if (_process != null)
        {
            if (!_process.HasExited)
            {
                Cancel();
                _process.WaitForExit(5000);
            }

            _process.Dispose();
            _process = null;
        }

        _job.TryDelete();
    }
}
