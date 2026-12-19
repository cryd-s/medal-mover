using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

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
        static extern bool GetVolumeInformationW(string root, IntPtr name, int nameLength, IntPtr serial, IntPtr maxComponent, IntPtr flags, StringBuilder fileSystem, int fileSystemLength);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateFileW(string name, uint access, FileShare share, IntPtr security, int disposition, uint flags, IntPtr template);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool DeviceIoControl(IntPtr h, uint code, IntPtr inBuf, int inSize, byte[] outBuf, int outSize, out int returned, IntPtr overlapped);
        [DllImport("kernel32")]
        static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool GetFileInformationByHandle(IntPtr h, [Out] uint[] info);
        [DllImport("mpr", CharSet = CharSet.Unicode)]
        static extern int WNetGetConnectionW(string local, StringBuilder remote, ref int length);

        [DllImport("dwmapi")]
        static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);

        /// <summary>Titelleiste passend zum Fenster. Ältere Windows-Versionen ignorieren das.</summary>
        public static void BlackTitleBar(IntPtr window)
        {
            int on = 1, black = 0;
            DwmSetWindowAttribute(window, 20, ref on, 4);
            DwmSetWindowAttribute(window, 35, ref black, 4);
        }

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

        /// <summary>Wiederholt, solange die Datei nur kurz gesperrt ist, etwa durch Virenscanner oder Suchindex.</summary>
        public static void Patiently(TimeSpan patience, Action action)
        {
            var waited = Stopwatch.StartNew();
            while (true)
            {
                try { action(); return; }
                catch (IOException ex)
                {
                    int code = ex.HResult & 0xFFFF; // Zugriff verweigert, Freigabe- oder Sperrkonflikt
                    if ((code != 5 && code != 32 && code != 33) || waited.Elapsed > patience) throw;
                }
                Thread.Sleep(100);
            }
        }

        /// <summary>Benennt um, ohne je etwas zu überschreiben, und wartet, bis das auf der Platte steht.</summary>
        public static void MoveNew(string from, string to)
        {
            if (!MoveFileExW(from, to, MoveWriteThrough))
                throw LastError("Datei konnte nicht umbenannt werden");
        }

        /// <summary>Liegen beide Ordner auf demselben Datenträger? Erkennt auch Umwege über Freigaben, subst und Junctions.</summary>
        public static bool SameVolume(string a, string b)
        {
            if (string.Equals(Path.GetPathRoot(ToUnc(a)).TrimEnd('\\'), Path.GetPathRoot(ToUnc(b)).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return true;
            uint serial = VolumeSerial(a);
            return serial != 0 && serial == VolumeSerial(b);
        }

        static uint VolumeSerial(string dir)
        {
            IntPtr h = CreateFileW(dir, 0, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
            if (h == new IntPtr(-1)) return 0;
            try
            {
                var info = new uint[13]; // BY_HANDLE_FILE_INFORMATION, Feld 7 ist die Seriennummer des Datenträgers
                return GetFileInformationByHandle(h, info) ? info[7] : 0;
            }
            finally { CloseHandle(h); }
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

        /// <summary>Dateisystem des Datenträgers, etwa NTFS, exFAT oder FAT32. Leer, wenn unbekannt.</summary>
        public static string FileSystem(string dir)
        {
            var name = new StringBuilder(64);
            return GetVolumeInformationW(Path.GetPathRoot(dir).TrimEnd('\\') + "\\", IntPtr.Zero, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, name, name.Capacity)
                ? name.ToString() : "";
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
