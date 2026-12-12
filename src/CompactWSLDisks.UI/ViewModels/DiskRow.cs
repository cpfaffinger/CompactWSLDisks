using CompactWSLDisks.Engine;
using CompactWSLDisks.Util;

namespace CompactWSLDisks.UI.ViewModels;

/// <summary>One row of the disk table; a UI projection of <see cref="DiskCandidate"/>.</summary>
public sealed class DiskRow : ObservableObject
{
    private string _status = string.Empty;
    private string _sizeOnDisk = string.Empty;
    private string _guestUsed = string.Empty;
    private string _estimated = string.Empty;
    private string _after = string.Empty;
    private string _result = string.Empty;
    private string _resultKind = "None";
    private double _progress;
    private bool _progressVisible;

    internal DiskRow(DiskCandidate candidate)
    {
        Name = candidate.Name;
        VhdxPath = candidate.VhdxPath ?? string.Empty;
        IsDefault = candidate.Distro.IsDefault;
        Update(candidate);
    }

    public string Name { get; }

    public string VhdxPath { get; }

    public bool IsDefault { get; }

    public string DisplayName => IsDefault ? Name + "  ★" : Name;

    public string Status { get => _status; private set => Set(ref _status, value); }

    public string SizeOnDisk { get => _sizeOnDisk; private set => Set(ref _sizeOnDisk, value); }

    public string GuestUsed { get => _guestUsed; private set => Set(ref _guestUsed, value); }

    public string Estimated { get => _estimated; private set => Set(ref _estimated, value); }

    public string After { get => _after; private set => Set(ref _after, value); }

    public string Result { get => _result; private set => Set(ref _result, value); }

    /// <summary>None, Success, Warn, Error – for colouring the result cell.</summary>
    public string ResultKind { get => _resultKind; private set => Set(ref _resultKind, value); }

    public double Progress { get => _progress; set => Set(ref _progress, value); }

    public bool ProgressVisible { get => _progressVisible; set => Set(ref _progressVisible, value); }

    internal void Update(DiskCandidate c)
    {
        if (!c.IsEligible)
        {
            Status = "übersprungen";
            Result = c.SkipReason ?? string.Empty;
            ResultKind = "Warn";
            return;
        }

        Status = c.WasRunning ? "läuft" : "gestoppt";
        SizeOnDisk = c.SizeBefore.HasValue ? ByteFormatter.Format(c.SizeBefore.Value.SizeOnDisk) : "?";
        GuestUsed = c.Usage.HasValue
            ? ByteFormatter.Format(c.Usage.Value.UsedBytes) + " (" + ByteFormatter.FormatPercent(c.Usage.Value.UsedBytes, c.Usage.Value.TotalBytes) + ")"
            : "unbekannt";
        Estimated = c.EstimatedReclaimable.HasValue ? ByteFormatter.Format(c.EstimatedReclaimable.Value) : "–";

        if (c.CompactResult != null)
        {
            ProgressVisible = false;
            if (c.CompactResult.Success)
            {
                long before = c.SizeBefore?.SizeOnDisk ?? 0;
                long after = c.SizeAfter?.SizeOnDisk ?? before;
                After = ByteFormatter.Format(after);
                Result = "freigegeben " + ByteFormatter.Format(before - after) + " (" + ByteFormatter.FormatPercent(before - after, before) + ")";
                ResultKind = "Success";
            }
            else
            {
                After = SizeOnDisk;
                Result = c.CompactResult.Error ?? "fehlgeschlagen";
                ResultKind = "Error";
            }
        }
        else if (c.LockedAfterShutdown)
        {
            After = SizeOnDisk;
            Result = "Datei blieb gesperrt";
            ResultKind = "Error";
        }
        else
        {
            After = c.EstimatedSizeAfter.HasValue ? "ca. " + ByteFormatter.Format(c.EstimatedSizeAfter.Value) : "–";
            if (c.TrimAttempted)
            {
                Result = c.TrimSucceeded ? "fstrim ok" : "fstrim fehlgeschlagen";
                ResultKind = c.TrimSucceeded ? "None" : "Warn";
            }
            else if (c.DockerPruneAttempted && !c.DockerPruneSkipped)
            {
                Result = c.DockerPruneSucceeded
                    ? "Docker aufgeräumt" + (string.IsNullOrEmpty(c.DockerPruneMessage) ? string.Empty : " – " + c.DockerPruneMessage)
                    : "Docker-Aufräumen fehlgeschlagen";
                ResultKind = c.DockerPruneSucceeded ? "None" : "Warn";
            }
        }

        if (c.RestartAttempted)
        {
            Status = c.RestartSucceeded ? "läuft (neu gestartet)" : "Start fehlgeschlagen";
        }
    }
}
