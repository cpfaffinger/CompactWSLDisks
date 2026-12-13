using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using CompactWSLDisks.Cli;
using CompactWSLDisks.Core;
using CompactWSLDisks.Util;
using CompactWSLDisks.VirtualDisk;
using CompactWSLDisks.Wsl;

namespace CompactWSLDisks.Engine;

/// <summary>Orchestrates discovery, analysis, trim, shutdown, compaction and restart.</summary>
internal sealed class CompactionEngine
{
    private readonly Options _options;
    private readonly Logger _log;
    private readonly WslCli _wsl;
    private readonly DateTime _started = DateTime.Now;
    private readonly List<string> _previouslyRunning = new List<string>();
    private readonly List<string> _startupWarnings = new List<string>();
    private string? _wslVersion;
    private ElevatedHelperSession? _helper;

    public CompactionEngine(Options options, Logger log)
    {
        _options = options;
        _log = log;
        _wsl = new WslCli(log);
    }

    /// <summary>Adds a warning that is printed right after the header (e.g. "running without admin rights").</summary>
    public void AddStartupWarning(string message) => _startupWarnings.Add(message);

    /// <summary>
    /// Asked before WSL is stopped (argument: number of disks). When null, the console
    /// prompt is used. Not consulted for dry runs or when <c>--yes</c> is set.
    /// </summary>
    public Func<int, bool>? ConfirmHandler { get; set; }

    /// <summary>Compaction progress per disk (0..100). When null, progress is drawn on the console.</summary>
    public Action<DiskCandidate, double>? ProgressHandler { get; set; }

    /// <summary>Cooperative cancellation; checked between steps (a running CompactVirtualDisk call is not interrupted).</summary>
    public CancellationToken CancellationToken { get; set; }

    /// <summary>Raised once the analysis is complete (sizes, usage, estimates).</summary>
    public event Action<IReadOnlyList<DiskCandidate>>? Analysed;

    /// <summary>Raised whenever trim/compact/restart state of a disk changed.</summary>
    public event Action<DiskCandidate>? CandidateChanged;

    /// <summary>Raised when a new phase starts (text for status displays).</summary>
    public event Action<string>? PhaseChanged;

    public IReadOnlyList<string> PreviouslyRunning => _previouslyRunning;

    private bool IsDryRun => _options.Mode == RunMode.DryRun;

    private bool IsCancelled => CancellationToken.IsCancellationRequested;

    private void Phase(string title)
    {
        _log.Step(title);
        PhaseChanged?.Invoke(title);
    }

    public int Run()
    {
        PrintHeader();

        if (!_wsl.IsAvailable)
        {
            _log.Error($"wsl.exe wurde nicht gefunden ({_wsl.ExecutablePath}). Ist WSL installiert?");
            return ExitCodes.Error;
        }

        _wslVersion = _wsl.GetVersionLine();
        _log.Info("WSL: " + (_wslVersion ?? "Version nicht ermittelbar (altes WSL ohne --version?)"));

        // Phase 1: discovery
        List<DiskCandidate> candidates = Discover();
        if (candidates.Count == 0)
        {
            _log.Warn("Keine WSL-Distributionen gefunden. Nichts zu tun.");
            return Finish(candidates, ExitCodes.Success);
        }

        // Phase 2: current state
        CaptureRunningState(candidates);

        // Phase 3: analysis (sizes, guest usage, estimate)
        Analyse(candidates);
        Analysed?.Invoke(candidates);
        PrintAnalysis(candidates);

        List<DiskCandidate> eligible = candidates.Where(c => c.IsEligible).ToList();
        if (_options.Mode == RunMode.Simulate)
        {
            _log.Raw();
            _log.Success("Simulation abgeschlossen – es wurde nichts verändert.");
            return Finish(candidates, ExitCodes.Success);
        }

        if (eligible.Count == 0)
        {
            _log.Warn("Keine kompaktierbare VHDX-Datei vorhanden. Nichts zu tun.");
            return Finish(candidates, ExitCodes.Success);
        }

        if (IsCancelled || !Confirm(eligible))
        {
            _log.Warn("Abgebrochen – es wurde nichts verändert.");
            return Finish(candidates, ExitCodes.Success);
        }

        // Phase 4: elevated helper (only the compaction itself needs administrator rights;
        // everything that talks to WSL must stay in the user's own context)
        if (!StartHelperIfNeeded(eligible))
        {
            return Finish(candidates, ExitCodes.NotElevated);
        }

        // Phase 5: docker cleanup (before fstrim so that the freed blocks are trimmed too)
        if (_options.DockerPrune)
        {
            DockerPruneAll(eligible);
        }
        else
        {
            _log.Info("Docker-Aufräumen übersprungen (--no-docker-prune).");
        }

        // Phase 6: trim
        if (_options.Trim)
        {
            TrimAll(eligible);
        }
        else
        {
            _log.Info("fstrim übersprungen (--no-trim).");
        }

        if (IsCancelled)
        {
            _log.Warn("Abgebrochen vor dem Stoppen von WSL – es wurde nichts kompaktiert.");
            return Finish(candidates, ExitCodes.Success);
        }

        // Phase 7: shutdown
        bool shutdownOk = ShutdownWsl(eligible);

        // Phase 8: compact
        if (shutdownOk)
        {
            CompactAll(eligible);
        }
        else
        {
            _log.Error("WSL konnte nicht gestoppt werden – Kompaktierung wird übersprungen.");
        }

        // Phase 9: restart
        RestartWsl(candidates);

        // Phase 10: summary
        int exitCode = PrintSummary(eligible, shutdownOk);
        return Finish(candidates, exitCode);
    }

