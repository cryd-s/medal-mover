using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace MedalMover
{
    public enum RecordingKind { Unknown, Clip, Session }

    public class Recording
    {
        public string FullPath { get; set; }
        public string RelativePath { get; set; }
        public RecordingKind Kind { get; set; }
        /// <summary>-1, wenn die ausgelagerte Datei gerade nicht erreichbar ist.</summary>
        public long Size { get; set; }
        public DateTime DateUtc { get; set; }
        public string LinkTarget { get; set; }
        public bool IsOffloaded { get { return LinkTarget != null; } }
    }

    /// <summary>Liest Medals Ordner und Datenbank. Schreibt nie etwas hinein.</summary>
    public static class MedalLibrary
    {
        static readonly string[] Extensions = { ".mp4", ".mkv", ".mov" };
        static readonly HashSet<string> SkipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "Temp", ".Thumbnails", "Thumbnails", "Reels", "Databases", "editor", "Video-Editor", "Screenshots" };

        public static string DatabaseDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Medal"); }
        }

        /// <summary>
        /// Medal speichert Metadaten binär: Schlüsselname, dann ein Byte mit Länge (obere 4 Bit) und Typ 7 (Text), dann der Text.
        /// </summary>
        public static RecordingKind Classify(byte[] metadata, string path)
        {
            if (Path.GetFileName(path).IndexOf("-trim-", StringComparison.OrdinalIgnoreCase) >= 0) return RecordingKind.Clip;
            if (metadata == null) return RecordingKind.Unknown;
            string text = Encoding.GetEncoding(28591).GetString(metadata);
            if (text.Contains("clipType\u0077session")) return RecordingKind.Session;
            if (text.Contains("clipType\u0047clip")) return RecordingKind.Clip;
            return RecordingKind.Unknown;
        }

        public static Recording Describe(string root, string path, RecordingKind kind)
        {
            return Describe(root, path, kind, new Dictionary<string, bool>());
        }

        static Recording Describe(string root, string path, RecordingKind kind, Dictionary<string, bool> reachable)
        {
            var rec = new Recording
            {
                FullPath = path,
                RelativePath = path.Substring(root.TrimEnd('\\').Length + 1),
                Kind = kind
            };
            var info = new FileInfo(path);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                rec.LinkTarget = Native.ReadLink(path);
                if (rec.LinkTarget == null) return null; // z. B. OneDrive-Platzhalter
                rec.Size = -1;
                rec.DateUtc = info.LastWriteTimeUtc;
                // Ein ausgeschaltetes Netzlaufwerk kostet pro Zugriff Sekunden, deshalb nur einmal je Laufwerk fragen.
                string volume = Path.GetPathRoot(rec.LinkTarget);
                bool ok;
                if (!reachable.TryGetValue(volume, out ok)) reachable[volume] = ok = Directory.Exists(volume);
                if (!ok) return rec;
                info = new FileInfo(rec.LinkTarget);
                if (!info.Exists) return rec;
            }
            rec.Size = info.Length;
            rec.DateUtc = info.LastWriteTimeUtc;
            return rec;
        }

        public static List<Recording> Scan(string root, IDictionary<string, RecordingKind> kinds)
        {
            var result = new List<Recording>();
            var reachable = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            var dirs = new Stack<string>();
            dirs.Push(Path.GetFullPath(root).TrimEnd('\\') + "\\");
            string start = dirs.Peek();
            while (dirs.Count > 0)
            {
                string dir = dirs.Pop();
                try
                {
                    foreach (var sub in new DirectoryInfo(dir).GetDirectories())
                        if (!SkipDirs.Contains(sub.Name) && (sub.Attributes & FileAttributes.ReparsePoint) == 0)
                            dirs.Push(sub.FullName);
                    foreach (string file in Directory.GetFiles(dir))
                    {
                        if (!Extensions.Contains(Path.GetExtension(file).ToLowerInvariant())) continue;
                        RecordingKind kind;
                        if (kinds == null || !kinds.TryGetValue(file, out kind)) kind = Classify(null, file);
                        try
                        {
                            var rec = Describe(start, file, kind, reachable);
                            if (rec != null) result.Add(rec);
                        }
                        catch (IOException) { } // gerade gelöscht oder umbenannt
                    }
                }
                catch (DirectoryNotFoundException) { if (dir == start) throw; }
                catch (UnauthorizedAccessException) { if (dir == start) throw; }
            }
            return result;
        }

        /// <summary>Art jeder Aufnahme laut Medal. null, wenn keine Datenbank lesbar ist.</summary>
        public static Dictionary<string, RecordingKind> ReadKinds()
        {
            Dictionary<string, RecordingKind> result = null;
            if (!Directory.Exists(DatabaseDir)) return null;
            var files = Directory.GetFiles(DatabaseDir, "medal-*.db").Where(f => f.EndsWith(".db", StringComparison.OrdinalIgnoreCase));
            foreach (string file in files.OrderBy(f => File.GetLastWriteTimeUtc(f)))
            {
                try
                {
                    var one = new Dictionary<string, RecordingKind>(StringComparer.OrdinalIgnoreCase);
                    ReadDatabase(file, one);
                    if (result == null) result = new Dictionary<string, RecordingKind>(StringComparer.OrdinalIgnoreCase);
                    foreach (var pair in one) result[pair.Key] = pair.Value;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return result;
        }

        /// <summary>Medal-Ordner aus den Pfaden in der Datenbank, oder null.</summary>
        public static string GuessRoot(IDictionary<string, RecordingKind> kinds)
        {
            if (kinds == null) return null;
            return kinds.Keys
                .Select(p => new { p, i = p.LastIndexOf(@"\Clips\", StringComparison.OrdinalIgnoreCase) })
                .Where(x => x.i > 0).Select(x => x.p.Substring(0, x.i))
                .GroupBy(p => p, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count())
                .Select(g => g.Key).FirstOrDefault(Directory.Exists);
        }

        // Gelesen wird eine Kopie, damit Medals laufende Datenbank nie gesperrt wird.
        static void ReadDatabase(string file, Dictionary<string, RecordingKind> result)
        {
            string dir = Path.Combine(Path.GetTempPath(), "MedalMover-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string copy = Path.Combine(dir, "medal.db");
                CopyShared(file, copy);
                if (File.Exists(file + "-wal")) CopyShared(file + "-wal", copy + "-wal");

                IntPtr db, stmt;
                int rc = sqlite3_open_v2(Utf8(copy), out db, 2, IntPtr.Zero);
                try
                {
                    if (rc != 0) throw new IOException("Medal-Datenbank nicht lesbar (" + rc + ")");
                    rc = sqlite3_prepare_v2(db, Utf8("select video_path, metadata from contents where video_path is not null"), -1, out stmt, IntPtr.Zero);
                    if (rc != 0) throw new IOException("Medal-Datenbank hat ein unbekanntes Format (" + rc + ")");
                    try
                    {
                        while ((rc = sqlite3_step(stmt)) == 100)
                        {
                            string path = Marshal.PtrToStringUni(sqlite3_column_text16(stmt, 0));
                            IntPtr blob = sqlite3_column_blob(stmt, 1);
                            byte[] data = new byte[sqlite3_column_bytes(stmt, 1)];
                            if (data.Length > 0) Marshal.Copy(blob, data, 0, data.Length);
                            if (!string.IsNullOrEmpty(path)) result[path] = Classify(data, path);
                        }
                        if (rc != 101) throw new IOException("Medal-Datenbank nicht lesbar (" + rc + ")");
                    }
                    finally { sqlite3_finalize(stmt); }
                }
                finally { sqlite3_close(db); }
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        static void CopyShared(string from, string to)
        {
            using (var src = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var dst = File.Create(to))
                src.CopyTo(dst);
        }

        static byte[] Utf8(string s) { return Encoding.UTF8.GetBytes(s + "\0"); }

        // winsqlite3.dll gehört zu Windows 10/11.
        [DllImport("winsqlite3")] static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
        [DllImport("winsqlite3")] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int len, out IntPtr stmt, IntPtr tail);
        [DllImport("winsqlite3")] static extern int sqlite3_step(IntPtr stmt);
        [DllImport("winsqlite3")] static extern IntPtr sqlite3_column_text16(IntPtr stmt, int col);
        [DllImport("winsqlite3")] static extern IntPtr sqlite3_column_blob(IntPtr stmt, int col);
        [DllImport("winsqlite3")] static extern int sqlite3_column_bytes(IntPtr stmt, int col);
        [DllImport("winsqlite3")] static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport("winsqlite3")] static extern int sqlite3_close(IntPtr db);
    }
}
