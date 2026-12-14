using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text;

namespace SmartBackupMove.Infrastructure.Windows;

internal static partial class NativeMethods
{
    internal static SafeFileHandle OpenMoveSource(string path)=>Open(path,0x80010000,FileShare.Read,
        OpenReparsePoint|OpenNoRecall|0x08000000|0x40000000);

    [DllImport("kernel32.dll",EntryPoint="SetFileInformationByHandle",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetRenameInformation(SafeFileHandle handle,int informationClass,IntPtr information,uint size);

    internal static void RenameByHandle(SafeFileHandle handle,string destination)
    {
        var name=Encoding.Unicode.GetBytes(Path.GetFullPath(destination));
        var nameOffset=IntPtr.Size==8 ? 20 : 12;
        var size=checked(nameOffset+name.Length+2);
        var buffer=Marshal.AllocHGlobal(size);
        try
        {
            Marshal.Copy(new byte[size],0,buffer,size); // ReplaceIfExists=false, RootDirectory=NULL.
            Marshal.WriteInt32(buffer,nameOffset-4,name.Length);
            Marshal.Copy(name,0,IntPtr.Add(buffer,nameOffset),name.Length);
            if(!SetRenameInformation(handle,3,buffer,(uint)size)) throw Error(destination,Marshal.GetLastWin32Error());
        }
        finally {Marshal.FreeHGlobal(buffer);}
    }
}
