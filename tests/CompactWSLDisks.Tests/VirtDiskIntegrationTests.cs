using System;
using System.IO;
using System.Runtime.InteropServices;
using CompactWSLDisks.Core;
using CompactWSLDisks.VirtualDisk;
using Microsoft.Win32.SafeHandles;
using Xunit;
using Xunit.Abstractions;

namespace CompactWSLDisks.Tests;

/// <summary>
/// Exercises the real virtdisk.dll calls against a freshly created, empty dynamic
/// VHDX in the temp folder. This validates the P/Invoke struct layouts
/// (OpenVirtualDisk V2, GetVirtualDiskInformation, CompactVirtualDisk with
/// OVERLAPPED + progress polling). Creating a VHDX normally does not require
/// administrator rights; attaching does, which the compactor treats as optional.
/// </summary>
public class VirtDiskIntegrationTests : IDisposable
{
    private const ulong MaximumSize = 64UL * 1024 * 1024;
    private readonly ITestOutputHelper _output;
    private readonly string _path;
    private readonly string? _createError;

    public VirtDiskIntegrationTests(ITestOutputHelper output)
    {
        _output = output;
        _path = Path.Combine(Path.GetTempPath(), "CompactWSLDisks-test-" + Guid.NewGuid().ToString("N") + ".vhdx");
        _createError = TestVhdx.TryCreate(_path, MaximumSize);
        if (_createError != null)
        {
            _output.WriteLine("Test-VHDX konnte nicht erzeugt werden: " + _createError);
        }
    }

    public void Dispose()
    {
        try
        {
            if (File.Exists(_path))
            {
                File.Delete(_path);
            }
        }
        catch
        {
            // best effort
        }
    }

    [Fact]
    public void VhdxInfo_ReadsSizesOfCreatedDisk()
    {
        if (_createError != null)
        {
            return; // environment does not allow creating virtual disks – nothing to verify
        }

        VhdxInfo? info = VhdxInfo.TryRead(_path, out string? error);

        Assert.True(info != null, "VhdxInfo.TryRead failed: " + error);
        Assert.Equal(MaximumSize, info!.VirtualSize);
        Assert.True(info.BlockSize > 0);
        Assert.True(info.SectorSize == 512 || info.SectorSize == 4096);
        Assert.Equal((ulong)new FileInfo(_path).Length, info.PhysicalSize);
    }

    [Fact]
    public void VirtDiskCompactor_CompactsCreatedDisk()
    {
        if (_createError != null)
        {
            return;
        }

        using var log = new Logger(verbose: true, logFile: null);
        var compactor = new VirtDiskCompactor(log);
        double lastProgress = -1;

        CompactResult result = compactor.Compact(_path, p => lastProgress = p);

        _output.WriteLine($"Success={result.Success} Attached={result.WasAttached} Error={result.Error} Duration={result.Duration}");
        Assert.True(result.Success, result.Error);
        Assert.Equal(100, lastProgress);
        Assert.True(File.Exists(_path));

        // The file must still be a valid VHDX afterwards.
        VhdxInfo? info = VhdxInfo.TryRead(_path, out string? error);
        Assert.True(info != null, error);
    }

    [Fact]
    public void VirtDiskCompactor_ReportsMissingFile()
    {
        using var log = new Logger(verbose: false, logFile: null);
        var compactor = new VirtDiskCompactor(log);

        CompactResult result = compactor.Compact(Path.Combine(Path.GetTempPath(), "does-not-exist-" + Guid.NewGuid().ToString("N") + ".vhdx"), null);

        Assert.False(result.Success);
        Assert.Contains("OpenVirtualDisk", result.Error);
    }

    [Fact]
    public void VhdxInfo_ReportsMissingFile()
    {
        VhdxInfo? info = VhdxInfo.TryRead(Path.Combine(Path.GetTempPath(), "nope-" + Guid.NewGuid().ToString("N") + ".vhdx"), out string? error);

        Assert.Null(info);
        Assert.False(string.IsNullOrEmpty(error));
    }

    /// <summary>Creates an empty dynamic VHDX via CreateVirtualDisk (CREATE_VIRTUAL_DISK_VERSION_1).</summary>
    private static class TestVhdx
    {
        private const uint CreateVirtualDiskVersion1 = 1;
        private const uint VirtualDiskAccessCreate = 0x00100000;
        private const uint CreateVirtualDiskFlagNone = 0;

        public static string? TryCreate(string path, ulong maximumSize)
        {
            VirtDiskNative.VirtualStorageType type = VirtDiskNative.StorageTypeFor(path);

            // CREATE_VIRTUAL_DISK_PARAMETERS (Version 1): ULONG Version; union (8-byte aligned) {
            //   GUID UniqueId; ULONGLONG MaximumSize; ULONG BlockSizeInBytes; ULONG SectorSizeInBytes;
            //   PCWSTR ParentPath; PCWSTR SourcePath; }
            int size = 40 + 2 * IntPtr.Size;
            IntPtr parameters = Marshal.AllocHGlobal(size);
            try
            {
                for (int i = 0; i < size; i++)
                {
                    Marshal.WriteByte(parameters, i, 0);
                }

                Marshal.WriteInt32(parameters, 0, (int)CreateVirtualDiskVersion1);
                Marshal.WriteInt64(parameters, 24, (long)maximumSize);
                Marshal.WriteInt32(parameters, 32, 0);   // default block size
                Marshal.WriteInt32(parameters, 36, 512); // sector size

                uint rc = CreateVirtualDisk(ref type, path, VirtualDiskAccessCreate, IntPtr.Zero, CreateVirtualDiskFlagNone, 0, parameters, IntPtr.Zero, out SafeFileHandle handle);
                if (rc != 0)
                {
                    return VirtDiskNative.DescribeError(rc);
                }

                handle.Dispose();
                return null;
            }
            finally
            {
                Marshal.FreeHGlobal(parameters);
            }
        }

        [DllImport("virtdisk.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint CreateVirtualDisk(
            ref VirtDiskNative.VirtualStorageType virtualStorageType,
            string path,
            uint virtualDiskAccessMask,
            IntPtr securityDescriptor,
            uint flags,
            uint providerSpecificFlags,
            IntPtr parameters,
            IntPtr overlapped,
            out SafeFileHandle handle);
    }
}