    // ---------------------------------------------------------------- phases

    private void PrintHeader()
    {
        string mode = _options.Mode switch
        {
            RunMode.Simulate => "SIMULATION (keine Änderungen)",
            RunMode.DryRun => "PROBELAUF / DRY-RUN (keine Änderungen)",
            _ => "ECHTLAUF",
        };

        string admin = Elevation.IsElevated()
            ? "ja (Kompaktierung direkt)"
            : "nein (Kompaktierung über erhöhten Helfer per UAC)";
        _log.Raw($"CompactWSLDisks {ToolInfo.Version} – Modus: {mode}");
        _log.Raw($"Benutzer: {Environment.UserDomainName}\\{Environment.UserName}  Rechner: {Environment.MachineName}  Admin: {admin}");
        string docker = _options.DockerPrune ? (_options.DockerPruneAllImages ? "ja (alle ungenutzten Images)" : "ja") : "nein";
        _log.Raw($"Methode: {_options.Method}  Docker prune: {docker}  fstrim: {(_options.Trim ? "ja" : "nein")}  Neustart: {(_options.Restart ? (_options.KeepAlive ? "ja (keep-alive)" : "ja") : "nein")}");
        if (_log.LogFilePath != null)
        {
            _log.Raw($"Protokoll: {_log.LogFilePath}");
        }

        _log.Raw();
        foreach (string warning in _startupWarnings)
        {
            _log.Warn(warning);
        }
    }

    private List<DiskCandidate> Discover()
    {
        Phase("Distributionen aus der Registrierung ermitteln" + (_options.AllUsers ? " (alle Benutzer)" : string.Empty));
        IReadOnlyList<WslDistribution> distros = WslRegistryDiscovery.Discover(_options.AllUsers, _log);

        var candidates = new List<DiskCandidate>();
        foreach (WslDistribution distro in distros)
        {
            var c = new DiskCandidate(distro);

            if (_options.IncludeDistros.Count > 0 && !_options.IncludeDistros.Any(n => n.Equals(distro.Name, StringComparison.OrdinalIgnoreCase)))
            {
                c.SkipReason = "nicht ausgewählt (--distro)";
            }
            else if (_options.ExcludeDistros.Any(n => n.Equals(distro.Name, StringComparison.OrdinalIgnoreCase)))
            {
                c.SkipReason = "ausgeschlossen (--exclude)";
            }
            else if (!distro.IsInstalled)
            {
                c.SkipReason = $"Registrierungsstatus {distro.State} (Installation/Deinstallation läuft)";
            }
            else if (distro.Version < 2)
            {
                c.SkipReason = "WSL 1 – keine virtuelle Festplatte";
            }
            else if (distro.VhdxPath == null || !File.Exists(distro.VhdxPath))
            {
                c.SkipReason = "VHDX-Datei nicht gefunden: " + (distro.VhdxPath ?? "?");
            }

            c.FileExists = distro.VhdxPath != null && File.Exists(distro.VhdxPath);
            candidates.Add(c);
        }

        foreach (string requested in _options.IncludeDistros)
        {
            if (!distros.Any(d => d.Name.Equals(requested, StringComparison.OrdinalIgnoreCase)))
            {
                _log.Warn($"Distribution '{requested}' ist nicht registriert.");
            }
        }

        _log.Info($"{distros.Count} Distribution(en) registriert, {candidates.Count(c => c.IsEligible)} mit kompaktierbarer VHDX.");
        foreach (DiskCandidate c in candidates)
        {
            string flags = (c.Distro.IsDefault ? " [Standard]" : string.Empty) + (c.Distro.RegistryOwner != "HKCU" ? $" [{c.Distro.RegistryOwner}]" : string.Empty);
            if (c.IsEligible)
            {
                _log.Info($"• {c.Name}{flags}: {c.VhdxPath}");
            }
            else
            {
                _log.Info($"• {c.Name}{flags}: übersprungen – {c.SkipReason}");
            }
        }

        return candidates;
    }

