using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CompactWSLDisks.Cli;
using CompactWSLDisks.Core;
using CompactWSLDisks.Engine;
using CompactWSLDisks.Util;

namespace CompactWSLDisks.UI.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly Dictionary<string, DiskRow> _rowsByName = new Dictionary<string, DiskRow>(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _cts;
    private bool _isRunning;
    private string _phase = "Bereit.";
    private string _summary = "Noch keine Analyse. Mit „Simulation“ beginnen.";
    private string? _logFilePath;
    private string _modeLabel = string.Empty;
    private bool _trim = true;
    private bool _dockerPrune = true;
    private bool _dockerPruneAll;
    private bool _restart = true;
    private bool _keepAlive = true;
    private bool _allUsers;
    private bool _verbose;
    private int _methodIndex;
    private string _timeout = "120";
    private string _distroFilter = string.Empty;

    public MainViewModel(bool isElevated)
    {
        IsElevated = isElevated;
        SimulateCommand = new RelayCommand(() => Start(RunMode.Simulate), () => !IsRunning);
        DryRunCommand = new RelayCommand(() => Start(RunMode.DryRun), () => !IsRunning);
        CompactCommand = new RelayCommand(() => Start(RunMode.Compact), () => !IsRunning);
        CancelCommand = new RelayCommand(Cancel, () => IsRunning);
        OpenLogCommand = new RelayCommand(OpenLog, () => LogFilePath != null && File.Exists(LogFilePath));
        ClearLogCommand = new RelayCommand(() => Log.Clear(), () => !IsRunning);

        AddLog(LogLevel.Info, $"CompactWSLDisks {ToolInfo.Version} – angemeldet als {Environment.UserDomainName}\\{Environment.UserName}, " +
                              (isElevated ? "mit Administratorrechten (Kompaktierung direkt)." : "ohne Administratorrechte (Kompaktierung über erhöhten Helfer per UAC)."));
    }

    public bool IsElevated { get; }

    public string Title => $"CompactWSLDisks {ToolInfo.Version}";

    public string AdminBadge => IsElevated ? "Administrator" : "UAC beim Kompaktieren";

    public ObservableCollection<DiskRow> Disks { get; } = new ObservableCollection<DiskRow>();

    public ObservableCollection<LogEntry> Log { get; } = new ObservableCollection<LogEntry>();

    public IReadOnlyList<string> Methods { get; } = new[] { "Virtual Disk API (virtdisk.dll)", "diskpart.exe" };

    public RelayCommand SimulateCommand { get; }

    public RelayCommand DryRunCommand { get; }

    public RelayCommand CompactCommand { get; }

    public RelayCommand CancelCommand { get; }

    public RelayCommand OpenLogCommand { get; }

    public RelayCommand ClearLogCommand { get; }

    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (Set(ref _isRunning, value))
            {
                OnPropertyChanged(nameof(IsIdle));
                RelayCommand.Refresh();
            }
        }
    }

    public bool IsIdle => !IsRunning;

    public string Phase { get => _phase; private set => Set(ref _phase, value); }

    public string Summary { get => _summary; private set => Set(ref _summary, value); }

    public string ModeLabel { get => _modeLabel; private set => Set(ref _modeLabel, value); }

    public string? LogFilePath
    {
        get => _logFilePath;
        private set
        {
            if (Set(ref _logFilePath, value))
            {
                OnPropertyChanged(nameof(LogFileText));
            }
        }
    }

    public string LogFileText => LogFilePath == null ? string.Empty : "Protokoll: " + LogFilePath;

    public bool Trim { get => _trim; set => Set(ref _trim, value); }

    public bool DockerPrune { get => _dockerPrune; set => Set(ref _dockerPrune, value); }

    public bool DockerPruneAll { get => _dockerPruneAll; set => Set(ref _dockerPruneAll, value); }

    public bool Restart { get => _restart; set => Set(ref _restart, value); }

    public bool KeepAlive { get => _keepAlive; set => Set(ref _keepAlive, value); }

    public bool AllUsers { get => _allUsers; set => Set(ref _allUsers, value); }

    public bool Verbose { get => _verbose; set => Set(ref _verbose, value); }

    public int MethodIndex { get => _methodIndex; set => Set(ref _methodIndex, value); }

    public string Timeout { get => _timeout; set => Set(ref _timeout, value); }

    /// <summary>Optional comma separated list of distributions to restrict the run to.</summary>
    public string DistroFilter { get => _distroFilter; set => Set(ref _distroFilter, value); }

    // ------------------------------------------------------------------ run

    private void Start(RunMode mode)
    {
        if (IsRunning)
        {
            return;
        }

        if (mode == RunMode.Compact)
        {
            MessageBoxResult answer = MessageBox.Show(
                "Der Echtlauf stoppt WSL komplett (alle Distributionen, auch Docker Desktop) und kompaktiert die VHDX-Dateien. " +
                "Offene Linux-Sitzungen gehen verloren." +
                (IsElevated ? string.Empty : "\n\nFür das Kompaktieren erscheint gleich eine UAC-Abfrage für den erhöhten Helfer.") +
                "\n\nJetzt starten?",
                "Echtlauf starten", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes)
            {
                return;
            }
        }

        Options options = BuildOptions(mode);
        _cts = new CancellationTokenSource();
        CancellationToken token = _cts.Token;

        Disks.Clear();
        _rowsByName.Clear();
        IsRunning = true;
        ModeLabel = mode switch
        {
            RunMode.Simulate => "Simulation",
            RunMode.DryRun => "Probelauf (Dry-Run)",
            _ => "Echtlauf",
        };
        Phase = "Startet ...";
        Summary = string.Empty;

        string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CompactWSLDisks", "logs");
        string logFile = Path.Combine(logDir, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + "_" + mode.ToString().ToLowerInvariant() + ".log");

        Task.Run(() => RunEngine(options, logFile, token));
    }

    private void RunEngine(Options options, string logFile, CancellationToken token)
    {
        int exitCode;
        try
        {
            using var logger = new Logger(options.Verbose, logFile, new UiLogSink(AddLog));
            _dispatcher.BeginInvoke(new Action(() => LogFilePath = logger.LogFilePath));

            var engine = new CompactionEngine(options, logger)
            {
                CancellationToken = token,
                ConfirmHandler = count => true, // already confirmed in Start()
                ProgressHandler = (candidate, pct) => _dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_rowsByName.TryGetValue(candidate.Name, out DiskRow? row))
                    {
                        row.ProgressVisible = pct < 100;
                        row.Progress = pct;
                    }

                    Phase = $"Kompaktiere {candidate.Name} … {pct:0} %";
                })),
            };

            engine.PhaseChanged += title => _dispatcher.BeginInvoke(new Action(() => Phase = title + " …"));
            engine.Analysed += candidates => _dispatcher.Invoke(() => PopulateRows(candidates));
            engine.CandidateChanged += candidate => _dispatcher.BeginInvoke(new Action(() =>
            {
                if (_rowsByName.TryGetValue(candidate.Name, out DiskRow? row))
                {
                    row.Update(candidate);
                }

                UpdateSummary();
            }));

            exitCode = engine.Run();
        }
        catch (Exception ex)
        {
            AddLog(LogLevel.Error, "Unerwarteter Fehler: " + ex);
            exitCode = ExitCodes.Error;
        }

        _dispatcher.BeginInvoke(new Action(() =>
        {
            IsRunning = false;
            Phase = exitCode switch
            {
                ExitCodes.Success => token.IsCancellationRequested ? "Abgebrochen." : "Fertig.",
                ExitCodes.PartialFailure => "Teilweise fehlgeschlagen.",
                _ => "Fehlgeschlagen (Exitcode " + exitCode + ").",
            };
            UpdateSummary();
        }));
    }

    private IReadOnlyList<DiskCandidate>? _lastCandidates;

    private void PopulateRows(IReadOnlyList<DiskCandidate> candidates)
    {
        _lastCandidates = candidates;
        Disks.Clear();
        _rowsByName.Clear();
        foreach (DiskCandidate c in candidates)
        {
            var row = new DiskRow(c);
            Disks.Add(row);
            _rowsByName[c.Name] = row;
        }

        UpdateSummary();
    }

    private void UpdateSummary()
    {
        IReadOnlyList<DiskCandidate>? candidates = _lastCandidates;
        if (candidates == null || candidates.Count == 0)
        {
            Summary = Disks.Count == 0 ? "Keine Distributionen gefunden." : string.Empty;
            return;
        }

        List<DiskCandidate> eligible = candidates.Where(c => c.IsEligible).ToList();
        long onDisk = eligible.Sum(c => c.SizeBefore?.SizeOnDisk ?? 0);
        long estimated = eligible.Sum(c => c.EstimatedReclaimable ?? 0);
        long reclaimed = eligible.Sum(c => c.Reclaimed ?? 0);
        bool compacted = eligible.Any(c => c.CompactResult != null);

        Summary = $"{eligible.Count} VHDX-Datei(en), {ByteFormatter.Format(onDisk)} auf dem Datenträger – geschätzt freigebbar {ByteFormatter.Format(estimated)}"
                  + (compacted ? $" – tatsächlich freigegeben {ByteFormatter.Format(reclaimed)}" : string.Empty);
    }

    private void Cancel()
    {
        _cts?.Cancel();
        AddLog(LogLevel.Warn, "Abbruch angefordert – der laufende Schritt wird noch beendet.");
        Phase = "Abbruch angefordert …";
    }

    private void OpenLog()
    {
        if (LogFilePath == null)
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo("notepad.exe", PathUtil.QuoteArgument(LogFilePath)) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show("Protokoll konnte nicht geöffnet werden: " + ex.Message, "CompactWSLDisks", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private Options BuildOptions(RunMode mode)
    {
        var o = new Options
        {
            Mode = mode,
            Method = MethodIndex == 1 ? CompactMethod.Diskpart : CompactMethod.Api,
            Trim = Trim,
            DockerPrune = DockerPrune,
            DockerPruneAllImages = DockerPruneAll,
            Restart = Restart,
            KeepAlive = KeepAlive,
            AllUsers = AllUsers,
            Verbose = Verbose,
            AssumeYes = true,
        };

        if (int.TryParse(Timeout, out int timeout) && timeout >= 0)
        {
            o.LockTimeoutSeconds = timeout;
        }

        foreach (string part in DistroFilter.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string name = part.Trim();
            if (name.Length > 0)
            {
                o.IncludeDistros.Add(name);
            }
        }

        return o;
    }

    private void AddLog(LogLevel level, string message)
    {
        if (_dispatcher.CheckAccess())
        {
            Log.Add(new LogEntry(level, message));
            return;
        }

        _dispatcher.BeginInvoke(new Action(() => Log.Add(new LogEntry(level, message))));
    }
}
