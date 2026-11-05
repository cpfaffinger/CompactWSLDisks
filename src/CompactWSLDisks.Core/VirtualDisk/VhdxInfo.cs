using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using static CompactWSLDisks.VirtualDisk.VirtDiskNative;

namespace CompactWSLDisks.VirtualDisk;

/// <summary>Size information reported by the Virtual Disk API for a VHD/VHDX file.</summary>
internal sealed class VhdxInfo
{
    private VhdxInfo(ulong virtualSize, ulong physicalSize, uint blockSize, uint sectorSize)
    {
        VirtualSize = virtualSize;
        PhysicalSize = physicalSize;
        BlockSize = blockSize;
        SectorSize = sectorSize;
    }

    /// <summary>Maximum size the disk can grow to as seen by the guest.</summary>
    public ulong VirtualSize { get; }

    /// <summary>Current size of the backing file.</summary>
    public ulong PhysicalSize { get; }

    public uint BlockSize { get; }

    public uint SectorSize { get; }

    /// <summary>Reads the size information; returns null (with an error description) when it is not accessible.</summary>
    public static VhdxInfo? TryRead(string path, out string? error)
    {
        error = null;
        VirtualStorageType storageType = StorageTypeFor(path);
        var parameters = new OpenVirtualDiskParametersV2 { Version = 2, GetInfoOnly = 1, ReadOnly = 1, ResiliencyGuid = Guid.Empty };

        uint rc = OpenVirtualDisk(ref storageType, path, VirtualDiskAccessMask.None, OpenVirtualDiskFlag.NoParents, ref parameters, out SafeFileHandle handle);
        if (rc != ErrorSuccess)
        {
            error = DescribeError(rc);
            return null;
        }

        using (handle)
        {
            const int bufferSize = 256;
            IntPtr buffer = Marshal.AllocHGlobal(bufferSize);
            try
            {
                for (int i = 0; i < bufferSize; i++)
                {
                    Marshal.WriteByte(buffer, i, 0);
                }

                Marshal.WriteInt32(buffer, 0, (int)GetVirtualDiskInfoVersion.Size);
                uint size = bufferSize;
                rc = GetVirtualDiskInformation(handle, ref size, buffer, IntPtr.Zero);
                if (rc != ErrorSuccess)
                {
                    error = DescribeError(rc);
                    return null;
                }

                // GET_VIRTUAL_DISK_INFO: ULONG Version; union (8-byte aligned) { ULONGLONG VirtualSize; ULONGLONG PhysicalSize; ULONG BlockSize; ULONG SectorSize; }
                ulong virtualSize = (ulong)Marshal.ReadInt64(buffer, 8);
                ulong physicalSize = (ulong)Marshal.ReadInt64(buffer, 16);
                uint blockSize = (uint)Marshal.ReadInt32(buffer, 24);
                uint sectorSize = (uint)Marshal.ReadInt32(buffer, 28);
                return new VhdxInfo(virtualSize, physicalSize, blockSize, sectorSize);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }
}