    private void CaptureRunningState(List<DiskCandidate> candidates)
    {
        Phase("Laufende Distributionen ermitteln");
        IReadOnlyList<WslListEntry> entries = _wsl.ListVerbose();
        IReadOnlyList<string> running = _wsl.ListRunning();

        _previouslyRunning.Clear();
        _previouslyRunning.AddRange(running);
        foreach (WslListEntry e in entries.Where(e => e.IsRunning))
        {
            if (!_previouslyRunning.Contains(e.Name, StringComparer.OrdinalIgnoreCase))
            {
                _previouslyRunning.Add(e.Name);
            }
        }

        foreach (DiskCandidate c in candidates)
        {
            c.WasRunning = _previouslyRunning.Contains(c.Name, StringComparer.OrdinalIgnoreCase);
        }

        foreach (WslListEntry e in entries)
        {
            if (!candidates.Any(c => c.Name.Equals(e.Name, StringComparison.OrdinalIgnoreCase)))
            {
                _log.Warn($"'{e.Name}' wird von wsl.exe gelistet, wurde aber in der Registrierung nicht gefunden (anderer Benutzer?).");
            }
        }

        _log.Info(_previouslyRunning.Count == 0
            ? "Derzeit läuft keine Distribution."
            : "Derzeit laufend: " + string.Join(", ", _previouslyRunning));

        if (IsDockerDesktopRunning())
        {
            _log.Warn("Docker Desktop läuft. Es startet seine WSL-Distributionen nach 'wsl --shutdown' unter Umständen selbst neu; " +
                      "beenden Sie Docker Desktop vor dem Echtlauf, falls die Kompaktierung an gesperrten Dateien scheitert.");
        }
    }

    private void Analyse(List<DiskCandidate> candidates)
    {
        Phase("VHDX-Dateien analysieren und Belegung im Gast messen");
        _log.Info("Hinweis: Zum Messen werden gestoppte Distributionen kurz gestartet und anschließend wieder beendet.");

        foreach (DiskCandidate c in candidates.Where(c => c.IsEligible))
        {
            string path = c.VhdxPath!;
            try
            {
                c.SizeBefore = FileSizeInfo.Read(path);
            }
            catch (Exception ex)
            {
                c.SkipReason = "Dateigröße nicht lesbar: " + ex.Message;
                _log.Warn($"{c.Name}: {c.SkipReason}");
                continue;
            }

            c.Info = VhdxInfo.TryRead(path, out string? infoError);
            c.InfoError = infoError;
            if (c.Info == null)
            {
                _log.Debug($"{c.Name}: VHDX-Metadaten nicht lesbar: {infoError}");
            }

            c.Usage = _wsl.GetRootUsage(c.Name, out string? usageError);
            c.UsageError = usageError;
            if (c.Usage == null)
            {
                _log.Warn($"{c.Name}: Belegung im Gast nicht messbar ({usageError}); Schätzung entfällt.");
            }

            c.EstimatedSizeAfter = Estimator.EstimateSizeAfter(c.SizeBefore.Value.SizeOnDisk, c.Usage);
            c.EstimatedReclaimable = Estimator.EstimateReclaimable(c.SizeBefore.Value.SizeOnDisk, c.Usage);

            if (!c.WasRunning)
            {
                // Restore the previous state: we only started it for the measurement.
                ProcessResult term = _wsl.Terminate(c.Name);
                _log.Debug(term.Success ? $"{c.Name} wieder beendet." : $"{c.Name} konnte nicht beendet werden: {term.AllOutput.Trim()}");
            }
        }
    }

