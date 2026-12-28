using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace CodexMarkdownReader.Core
{
    // FILE_BASIC_INFO.ChangeTime also changes when a program restores LastWriteTime.
    // Query attributes only. Do not preload the contents of unselected attachments.
    internal static class FileRevision
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct BasicInfo
        {
            public long CreationTime, LastAccessTime, LastWriteTime, ChangeTime;
            public uint Attributes;
        }

        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, FileShare sharing,
            IntPtr security, FileMode mode, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError=true)]
        private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int type,
            out BasicInfo info, uint size);

        internal static long ChangeTime(string path)
        {
            using (var handle=CreateFile(path, 0x80, FileShare.ReadWrite|FileShare.Delete, IntPtr.Zero,
                FileMode.Open, 0x00200000, IntPtr.Zero))
            {
                BasicInfo info;
                if (!handle.IsInvalid && GetFileInformationByHandleEx(handle,0,out info,(uint)Marshal.SizeOf(typeof(BasicInfo))))
                    return info.ChangeTime;
            }
            return 0;
        }

        // Supplement metadata on volumes with coarse timestamp precision. Only for
        // explicitly selected files, never while scanning a document or library.
        internal static string Fingerprint(string path,long length)
        {
            return FingerprintChecked(path,length,null);
        }

        internal static string FingerprintChecked(string path,long length,Action<long> checkpoint)
        {
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan))
                return Digest(file,length,checkpoint,null);
        }

        // Hash the same bytes a recipient will see. Never allocate a second file-sized buffer.
        internal static string Digest(Stream input,long length,Action<long> checkpoint,Stream copy)
        {
            if (input.Length!=length) throw new IOException("文件内容已发生变化，请重新确认。");
            using (SHA256 sha=SHA256.Create())
            {
                var buffer=new byte[81920];
                long read=0;
                for (;;)
                {
                    if (checkpoint!=null) checkpoint(read);
                    int n=input.Read(buffer,0,buffer.Length);
                    if (n==0) break;
                    if (n>length-read) throw new IOException("文件长度已变化，请重新确认。");
                    sha.TransformBlock(buffer,0,n,buffer,0);
                    if (copy!=null) copy.Write(buffer,0,n);
                    read+=n;
                }
                if (read!=length) throw new IOException("文件未完整读取，请重新确认。");
                sha.TransformFinalBlock(buffer,0,0);
                return Convert.ToBase64String(sha.Hash);
            }
        }
    }
}
