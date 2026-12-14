using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using SmartBackupMove.Core.Models;

namespace SmartBackupMove.Infrastructure.Windows;

internal static partial class NativeMethods
{
    private const uint BackupSemantics = 0x02000000;
    private const uint OpenReparsePoint = 0x00200000;
    private const uint OpenNoRecall = 0x00100000;

    [StructLayout(LayoutKind.Sequential)]
    internal struct HandleInfo
    {
        internal uint Attributes;
        internal uint CreationLow, CreationHigh, AccessLow, AccessHigh, WriteLow, WriteHigh;
        internal uint VolumeSerial, SizeHigh, SizeLow, NumberOfLinks, IndexHigh, IndexLow;
        internal readonly long Length => ((long)SizeHigh << 32) | SizeLow;
        internal readonly FileIdentity Identity => new(VolumeSerial.ToString("x8", CultureInfo.InvariantCulture),
            (((ulong)IndexHigh << 32) | IndexLow).ToString("x16", CultureInfo.InvariantCulture));
        internal readonly DateTimeOffset LastWriteUtc => DateTime.FromFileTimeUtc(((long)WriteHigh << 32) | WriteLow);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StreamData
    {
        internal long StreamSize;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 296)]
        internal string StreamName;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, FileShare share,
        IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateDirectory(string path, IntPtr security);

    internal static void CreateNewDirectory(string path)
    {
        if (!CreateDirectory(ExtendedPath(path), IntPtr.Zero))
            throw Error(path, Marshal.GetLastWin32Error());
    }

    internal static SafeFileHandle OpenMutableMetadata(string path) =>
        Open(path, 0x80, FileShare.ReadWrite, BackupSemantics | OpenNoRecall | OpenReparsePoint);

    internal static SafeFileHandle OpenWriterLock(string path)
    {
        var handle = CreateFile(ExtendedPath(path), 0xC0000000, FileShare.None, IntPtr.Zero, 4,
            OpenNoRecall | OpenReparsePoint, IntPtr.Zero);
        if (!handle.IsInvalid) return handle;
        var error = Marshal.GetLastWin32Error();
        handle.Dispose();
        throw Error(path, error);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out HandleInfo info);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int informationClass, out uint flags, uint size);

    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder buffer, uint length, uint flags);

    [DllImport("kernel32.dll", EntryPoint = "FindFirstStreamW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindFirstStream(string path, int level, out StreamData data, uint flags);

    [DllImport("kernel32.dll", EntryPoint = "FindNextStreamW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindNextStream(IntPtr handle, out StreamData data);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindClose(IntPtr handle);

    internal static SafeFileHandle OpenMetadata(string path, bool followLinks = false, bool stable = false)
        => Open(path, 0x80, stable ? FileShare.Read : FileShare.ReadWrite | FileShare.Delete,
            BackupSemantics | OpenNoRecall | (followLinks ? 0 : OpenReparsePoint));

    internal static SafeFileHandle OpenData(string path) => Open(path, 0x80000000, FileShare.Read,
        OpenReparsePoint | OpenNoRecall | 0x08000000 | 0x40000000);

    internal static SafeFileHandle OpenCommitRead(string path) => Open(path,0x80000000,FileShare.Read | FileShare.Delete,
        OpenReparsePoint | OpenNoRecall | 0x08000000 | 0x40000000);

    internal static SafeFileHandle OpenRecoveryReadWrite(string path) => Open(path,0xC0000000,FileShare.Read,
        OpenReparsePoint | OpenNoRecall | 0x40000000);

    internal static SafeFileHandle OpenStagingForDeletion(string path) => Open(path,0x10000|0x80,FileShare.Read,OpenReparsePoint|OpenNoRecall);
    [DllImport("kernel32.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle,int informationClass,ref byte information,uint size);
    internal static void DeleteStagingByHandle(SafeFileHandle handle)
    {
        byte delete=1;
        if(!SetFileInformationByHandle(handle,4,ref delete,1)) throw Error("staging của operation",Marshal.GetLastWin32Error());
    }

    private static SafeFileHandle Open(string path, uint access, FileShare share, uint flags)
    {
        var handle = CreateFile(ExtendedPath(path), access, share, IntPtr.Zero, 3, flags, IntPtr.Zero);
        if (!handle.IsInvalid)
            return handle;
        var error = Marshal.GetLastWin32Error();
        handle.Dispose();
        throw Error(path, error);
    }

    internal static HandleInfo GetInfo(SafeFileHandle handle, string path)
    {
        if (!GetFileInformationByHandle(handle, out var info))
            throw Error(path, Marshal.GetLastWin32Error());
        return info;
    }

    internal static void RejectCaseSensitive(SafeFileHandle handle, string path)
    {
        // FILE_INFO_BY_HANDLE_CLASS.FileCaseSensitiveInfo = 23, FILE_CS_FLAG_CASE_SENSITIVE_DIR = 1.
        if (!GetFileInformationByHandleEx(handle, 23, out var flags, sizeof(uint)))
            throw Error(path, Marshal.GetLastWin32Error());
        if ((flags & 1) != 0)
            throw new IOException($"{path}: thư mục bật phân biệt hoa thường, ngoài phạm vi MVP.");
    }

    internal static string GetFinalPath(SafeFileHandle handle, string path)
    {
        var buffer = new StringBuilder(512);
        var length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, 0);
        if (length >= buffer.Capacity)
        {
            buffer = new StringBuilder(checked((int)length + 1));
            length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, 0);
        }
        if (length == 0 || length >= buffer.Capacity)
            throw Error(path, Marshal.GetLastWin32Error());
        var result = buffer.ToString();
        if (result.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            return @"\\" + result[8..];
        return result.StartsWith(@"\\?\", StringComparison.Ordinal) ? result[4..] : result;
    }

    internal static bool HasAlternateDataStreams(string path)
    {
        var search = FindFirstStream(ExtendedPath(path), 0, out var data, 0);
        if (search == new IntPtr(-1))
        {
            var error = Marshal.GetLastWin32Error();
            if (error == 38)
                return false;
            throw Error(path, error);
        }
        try
        {
            do
            {
                if (!string.Equals(data.StreamName, "::$DATA", StringComparison.OrdinalIgnoreCase))
                    return true;
            } while (FindNextStream(search, out data));
            var error = Marshal.GetLastWin32Error();
            if (error != 38)
                throw Error(path, error);
            return false;
        }
        finally { FindClose(search); }
    }

    internal static string ExtendedPath(string path)
    {
        var full = Path.GetFullPath(path);
        return full.StartsWith(@"\\?\", StringComparison.Ordinal) ? full :
            full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full[2..] : @"\\?\" + full;
    }

    private static IOException Error(string path, int error) =>
        new($"{path}: {new Win32Exception(error).Message} (Win32 {error}).", new Win32Exception(error));
}