    private void PrintAnalysis(List<DiskCandidate> candidates)
    {
        _log.Raw();
        _log.Raw("ANALYSE");
        long totalOnDisk = 0;
        long totalEstimated = 0;
        bool anyUnknown = false;

        foreach (DiskCandidate c in candidates)
        {
            string state = c.WasRunning ? "läuft" : "gestoppt";
            string def = c.Distro.IsDefault ? ", Standard" : string.Empty;
            _log.Raw($"  {c.Name}  (WSL {c.Distro.Version}{def}, {state})");

            if (!c.IsEligible)
            {
                _log.Raw($"      übersprungen: {c.SkipReason}");
                continue;
            }

            FileSizeInfo size = c.SizeBefore!.Value;
            totalOnDisk += size.SizeOnDisk;
            _log.Raw($"      VHDX:            {c.VhdxPath}");
            string sparse = size.SizeOnDisk < size.Length ? $" (Datei ist sparse; logisch {ByteFormatter.Format(size.Length)})" : string.Empty;
            string max = c.Info != null ? $", maximal {ByteFormatter.Format((long)c.Info.VirtualSize)}" : string.Empty;
            _log.Raw($"      Auf Datenträger: {ByteFormatter.Format(size.SizeOnDisk)}{sparse}{max}");

            if (c.Usage.HasValue)
            {
                DiskUsage u = c.Usage.Value;
                _log.Raw($"      Belegt im Gast:  {ByteFormatter.Format(u.UsedBytes)} von {ByteFormatter.Format(u.TotalBytes)} ({ByteFormatter.FormatPercent(u.UsedBytes, u.TotalBytes)})");
                long reclaim = c.EstimatedReclaimable ?? 0;
                totalEstimated += reclaim;
                _log.Raw($"      Freigebbar ca.:  {ByteFormatter.Format(reclaim)} ({ByteFormatter.FormatPercent(reclaim, size.SizeOnDisk)}) → danach ca. {ByteFormatter.Format(c.EstimatedSizeAfter)}");
            }
            else
            {
                anyUnknown = true;
                _log.Raw($"      Belegt im Gast:  unbekannt ({c.UsageError})");
                _log.Raw("      Freigebbar ca.:  nicht schätzbar");
            }
        }

        _log.Raw();
        _log.Raw($"  Summe auf Datenträger: {ByteFormatter.Format(totalOnDisk)}");
        _log.Raw($"  Geschätzt freigebbar:  {ByteFormatter.Format(totalEstimated)}{(anyUnknown ? " (ohne die nicht messbaren Disks)" : string.Empty)}");
        _log.Raw("  Die Schätzung geht von 'belegt im Gast' × 1,03 + 64 MiB Metadaten aus; ohne fstrim kann das Ergebnis geringer ausfallen.");
    }

    private bool Confirm(List<DiskCandidate> eligible)
    {
        _log.Raw();
        if (IsDryRun)
        {
            _log.Info("Probelauf: keine Rückfrage, es wird nichts ausgeführt.");
            return true;
        }

        if (_options.AssumeYes)
        {
            return true;
        }

        if (ConfirmHandler != null)
        {
            return ConfirmHandler(eligible.Count);
        }

        if (Console.IsInputRedirected)
        {
            _log.Error("Keine interaktive Konsole – für einen Echtlauf ohne Rückfrage bitte -y/--yes angeben.");
            return false;
        }

        Console.Write($"WSL wird jetzt komplett gestoppt und {eligible.Count} VHDX-Datei(en) werden kompaktiert. Fortfahren? [j/N] ");
        string? answer = Console.ReadLine();
        string a = (answer ?? string.Empty).Trim().ToLowerInvariant();
        return a == "j" || a == "ja" || a == "y" || a == "yes";
    }

