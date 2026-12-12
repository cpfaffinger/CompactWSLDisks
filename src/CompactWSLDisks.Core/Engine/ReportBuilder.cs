using System;
using System.Collections.Generic;
using System.Linq;
using CompactWSLDisks.Cli;
using CompactWSLDisks.Util;

namespace CompactWSLDisks.Engine;

/// <summary>Builds the JSON report for --json.</summary>
internal static class ReportBuilder
{
    public static string Build(Options options, IReadOnlyList<DiskCandidate> candidates, IReadOnlyList<string> previouslyRunning, string? wslVersion, int exitCode, DateTime started)
    {
        var disks = new List<object>();
        foreach (DiskCandidate c in candidates)
        {
            var d = JsonWriter.Obj();
            d["distribution"] = c.Name;
            d["id"] = c.Distro.Id.ToString("D");
            d["wslVersion"] = c.Distro.Version;
            d["isDefault"] = c.Distro.IsDefault;
            d["registry"] = c.Distro.RegistryOwner;
            d["basePath"] = c.Distro.BasePath;
            d["vhdx"] = c.VhdxPath;
            d["fileExists"] = c.FileExists;
            d["eligible"] = c.IsEligible;
            d["skipReason"] = c.SkipReason;
            d["wasRunning"] = c.WasRunning;
            d["fileLength"] = c.SizeBefore?.Length;
            d["sizeOnDisk"] = c.SizeBefore?.SizeOnDisk;
            d["virtualSize"] = c.Info?.VirtualSize;
            d["blockSize"] = c.Info?.BlockSize;
            d["guestTotal"] = c.Usage?.TotalBytes;
            d["guestUsed"] = c.Usage?.UsedBytes;
            d["guestAvailable"] = c.Usage?.AvailableBytes;
            d["guestUsageError"] = c.UsageError;
            d["estimatedSizeAfter"] = c.EstimatedSizeAfter;
            d["estimatedReclaimable"] = c.EstimatedReclaimable;

            var docker = JsonWriter.Obj();
            docker["attempted"] = c.DockerPruneAttempted;
            docker["success"] = c.DockerPruneSucceeded;
            docker["skipped"] = c.DockerPruneSkipped;
            docker["message"] = c.DockerPruneMessage;
            d["dockerPrune"] = docker;

            var trim = JsonWriter.Obj();
            trim["attempted"] = c.TrimAttempted;
            trim["success"] = c.TrimSucceeded;
            trim["message"] = c.TrimMessage;
            d["trim"] = trim;

            var compact = JsonWriter.Obj();
            compact["attempted"] = c.CompactResult != null;
            compact["success"] = c.CompactResult?.Success ?? false;
            compact["method"] = c.CompactResult?.Method;
            compact["attachedReadOnly"] = c.CompactResult?.WasAttached;
            compact["error"] = c.CompactResult?.Error ?? (c.LockedAfterShutdown ? "Datei blieb gesperrt" : null);
            compact["durationSeconds"] = c.CompactResult?.Duration.TotalSeconds;
            compact["sizeOnDiskAfter"] = c.SizeAfter?.SizeOnDisk;
            compact["reclaimed"] = c.Reclaimed;
            d["compact"] = compact;

            var restart = JsonWriter.Obj();
            restart["attempted"] = c.RestartAttempted;
            restart["success"] = c.RestartSucceeded;
            restart["keepAlivePid"] = c.KeepAlivePid;
            d["restart"] = restart;

            disks.Add(d);
        }

        var totals = JsonWriter.Obj();
        IEnumerable<DiskCandidate> eligible = candidates.Where(c => c.IsEligible);
        totals["disks"] = candidates.Count;
        totals["eligibleDisks"] = eligible.Count();
        totals["sizeOnDiskBefore"] = eligible.Sum(c => c.SizeBefore?.SizeOnDisk ?? 0);
        totals["estimatedReclaimable"] = eligible.Sum(c => c.EstimatedReclaimable ?? 0);
        totals["reclaimed"] = eligible.Sum(c => c.Reclaimed ?? 0);
        totals["compactFailures"] = eligible.Count(c => c.CompactResult != null && !c.CompactResult.Success);

        var root = JsonWriter.Obj();
        root["tool"] = "CompactWSLDisks";
        root["version"] = ToolInfo.Version;
        root["mode"] = options.Mode.ToString();
        root["method"] = options.Method.ToString();
        root["started"] = started;
        root["finished"] = DateTime.Now;
        root["wsl"] = wslVersion;
        root["machine"] = Environment.MachineName;
        root["user"] = Environment.UserName;
        root["previouslyRunning"] = previouslyRunning.ToList();
        root["disks"] = disks;
        root["totals"] = totals;
        root["exitCode"] = exitCode;

        return JsonWriter.Serialize(root);
    }
}
