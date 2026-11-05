using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using CompactWSLDisks.Core;
using Microsoft.Win32.SafeHandles;
using static CompactWSLDisks.VirtualDisk.VirtDiskNative;

namespace CompactWSLDisks.VirtualDisk;

/// <summary>
/// Compacts a VHDX through the Virtual Disk API – the same operations that
/// <c>diskpart</c> performs for <c>attach vdisk readonly</c> / <c>compact vdisk</c> /
/// <c>detach vdisk</c>, but in-process with progress reporting.
/// </summary>
internal sealed class VirtDiskCompactor : IVhdxCompactor
{
    private readonly Logger _log;

    public VirtDiskCompactor(Logger log)
    {
        _log = log;
    }

    public string Name => "Virtual Disk API (virtdisk.dll)";

    public string Describe(string vhdxPath) =>
        $"virtdisk.dll: OpenVirtualDisk(\"{vhdxPath}\") → AttachVirtualDisk(READ_ONLY | NO_DRIVE_LETTER) → CompactVirtualDisk() → DetachVirtualDisk()";

    public CompactResult Compact(string vhdxPath, Action<double>? progress)
    {
        var result = new CompactResult { Method = Name };
        var sw = Stopwatch.StartNew();

        VirtualStorageType storageType = StorageTypeFor(vhdxPath);
        var openParams = new OpenVirtualDiskParametersV2 { Version = 2, GetInfoOnly = 0, ReadOnly = 0, ResiliencyGuid = Guid.Empty };

        uint rc = OpenVirtualDisk(ref storageType, vhdxPath, VirtualDiskAccessMask.None, OpenVirtualDiskFlag.NoParents, ref openParams, out SafeFileHandle handle);
        if (rc != ErrorSuccess)
        {
            result.Error = "OpenVirtualDisk: " + DescribeError(rc);
            result.Duration = sw.Elapsed;
            return result;
        }

        using (handle)
        {
            bool attached = false;
            try
            {
                // Attaching read-only makes the compaction "file system aware" on Windows file
                // systems; for ext4 it is harmless and mirrors the documented diskpart recipe.
                var attachParams = new AttachVirtualDiskParametersV1 { Version = 1 };
                rc = AttachVirtualDisk(handle, IntPtr.Zero, AttachVirtualDiskFlag.ReadOnly | AttachVirtualDiskFlag.NoDriveLetter, 0, ref attachParams, IntPtr.Zero);
                if (rc == ErrorSuccess)
                {
                    attached = true;
                    _log.Debug("Virtuelle Festplatte schreibgeschützt angehängt.");
                }
                else
                {
                    _log.Warn($"Schreibgeschütztes Anhängen nicht möglich ({DescribeError(rc)}); Kompaktierung läuft ohne Anhängen weiter.");
                }

                result.WasAttached = attached;
                rc = RunCompact(handle, progress, out string? compactError);
                if (rc != ErrorSuccess)
                {
                    result.Error = "CompactVirtualDisk: " + (compactError ?? DescribeError(rc));
                    return result;
                }

                result.Success = true;
                return result;
            }
            finally
            {
                if (attached)
                {
                    uint detachRc = DetachVirtualDisk(handle, DetachVirtualDiskFlag.None, 0);
                    if (detachRc != ErrorSuccess)
                    {
                        _log.Warn($"DetachVirtualDisk: {DescribeError(detachRc)}");
                    }
                    else
                    {
                        _log.Debug("Virtuelle Festplatte wieder getrennt.");
                    }
                }

                sw.Stop();
                result.Duration = sw.Elapsed;
            }
        }
    }

    private static uint RunCompact(SafeFileHandle handle, Action<double>? progress, out string? error)
    {
        error = null;
        var parameters = new CompactVirtualDiskParametersV1 { Version = 1 };

        using var completed = new ManualResetEvent(false);
        IntPtr overlapped = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(NativeOverlapped)));
        bool pending = false;
        try
        {
            var ovl = new NativeOverlapped { EventHandle = completed.SafeWaitHandle.DangerousGetHandle() };
            Marshal.StructureToPtr(ovl, overlapped, false);

            uint rc = CompactVirtualDisk(handle, CompactVirtualDiskFlag.None, ref parameters, overlapped);
            if (rc == ErrorSuccess)
            {
                progress?.Invoke(100);
                return ErrorSuccess;
            }

            if (rc != ErrorIoPending)
            {
                return rc;
            }

            pending = true;
            var prog = new VirtualDiskProgress();
            while (true)
            {
                bool signalled = completed.WaitOne(500);
                uint prc = GetVirtualDiskOperationProgress(handle, overlapped, ref prog);
                if (prc != ErrorSuccess)
                {
                    // Cannot query progress; wait for the completion event instead.
                    if (signalled)
                    {
                        pending = false;
                        error = DescribeError(prc);
                        return prc;
                    }

                    continue;
                }

                if (prog.CompletionValue > 0)
                {
                    progress?.Invoke(Math.Min(100.0, 100.0 * prog.CurrentValue / prog.CompletionValue));
                }

                if (prog.OperationStatus != ErrorIoPending)
                {
                    pending = false;
                    if (prog.OperationStatus == ErrorSuccess)
                    {
                        progress?.Invoke(100);
                    }

                    return prog.OperationStatus;
                }
            }
        }
        finally
        {
            if (!pending)
            {
                Marshal.FreeHGlobal(overlapped);
            }
        }
    }
}