    /// <summary>
    /// Starts the elevated helper when this process lacks administrator rights.
    /// Returns false when compaction is impossible (UAC declined); nothing has been changed then.
    /// </summary>
    private bool StartHelperIfNeeded(List<DiskCandidate> eligible)
    {
        if (Elevation.IsElevated())
        {
            _log.Debug("Prozess ist bereits erhöht – Kompaktierung läuft direkt in diesem Prozess.");
            return true;
        }

        Phase("Erhöhten Kompaktierungs-Helfer starten");
        if (IsDryRun)
        {
            _log.DryRun(ElevatedHelperSession.DescribeLaunch());
            _log.Info("Der Helfer darf unter einem anderen Administratorkonto laufen; WSL selbst wird weiterhin aus diesem Benutzerkontext gesteuert.");
            return true;
        }

        int waitSeconds = Math.Max(600, _options.LockTimeoutSeconds + 1800);
        _helper = ElevatedHelperSession.Start(_log, eligible.Select(c => c.VhdxPath!), _options.Method, _log.LogFilePath, waitSeconds);
        if (_helper == null)
        {
            _log.Error("Ohne Administratorrechte kann nicht kompaktiert werden – es wurde nichts verändert.");
            return false;
        }

        return true;
    }

    private void DockerPruneAll(List<DiskCandidate> eligible)
    {
        Phase("Docker in den Distributionen aufräumen (image prune, builder prune)");
        foreach (DiskCandidate c in eligible)
        {
            if (IsCancelled)
            {
                return;
            }

            if (DockerPrune.IsDockerDesktopDistro(c.Name))
            {
                _log.Debug($"{c.Name}: Docker-Desktop-Distribution – wird über die integrierten Distributionen aufgeräumt.");
                continue;
            }

            string cmd = _wsl.CommandLine($"-d {PathUtil.QuoteArgument(c.Name)} -u root -- {DockerPrune.BuildScript(_options.DockerPruneAllImages)}");
            if (IsDryRun)
            {
                _log.DryRun(cmd);
                continue;
            }

            c.DockerPruneAttempted = true;
            ProcessResult r = _wsl.DockerPrune(c.Name, _options.DockerPruneAllImages);
            if (!r.TimedOut && (r.ExitCode == DockerPrune.ExitNoDocker || r.ExitCode == DockerPrune.ExitNoDaemon))
            {
                c.DockerPruneSkipped = true;
                c.DockerPruneMessage = r.ExitCode == DockerPrune.ExitNoDocker ? "Docker nicht installiert" : "Docker-Daemon nicht erreichbar";
                _log.Info($"{c.Name}: Docker übersprungen – {c.DockerPruneMessage}.");
            }
            else if (r.Success)
            {
                c.DockerPruneSucceeded = true;
                string summary = DockerPrune.Summarize(r.StdOut);
                c.DockerPruneMessage = summary;
                _log.Success($"{c.Name}: Docker aufgeräumt{(summary.Length > 0 ? " – " + summary : string.Empty)} ({r.Duration.TotalSeconds:0.0}s)");
            }
            else
            {
                string message = r.TimedOut ? "Timeout" : FirstLine(r.StdErr) ?? FirstLine(r.AllOutput) ?? $"ExitCode {r.ExitCode}";
                c.DockerPruneMessage = message;
                _log.Warn($"{c.Name}: Docker-Aufräumen fehlgeschlagen ({message}). Es geht trotzdem weiter.");
            }

            CandidateChanged?.Invoke(c);
        }
    }

    private void TrimAll(List<DiskCandidate> eligible)
    {
        Phase("Freie Blöcke in den Distributionen markieren (fstrim)");
        foreach (DiskCandidate c in eligible)
        {
            if (IsCancelled)
            {
                return;
            }

            string cmd = _wsl.CommandLine($"-d {PathUtil.QuoteArgument(c.Name)} -u root -- fstrim -v /");
            if (IsDryRun)
            {
                _log.DryRun(cmd);
                continue;
            }

            c.TrimAttempted = true;
            ProcessResult r = _wsl.Trim(c.Name);
            string message = FirstLine(r.AllOutput) ?? string.Empty;
            c.TrimMessage = message;
            if (r.Success)
            {
                c.TrimSucceeded = true;
                _log.Success($"{c.Name}: fstrim ok {(message.Length > 0 ? "– " + message : string.Empty)} ({r.Duration.TotalSeconds:0.0}s)");
            }
            else
            {
                _log.Warn($"{c.Name}: fstrim fehlgeschlagen ({(r.TimedOut ? "Timeout" : message)}). Die Kompaktierung läuft trotzdem, bringt aber eventuell weniger.");
            }

            CandidateChanged?.Invoke(c);
        }
    }

