using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace CompactWSLDisks.Core;

/// <summary>Size information for a file: logical length and actually allocated bytes on disk.</summary>
internal readonly struct FileSizeInfo
{
    public FileSizeInfo(long length, long sizeOnDisk)
    {
        Length = length;
        SizeOnDisk = sizeOnDisk;
    }

    /// <summary>Logical file length (what Explorer shows as "Größe").</summary>
    public long Length { get; }

    /// <summary>Allocated bytes ("Größe auf Datenträger"); smaller than Length for sparse files.</summary>
    public long SizeOnDisk { get; }

    public static FileSizeInfo Read(string path)
    {
        var fi = new FileInfo(path);
        long length = fi.Length;
        long onDisk = GetSizeOnDisk(path, length);
        return new FileSizeInfo(length, onDisk);
    }

    private static long GetSizeOnDisk(string path, long fallback)
    {
        uint low = NativeMethods.GetCompressedFileSizeW(path, out uint high);
        if (low == 0xFFFFFFFF)
        {
            int err = Marshal.GetLastWin32Error();
            if (err != 0)
            {
                return fallback;
            }
        }

        return ((long)high << 32) | low;
    }

    /// <summary>Returns true when the file can be opened exclusively (i.e. nobody else has it open).</summary>
    public static bool IsFileUnlocked(string path, out int win32Error)
    {
        win32Error = 0;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException ex)
        {
            win32Error = Marshal.GetHRForException(ex) & 0xFFFF;
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            win32Error = 5;
            return false;
        }
    }

    /// <summary>Waits until the file is unlocked or the timeout elapses.</summary>
    public static bool WaitForUnlock(string path, TimeSpan timeout, Action<TimeSpan>? onWaiting = null)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        DateTime start = DateTime.UtcNow;
        while (true)
        {
            if (IsFileUnlocked(path, out _))
            {
                return true;
            }

            if (DateTime.UtcNow >= deadline)
            {
                return false;
            }

            onWaiting?.Invoke(DateTime.UtcNow - start);
            Thread.Sleep(1000);
        }
    }

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern uint GetCompressedFileSizeW(string lpFileName, out uint lpFileSizeHigh);
    }
}
