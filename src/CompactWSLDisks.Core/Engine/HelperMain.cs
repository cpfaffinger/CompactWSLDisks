using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using CompactWSLDisks.Cli;
using CompactWSLDisks.Core;
using CompactWSLDisks.VirtualDisk;

namespace CompactWSLDisks.Engine;

/// <summary>
/// Entry point of the elevated compaction helper. It is started by the main
/// process through UAC, waits for the "go" signal (the main process stops WSL in
/// the meantime), compacts the requested files and writes the results.
/// </summary>
internal static class HelperMain
{
    public const int ExitOk = 0;
    public const int ExitError = 1;
    public const int ExitCancelled = 2;
    public const int ExitTimeout = 3;
    public const int ExitNotElevated = 4;

    public static int Run(string jobDirectory, ILogSink? sink)
    {
        if (string.IsNullOrEmpty(jobDirectory) || !Directory.Exists(jobDirectory) || !File.Exists(Path.Combine(jobDirectory, HelperJob.RequestFile)))
        {
            sink?.Write(LogLevel.Error, "Helfer: Auftragsverzeichnis fehlt oder ist unvollständig: " + jobDirectory);
            return ExitError;
        }

        var job = new HelperJob(jobDirectory);
        HelperJob.Request request;
        try
        {
            request = job.ReadRequest();
        }
        catch (Exception ex)
        {
            sink?.Write(LogLevel.Error, "Helfer: Auftrag nicht lesbar: " + ex.Message);
            return ExitError;
        }

        Logger log;
        try
        {
            log = new Logger(verbose: true, logFile: request.LogFile, sink: sink);
        }
        catch (Exception)
        {
            log = new Logger(verbose: true, logFile: null, sink: sink);
        }

        using (log)
        {
            log.Info($"Erhöhter Helfer gestartet als {Environment.UserDomainName}\\{Environment.UserName} (PID {Process.GetCurrentProcess().Id}), Admin: {(Elevation.IsElevated() ? "ja" : "nein")}.");
            if (!Elevation.IsElevated())
            {
                log.Error("Helfer läuft nicht mit Administratorrechten – Abbruch.");
                return ExitNotElevated;
            }

            log.Info($"{request.Paths.Count} Datei(en) angefordert, Methode {request.Method}. Warte auf Startsignal (WSL wird vom Hauptprozess gestoppt) ...");

            DateTime deadline = DateTime.UtcNow.AddSeconds(request.WaitSeconds);
            while (!job.IsGoSignalled)
            {
                if (job.IsCancelSignalled)
                {
                    log.Warn("Helfer: Abbruch durch Hauptprozess, nichts kompaktiert.");
                    return ExitCancelled;
                }

                if (request.ParentPid > 0 && !IsProcessAlive(request.ParentPid))
                {
                    log.Error("Helfer: Hauptprozess ist beendet, nichts kompaktiert.");
                    return ExitCancelled;
                }

                if (DateTime.UtcNow > deadline)
                {
                    log.Error("Helfer: Zeitüberschreitung beim Warten auf das Startsignal.");
                    return ExitTimeout;
                }

                Thread.Sleep(500);
            }

            IVhdxCompactor compactor = request.Method == CompactMethod.Diskpart
                ? new DiskpartCompactor(log)
                : new VirtDiskCompactor(log);

            var results = new List<HelperJob.Result>();
            foreach (string path in request.Paths)
            {
                if (job.IsCancelSignalled)
                {
                    log.Warn($"Helfer: Abbruch – {path} wird nicht kompaktiert.");
                    results.Add(new HelperJob.Result(path, false, 0, false, "abgebrochen"));
                    continue;
                }

                log.Info($"Helfer: kompaktiere {path} ...");
                job.WriteProgress(path, 0);
                CompactResult r = compactor.Compact(path, pct => job.WriteProgress(path, pct));
                job.WriteProgress(path, 100);
                results.Add(new HelperJob.Result(path, r.Success, r.Duration.TotalSeconds, r.WasAttached, r.Error));
                if (r.Success)
                {
                    log.Success($"Helfer: {path} fertig ({r.Duration.TotalSeconds:0.0}s).");
                }
                else
                {
                    log.Error($"Helfer: {path} fehlgeschlagen – {r.Error}");
                }
            }

            try
            {
                job.WriteResults(results);
            }
            catch (Exception ex)
            {
                log.Error("Helfer: Ergebnisdatei konnte nicht geschrieben werden: " + ex.Message);
                return ExitError;
            }

            return ExitOk;
        }
    }

    private static bool IsProcessAlive(int pid)
    {
        try
        {
            using Process p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