    private bool ShutdownWsl(List<DiskCandidate> eligible)
    {
        Phase("WSL stoppen");
        string cmd = _wsl.CommandLine("--shutdown");
        if (IsDryRun)
        {
            _log.DryRun(cmd);
            _log.DryRun($"Warten (max. {_options.LockTimeoutSeconds}s), bis alle VHDX-Dateien exklusiv geöffnet werden können");
            return true;
        }

        ProcessResult r = _wsl.Shutdown();
        if (!r.Success)
        {
            _log.Error($"'wsl --shutdown' fehlgeschlagen: {FirstLine(r.AllOutput) ?? ("ExitCode " + r.ExitCode)}");
            return false;
        }

        _log.Success("wsl --shutdown ausgeführt.");

        bool allFree = true;
        var timeout = TimeSpan.FromSeconds(_options.LockTimeoutSeconds);
        foreach (DiskCandidate c in eligible)
        {
            string path = c.VhdxPath!;
            bool free = FileSizeInfo.WaitForUnlock(path, timeout, waited =>
            {
                if ((int)waited.TotalSeconds % 10 == 0)
                {
                    _log.Info($"{c.Name}: VHDX noch gesperrt, warte ... ({(int)waited.TotalSeconds}s)");
                }
            });

            if (free)
            {
                _log.Debug($"{c.Name}: VHDX freigegeben.");
            }
            else
            {
                c.LockedAfterShutdown = true;
                allFree = false;
                _log.Error($"{c.Name}: VHDX ist nach {_options.LockTimeoutSeconds}s immer noch gesperrt – wird übersprungen. (Docker Desktop? Noch offene Explorer-/Editor-Handles?)");
            }
        }

        return true && (allFree || eligible.Any(c => !c.LockedAfterShutdown));
    }

    private void CompactAll(List<DiskCandidate> eligible)
    {
        IVhdxCompactor compactor = _options.Method == CompactMethod.Diskpart
            ? new DiskpartCompactor(_log)
            : new VirtDiskCompactor(_log);

        Phase(_helper != null ? "VHDX-Dateien kompaktieren (erhöhter Helfer)" : $"VHDX-Dateien kompaktieren ({compactor.Name})");

        var pending = new List<DiskCandidate>();
        foreach (DiskCandidate c in eligible)
        {
            if (c.LockedAfterShutdown)
            {
                _log.Warn($"{c.Name}: übersprungen (Datei gesperrt).");
                continue;
            }

            if (IsCancelled)
            {
                _log.Warn($"{c.Name}: übersprungen (abgebrochen).");
                continue;
            }

            if (IsDryRun)
            {
                _log.DryRun(compactor.Describe(c.VhdxPath!));
                continue;
            }

            pending.Add(c);
        }

        if (IsDryRun || pending.Count == 0)
        {
            return;
        }

        if (_helper != null)
        {
            CompactViaHelper(pending);
        }
        else
        {
            foreach (DiskCandidate c in pending)
            {
                CompactInProcess(compactor, c);
            }
        }
    }

    private void CompactInProcess(IVhdxCompactor compactor, DiskCandidate c)
    {
        string path = c.VhdxPath!;
        long before = c.SizeBefore?.SizeOnDisk ?? 0;
        _log.Info($"{c.Name}: kompaktiere {path} ({ByteFormatter.Format(before)}) ...");

        bool consoleProgress = ProgressHandler == null && !Console.IsOutputRedirected;
        double lastShown = -1;
        CompactResult result = compactor.Compact(path, pct => ReportProgress(c, pct, consoleProgress, ref lastShown));

        if (consoleProgress && lastShown >= 0)
        {
            Console.WriteLine();
        }

        RecordCompactResult(c, result);
    }

