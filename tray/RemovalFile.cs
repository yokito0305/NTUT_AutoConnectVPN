using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AutoVPN
{
    // Snapshots use volume + file index, not the filename alone. Personal files
    // (in particular the credential) are identified without reading their contents.
    internal sealed class RemovalFile
    {
        internal readonly string PathName, Identity, Hash;
        internal readonly long Size, Written;
        internal readonly bool Directory;

        internal RemovalFile(string path, string hash = null, bool directory = false)
        {
            PathName = Path.GetFullPath(path);
            Directory = directory;
            using (var file = new RemovalHandle(PathName, directory, false, hash != null))
            {
                Identity = file.Identity;
                Size = file.Size;
                Written = file.Written;
                if (hash != null)
                {
                    Hash = file.Digest();
                    if (hash != "" && hash != Hash) throw new InvalidDataException("內容已變更");
                }
            }
        }

        internal void Verify(RemovalHandle file, bool allowAppend)
        {
            if (file.Identity != Identity || (!Directory && (allowAppend ? file.Size < Size :
                file.Written != Written || file.Size != Size)) || (Hash != null && file.Digest() != Hash))
                throw new IOException("預覽後檔案已變更，請重新預覽。");
        }

        internal void Recheck(bool allowAppend = false)
        {
            using (var file = new RemovalHandle(PathName, Directory, false, Hash != null))
                Verify(file, allowAppend);
        }

        internal RemovalHandle Reserve(bool allowAppend = false)
        {
            var file = new RemovalHandle(PathName, Directory, true, Hash != null);
            try { Verify(file, allowAppend); return file; }
            catch { file.Dispose(); throw; }
        }
    }

    // Deny rename and writes during the commit, and delete the checked object
    // through that same handle. Do not follow junctions, symlinks or hard links.
    internal sealed class RemovalHandle : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Information
        {
            internal uint Attributes;
            internal System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
            internal uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, IntPtr security,
            uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle file, out Information info);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder path, uint size, uint flags);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind, ref byte delete, uint size);

        private readonly SafeFileHandle handle;
        private FileStream contents;
        internal readonly string Identity;
        internal readonly long Size, Written;

        internal static bool Exists(string path)
        {
            try { File.GetAttributes(path); return true; }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
        }

        internal static void CheckParents(string path)
        {
            if (path.StartsWith(@"\\") || Path.GetPathRoot(path) == path)
                throw new IOException("不支援網路路徑或磁碟根目錄。");
            for (var dir = new DirectoryInfo(Path.GetDirectoryName(path)); dir != null; dir = dir.Parent)
                if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("路徑包含目錄連結。");
        }

        internal RemovalHandle(string path, bool directory, bool reserve, bool read)
        {
            CheckParents(path);
            const uint Delete = 0x10000, ReadAttributes = 0x80, GenericRead = 0x80000000;
            const uint OpenExisting = 3, OpenReparsePoint = 0x200000, BackupSemantics = 0x2000000;
            uint access = (reserve ? Delete : 0) | (read ? GenericRead : ReadAttributes);
            handle = CreateFileW(path, access, reserve ? FileShare.Read : FileShare.ReadWrite | FileShare.Delete,
                IntPtr.Zero, OpenExisting, OpenReparsePoint | (directory ? BackupSemantics : 0), IntPtr.Zero);
            try
            {
                Information info;
                if (handle.IsInvalid || !GetFileInformationByHandle(handle, out info))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                var attributes = (FileAttributes)info.Attributes;
                var resolved = new StringBuilder(1024);
                uint count = GetFinalPathNameByHandleW(handle, resolved, (uint)resolved.Capacity, 0);
                if (count == 0 || count >= resolved.Capacity ||
                    !String.Equals(resolved.ToString(), @"\\?\" + path, StringComparison.OrdinalIgnoreCase) ||
                    (attributes & FileAttributes.ReparsePoint) != 0 ||
                    ((attributes & FileAttributes.Directory) != 0) != directory || (!directory && info.Links != 1))
                    throw new IOException("無法確認檔案歸屬，請檢查連結與路徑。");
                if (reserve && !directory && (attributes & FileAttributes.ReadOnly) != 0)
                    throw new IOException("檔案為唯讀。");
                Identity = String.Format("{0:X8}{1:X8}{2:X8}{3:X8}{4:X8}", info.Volume, info.IndexHigh,
                    info.IndexLow, info.Created.dwHighDateTime, info.Created.dwLowDateTime);
                Size = ((long)info.SizeHigh << 32) | info.SizeLow;
                Written = ((long)info.Written.dwHighDateTime << 32) | (uint)info.Written.dwLowDateTime;
                if (read) contents = new FileStream(handle, FileAccess.Read);
            }
            catch { Dispose(); throw; }
        }

        internal string Digest()
        {
            contents.Position = 0;
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(contents)).Replace("-", "");
        }

        internal void Delete()
        {
            byte yes = 1;
            const int FileDispositionInfo = 4;
            if (!SetFileInformationByHandle(handle, FileDispositionInfo, ref yes, 1))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            Dispose();
        }

        public void Dispose()
        {
            if (contents != null) contents.Dispose();
            handle.Dispose();
        }
    }
}
