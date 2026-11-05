using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CompactWSLDisks.VirtualDisk;

/// <summary>P/Invoke declarations for the Windows Virtual Disk API (virtdisk.dll).</summary>
internal static class VirtDiskNative
{
    public const uint ErrorSuccess = 0;
    public const uint ErrorIoPending = 997;
    public const uint ErrorSharingViolation = 32;
    public const uint ErrorAccessDenied = 5;
    public const uint ErrorFileNotFound = 2;
    public const uint ErrorInsufficientBuffer = 122;

    public const uint VirtualStorageTypeDeviceUnknown = 0;
    public const uint VirtualStorageTypeDeviceVhd = 2;
    public const uint VirtualStorageTypeDeviceVhdx = 3;

    public static readonly Guid VirtualStorageTypeVendorMicrosoft = new Guid("EC984AEC-A0F9-47e9-901F-71415A66345B");

    [Flags]
    public enum VirtualDiskAccessMask : uint
    {
        None = 0,
        AttachRo = 0x00010000,
        AttachRw = 0x00020000,
        Detach = 0x00040000,
        GetInfo = 0x00080000,
        Create = 0x00100000,
        MetaOps = 0x00200000,
        Read = 0x000D0000,
        All = 0x003F0000,
    }

    [Flags]
    public enum OpenVirtualDiskFlag : uint
    {
        None = 0,
        NoParents = 1,
    }

    [Flags]
    public enum AttachVirtualDiskFlag : uint
    {
        None = 0,
        ReadOnly = 1,
        NoDriveLetter = 2,
        PermanentLifetime = 4,
        NoLocalHost = 8,
    }

    [Flags]
    public enum DetachVirtualDiskFlag : uint
    {
        None = 0,
    }

    [Flags]
    public enum CompactVirtualDiskFlag : uint
    {
        None = 0,
        NoZeroScan = 1,
        NoBlockMoves = 2,
    }

    public enum GetVirtualDiskInfoVersion : uint
    {
        Size = 1,
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VirtualStorageType
    {
        public uint DeviceId;
        public Guid VendorId;
    }

    /// <summary>OPEN_VIRTUAL_DISK_PARAMETERS with Version = OPEN_VIRTUAL_DISK_VERSION_2.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct OpenVirtualDiskParametersV2
    {
        public uint Version;
        public int GetInfoOnly;
        public int ReadOnly;
        public Guid ResiliencyGuid;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct AttachVirtualDiskParametersV1
    {
        public uint Version;
        public uint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct CompactVirtualDiskParametersV1
    {
        public uint Version;
        public uint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VirtualDiskProgress
    {
        public uint OperationStatus;
        public ulong CurrentValue;
        public ulong CompletionValue;
    }

    [DllImport("virtdisk.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    public static extern uint OpenVirtualDisk(
        ref VirtualStorageType virtualStorageType,
        string path,
        VirtualDiskAccessMask virtualDiskAccessMask,
        OpenVirtualDiskFlag flags,
        ref OpenVirtualDiskParametersV2 parameters,
        out SafeFileHandle handle);

    [DllImport("virtdisk.dll", ExactSpelling = true)]
    public static extern uint AttachVirtualDisk(
        SafeFileHandle virtualDiskHandle,
        IntPtr securityDescriptor,
        AttachVirtualDiskFlag flags,
        uint providerSpecificFlags,
        ref AttachVirtualDiskParametersV1 parameters,
        IntPtr overlapped);

    [DllImport("virtdisk.dll", ExactSpelling = true)]
    public static extern uint DetachVirtualDisk(
        SafeFileHandle virtualDiskHandle,
        DetachVirtualDiskFlag flags,
        uint providerSpecificFlags);

    [DllImport("virtdisk.dll", ExactSpelling = true)]
    public static extern uint CompactVirtualDisk(
        SafeFileHandle virtualDiskHandle,
        CompactVirtualDiskFlag flags,
        ref CompactVirtualDiskParametersV1 parameters,
        IntPtr overlapped);

    [DllImport("virtdisk.dll", ExactSpelling = true)]
    public static extern uint GetVirtualDiskOperationProgress(
        SafeFileHandle virtualDiskHandle,
        IntPtr overlapped,
        ref VirtualDiskProgress progress);

    [DllImport("virtdisk.dll", ExactSpelling = true)]
    public static extern uint GetVirtualDiskInformation(
        SafeFileHandle virtualDiskHandle,
        ref uint virtualDiskInfoSize,
        IntPtr virtualDiskInfo,
        IntPtr sizeUsed);

    public static VirtualStorageType StorageTypeFor(string path)
    {
        string ext = System.IO.Path.GetExtension(path);
        uint device = ext.Equals(".vhd", StringComparison.OrdinalIgnoreCase) ? VirtualStorageTypeDeviceVhd : VirtualStorageTypeDeviceVhdx;
        return new VirtualStorageType { DeviceId = device, VendorId = VirtualStorageTypeVendorMicrosoft };
    }

    public static string DescribeError(uint code)
    {
        string text = new System.ComponentModel.Win32Exception(unchecked((int)code)).Message;
        string hint = code switch
        {
            ErrorSharingViolation => " (Datei wird noch verwendet – läuft WSL oder Docker Desktop noch?)",
            ErrorAccessDenied => " (Zugriff verweigert – Administratorrechte erforderlich?)",
            ErrorFileNotFound => " (Datei nicht gefunden)",
            _ => string.Empty,
        };
        return $"{text} [Win32 {code}]{hint}";
    }
}