    private void CompactViaHelper(List<DiskCandidate> pending)
    {
        foreach (DiskCandidate c in pending)
        {
            _log.Info($"{c.Name}: {c.VhdxPath} ({ByteFormatter.Format(c.SizeBefore?.SizeOnDisk ?? 0)}) wird vom Helfer kompaktiert ...");
        }

        bool consoleProgress = ProgressHandler == null && !Console.IsOutputRedirected;
        double lastShown = -1;
        string lastPath = string.Empty;
        IReadOnlyDictionary<string, CompactResult> results = _helper!.Compact(
            (path, pct) =>
            {
                DiskCandidate? c = pending.FirstOrDefault(x => string.Equals(x.VhdxPath, path, StringComparison.OrdinalIgnoreCase));
                if (c == null)
                {
                    return;
                }

                if (path != lastPath)
                {
                    lastPath = path;
                    lastShown = -1;
                    if (consoleProgress)
                    {
                        Console.WriteLine($"    {c.Name}:");
                    }
                }

                ReportProgress(c, pct, consoleProgress, ref lastShown);
            },
            TimeSpan.FromHours(6),
            CancellationToken);

        if (consoleProgress && lastShown >= 0)
        {
            Console.WriteLine();
        }

        foreach (DiskCandidate c in pending)
        {
            if (!results.TryGetValue(c.VhdxPath!, out CompactResult? result))
            {
                result = new CompactResult { Success = false, Error = "kein Ergebnis vom erhöhten Helfer", Method = "erhöhter Helfer" };
            }

            RecordCompactResult(c, result);
        }
    }

    private void ReportProgress(DiskCandidate c, double pct, bool consoleProgress, ref double lastShown)
    {
        if (ProgressHandler != null)
        {
            ProgressHandler(c, pct);
            return;
        }

        if (!consoleProgress || pct - lastShown < 1 && pct < 100)
        {
            return;
        }

        lastShown = pct;
        Console.Write($"\r      Fortschritt: {pct,5:0.0} %   ");
    }

    private void RecordCompactResult(DiskCandidate c, CompactResult result)
    {
        string path = c.VhdxPath!;
        long before = c.SizeBefore?.SizeOnDisk ?? 0;
        c.CompactResult = result;
        try
        {
            c.SizeAfter = FileSizeInfo.Read(path);
        }
        catch (Exception ex)
        {
            _log.Warn($"{c.Name}: Größe nach dem Kompaktieren nicht lesbar: {ex.Message}");
        }

        if (result.Success)
        {
            long after = c.SizeAfter?.SizeOnDisk ?? before;
            long reclaimed = before - after;
            _log.Success($"{c.Name}: {ByteFormatter.Format(before)} → {ByteFormatter.Format(after)}, freigegeben {ByteFormatter.Format(reclaimed)} ({ByteFormatter.FormatPercent(reclaimed, before)}) in {FormatDuration(result.Duration)}");
        }
        else
        {
            _log.Error($"{c.Name}: Kompaktierung fehlgeschlagen – {result.Error}");
        }

        CandidateChanged?.Invoke(c);
    }

    private void RestartWsl(List<DiskCandidate> candidates)
    {
        Phase("WSL wieder starten");
        if (!_options.Restart)
        {
            _log.Info("Neustart übersprungen (--no-restart).");
            return;
        }

        if (_previouslyRunning.Count == 0)
        {
            _log.Info("Vor dem Lauf lief keine Distribution – es wird nichts gestartet.");
            return;
        }

        foreach (string name in _previouslyRunning)
        {
            DiskCandidate? c = candidates.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            string startCmd = _wsl.CommandLine($"-d {PathUtil.QuoteArgument(name)} -- true");
            string keepCmd = _wsl.CommandLine($"-d {PathUtil.QuoteArgument(name)} --exec sleep 2147483647");

            if (IsDryRun)
            {
                _log.DryRun(startCmd);
                if (_options.KeepAlive)
                {
                    _log.DryRun(keepCmd + "  (im Hintergrund, hält die Distribution am Leben)");
                }

                continue;
            }

            if (c != null)
            {
                c.RestartAttempted = true;
            }

            ProcessResult r = _wsl.Start(name);
            if (!r.Success)
            {
                _log.Error($"{name}: Start fehlgeschlagen – {FirstLine(r.AllOutput) ?? ("ExitCode " + r.ExitCode)}");
                if (c != null)
                {
                    CandidateChanged?.Invoke(c);
                }

                continue;
            }

            int? pid = null;
            if (_options.KeepAlive)
            {
                pid = _wsl.StartKeepAlive(name);
            }

            if (c != null)
            {
                c.RestartSucceeded = true;
                c.KeepAlivePid = pid;
                CandidateChanged?.Invoke(c);
            }

            _log.Success($"{name} gestartet{(pid.HasValue ? $" (Keep-alive-Prozess PID {pid})" : string.Empty)}.");
        }

        IReadOnlyList<string> nowRunning = _wsl.ListRunning();
        _log.Info(nowRunning.Count == 0 ? "Laut wsl.exe läuft derzeit keine Distribution." : "Jetzt laufend: " + string.Join(", ", nowRunning));
    }

