using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MedalMover
{
    /// <summary>Windows-Aufrufe, die .NET Framework nicht selbst anbietet.</summary>
    public static class Native
    {
        const int LinkFlagUnprivileged = 2;
        const int MoveReplace = 1, MoveWriteThrough = 8;
        const uint TagSymlink = 0xA000000C;
        const uint GetReparsePoint = 0x900A8;

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern byte CreateSymbolicLinkW(string link, string target, int flags);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool MoveFileExW(string from, string to, int flags);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetDiskFreeSpaceExW(string dir, out ulong available, out ulong total, out ulong free);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateFileW(string name, uint access, FileShare share, IntPtr security, int disposition, uint flags, IntPtr template);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool DeviceIoControl(IntPtr h, uint code, IntPtr inBuf, int inSize, byte[] outBuf, int outSize, out int returned, IntPtr overlapped);
        [DllImport("kernel32")]
        static extern bool CloseHandle(IntPtr h);
        [DllImport("mpr", CharSet = CharSet.Unicode)]
        static extern int WNetGetConnectionW(string local, StringBuilder remote, ref int length);

        static IOException LastError(string what)
        {
            int code = Marshal.GetLastWin32Error();
            return new IOException(what + ": " + new Win32Exception(code).Message, unchecked((int)0x80070000) | code);
        }

        public static void CreateLink(string link, string target)
        {
            if (CreateSymbolicLinkW(link, target, LinkFlagUnprivileged) == 0)
                throw LastError("Link konnte nicht angelegt werden");
        }

        /// <summary>Ersetzt <paramref name="to"/> in einem Schritt. Links werden dabei selbst ersetzt, nicht ihr Ziel.</summary>
        public static void ReplaceFile(string from, string to)
        {
            if (!MoveFileExW(from, to, MoveReplace | MoveWriteThrough))
                throw LastError("Datei konnte nicht ersetzt werden");
        }

        /// <summary>Ziel eines symbolischen Links, auch wenn das Ziel gerade nicht erreichbar ist. Sonst null.</summary>
        public static string ReadLink(string path)
        {
            const uint openReparsePoint = 0x00200000, backupSemantics = 0x02000000;
            IntPtr h = CreateFileW(path, 0, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, 3,
                openReparsePoint | backupSemantics, IntPtr.Zero);
            if (h == new IntPtr(-1)) return null;
            try
            {
                byte[] b = new byte[16 * 1024];
                int n;
                if (!DeviceIoControl(h, GetReparsePoint, IntPtr.Zero, 0, b, b.Length, out n, IntPtr.Zero)) return null;
                if (BitConverter.ToUInt32(b, 0) != TagSymlink) return null;
                string print = Encoding.Unicode.GetString(b, 20 + BitConverter.ToUInt16(b, 12), BitConverter.ToUInt16(b, 14));
                if (print.Length > 0) return print;
                string sub = Encoding.Unicode.GetString(b, 20 + BitConverter.ToUInt16(b, 8), BitConverter.ToUInt16(b, 10));
                if (sub.StartsWith(@"\??\UNC\")) return @"\\" + sub.Substring(8);
                return sub.StartsWith(@"\??\") ? sub.Substring(4) : sub;
            }
            finally { CloseHandle(h); }
        }

        public static bool GetSpace(string dir, out long available, out long total)
        {
            available = total = 0;
            if (string.IsNullOrEmpty(dir)) return false;
            ulong a, t, f;
            bool ok = GetDiskFreeSpaceExW(dir.EndsWith("\\") ? dir : dir + "\\", out a, out t, out f);
            available = (long)a;
            total = (long)t;
            return ok && t > 0;
        }

        /// <summary>Macht aus einem verbundenen Laufwerk (Z:\x) den Netzwerkpfad, damit Links unabhängig vom Buchstaben sind.</summary>
        public static string ToUnc(string path)
        {
            if (path.Length < 2 || path[1] != ':') return path;
            int len = 1024;
            var sb = new StringBuilder(len);
            if (WNetGetConnectionW(path.Substring(0, 2), sb, ref len) != 0) return path;
            return sb.ToString().TrimEnd('\\') + path.Substring(2);
        }

        /// <summary>Prüft durch Ausprobieren, ob in diesem Ordner Links angelegt werden dürfen.</summary>
        public static bool CanCreateLinks(string dir)
        {
            string probe = Path.Combine(dir, Guid.NewGuid().ToString("N") + Mover.LinkSuffix);
            if (CreateSymbolicLinkW(probe, "medalmover-test", LinkFlagUnprivileged) == 0) return false;
            File.Delete(probe);
            return true;
        }
    }
}