    private int PrintSummary(List<DiskCandidate> eligible, bool shutdownOk)
    {
        _log.Raw();
        _log.Raw(IsDryRun ? "ZUSAMMENFASSUNG (Probelauf – nichts wurde verändert)" : "ZUSAMMENFASSUNG");

        if (IsDryRun)
        {
            long est = eligible.Sum(c => c.EstimatedReclaimable ?? 0);
            _log.Raw($"  {eligible.Count} VHDX-Datei(en) würden kompaktiert, geschätzt freigebbar: {ByteFormatter.Format(est)}");
            return ExitCodes.Success;
        }

        int failures = 0;
        long totalBefore = 0;
        long totalAfter = 0;
        foreach (DiskCandidate c in eligible)
        {
            long before = c.SizeBefore?.SizeOnDisk ?? 0;
            if (c.CompactResult != null && c.CompactResult.Success)
            {
                long after = c.SizeAfter?.SizeOnDisk ?? before;
                totalBefore += before;
                totalAfter += after;
                _log.Raw($"  ✔ {c.Name,-24} {ByteFormatter.Format(before),12} → {ByteFormatter.Format(after),12}   frei: {ByteFormatter.Format(before - after)}");
            }
            else
            {
                failures++;
                string reason = c.CompactResult?.Error ?? (c.LockedAfterShutdown ? "Datei gesperrt" : shutdownOk ? "nicht ausgeführt" : "WSL-Stopp fehlgeschlagen");
                _log.Raw($"  ✖ {c.Name,-24} fehlgeschlagen: {reason}");
            }
        }

        _log.Raw();
        _log.Raw($"  Insgesamt freigegeben: {ByteFormatter.Format(totalBefore - totalAfter)} ({ByteFormatter.Format(totalBefore)} → {ByteFormatter.Format(totalAfter)})");

        if (failures == 0)
        {
            _log.Success("Alle VHDX-Dateien wurden kompaktiert.");
            return ExitCodes.Success;
        }

        if (failures == eligible.Count)
        {
            _log.Error("Keine VHDX-Datei konnte kompaktiert werden.");
            return ExitCodes.Error;
        }

        _log.Warn($"{failures} von {eligible.Count} VHDX-Datei(en) konnten nicht kompaktiert werden.");
        return ExitCodes.PartialFailure;
    }

    private int Finish(List<DiskCandidate> candidates, int exitCode)
    {
        if (_helper != null)
        {
            _helper.Dispose(); // cancels a still waiting helper and removes the job directory
            _helper = null;
        }

        if (_options.Json)
        {
            _log.Raw();
            _log.Raw(ReportBuilder.Build(_options, candidates, _previouslyRunning, _wslVersion, exitCode, _started));
        }

        _log.Debug($"Exitcode {exitCode}, Dauer {FormatDuration(DateTime.Now - _started)}");
        return exitCode;
    }

    // --------------------------------------------------------------- helpers

    private static bool IsDockerDesktopRunning()
    {
        try
        {
            return Process.GetProcessesByName("Docker Desktop").Length > 0
                   || Process.GetProcessesByName("com.docker.backend").Length > 0;
        }
        catch
        {
            return false;
        }
    }

    private static string? FirstLine(string text) =>
        text.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);

    private static string FormatDuration(TimeSpan d) =>
        d.TotalMinutes >= 1
            ? string.Format(CultureInfo.InvariantCulture, "{0}m {1:00}s", (int)d.TotalMinutes, d.Seconds)
            : string.Format(CultureInfo.InvariantCulture, "{0:0.0}s", d.TotalSeconds);
}
