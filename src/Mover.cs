using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace MedalMover
{
    public class FileBusyException : IOException
    {
        public FileBusyException(string path) : base("Datei ist in Benutzung: " + Path.GetFileName(path)) { }
    }

    public class TargetChoice
    {
        public string Path;
        public bool AnyReachable;
    }

    /// <summary>
    /// Verschiebt einzelne Aufnahmen. Ein Original verschwindet erst, wenn die Kopie per SHA-256 geprüft ist
    /// und der Link bereits funktioniert; der Austausch selbst ist ein einziger Schritt im Dateisystem.
    /// </summary>
    public class Mover
    {
        public const string PartSuffix = ".medalmover-part";
        public const string LinkSuffix = ".medalmover-link";
        public const string BackSuffix = ".medalmover-back";
        public const long Reserve = 5L * 1024 * 1024 * 1024;
        const int BufferSize = 4 * 1024 * 1024;

        public Action<string, string> CreateLink = Native.CreateLink;
        public Func<string, long> FreeBytes = dir =>
        {
            long free, total;
            return Native.GetSpace(dir, out free, out total) ? free : 0;
        };

        /// <summary>Phase, erledigte Bytes, gesamte Bytes.</summary>
        public event Action<string, long, long> Progress;

        /// <summary>Erstes erreichbares Ziel mit genug Platz. Path ist null, wenn keines passt.</summary>
        public TargetChoice PickTarget(IEnumerable<string> targets, long size)
        {
            var choice = new TargetChoice();
            foreach (string target in targets)
            {
                if (!Directory.Exists(target)) continue;
                choice.AnyReachable = true;
                if (FreeBytes(target) < size + Reserve) continue;
                choice.Path = target;
                break;
            }
            return choice;
        }

        public string Offload(Recording rec, string targetRoot, CancellationToken ct)
        {
            string source = rec.FullPath;
            if (Native.ReadLink(source) != null) throw new IOException("Aufnahme ist bereits ausgelagert.");
            EnsureIdle(source);
            string wanted = Path.Combine(Native.ToUnc(targetRoot), rec.RelativePath);
            string dest = null;
            bool created = false;
            string link = source + LinkSuffix;
            try
            {
                long length;
                DateTime written;
                using (var src = OpenRead(source))
                {
                    length = src.Length;
                    written = File.GetLastWriteTimeUtc(source);
                    Directory.CreateDirectory(Path.GetDirectoryName(wanted));
                    byte[] sourceHash = null;
                    for (int i = 1; dest == null; i++)
                    {
                        string name = i == 1 ? wanted : Path.Combine(Path.GetDirectoryName(wanted),
                            Path.GetFileNameWithoutExtension(wanted) + " (" + i + ")" + Path.GetExtension(wanted));
                        if (!File.Exists(name))
                        {
                            CopyVerified(src, name, File.GetCreationTimeUtc(source), written, ct);
                            created = true;
                            dest = name;
                        }
                        else if (new FileInfo(name).Length == length)
                        {
                            // Meist Rest eines früheren Laufs, der vor dem Verlinken abbrach.
                            if (sourceHash == null) sourceHash = Hash(src, "Vergleiche", ct);
                            using (var existing = OpenRead(name))
                                if (Hash(existing, "Vergleiche", ct).SequenceEqual(sourceHash)) dest = name;
                        }
                    }
                }

                if (Native.ReadLink(link) != null) File.Delete(link);
                CreateLink(link, dest);
                if (!LinkDelivers(link, length)) throw new IOException("Link liefert nicht die erwartete Datei.");
                var now = new FileInfo(source);
                if (now.Length != length || now.LastWriteTimeUtc != written) throw new FileBusyException(source);
                ct.ThrowIfCancellationRequested();
                EnsureIdle(source);
                Native.ReplaceFile(link, source);
                created = false;
                return dest;
            }
            finally
            {
                if (Native.ReadLink(link) != null) TryDelete(link);
                if (created) TryDelete(dest);
            }
        }

        /// <summary>Holt eine ausgelagerte Aufnahme zurück. Liefert false, wenn die Datei am Ziel nicht entfernt werden konnte.</summary>
        public bool Restore(Recording rec, CancellationToken ct)
        {
            string target = Native.ReadLink(rec.FullPath);
            if (target == null) throw new IOException("Aufnahme ist nicht ausgelagert.");
            if (!File.Exists(target)) throw new IOException("Ausgelagerte Datei ist nicht erreichbar: " + target);
            EnsureIdle(target);
            string temp = rec.FullPath + BackSuffix;
            if (File.Exists(temp)) File.Delete(temp);
            using (var src = OpenRead(target))
            {
                if (FreeBytes(Path.GetDirectoryName(rec.FullPath)) < src.Length + Reserve)
                    throw new IOException("Auf dem Medal-Laufwerk ist nicht genug Platz.");
                CopyVerified(src, temp, File.GetCreationTimeUtc(target), File.GetLastWriteTimeUtc(target), ct);
            }
            try { Native.ReplaceFile(temp, rec.FullPath); }
            catch { TryDelete(temp); throw; }
            return TryDelete(target);
        }

        // Kopiert nach path + PartSuffix, liest die Kopie zur Prüfung erneut und benennt sie erst dann um.
        void CopyVerified(FileStream src, string path, DateTime created, DateTime written, CancellationToken ct)
        {
            string part = path + PartSuffix;
            bool done = false;
            try
            {
                byte[] hash;
                using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 4096))
                {
                    hash = Pump(src, dst, "Kopiere", ct);
                    dst.Flush(true);
                }
                using (var check = OpenRead(part))
                    if (check.Length != src.Length || !Hash(check, "Prüfe", ct).SequenceEqual(hash))
                        throw new IOException("Kopie stimmt nicht mit dem Original überein.");
                try
                {
                    File.SetCreationTimeUtc(part, created);
                    File.SetLastWriteTimeUtc(part, written);
                }
                catch (IOException) { } // manche Freigaben erlauben das nicht
                catch (UnauthorizedAccessException) { }
                File.Move(part, path);
                done = true;
            }
            finally { if (!done) TryDelete(part); }
        }

        byte[] Hash(FileStream src, string phase, CancellationToken ct) { return Pump(src, null, phase, ct); }

        byte[] Pump(FileStream src, Stream dst, string phase, CancellationToken ct)
        {
            src.Position = 0;
            long total = src.Length, done = 0;
            byte[] buffer = new byte[BufferSize];
            using (var sha = new SHA256Cng())
            {
                int n;
                while ((n = src.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    if (dst != null) dst.Write(buffer, 0, n);
                    sha.TransformBlock(buffer, 0, n, null, 0);
                    done += n;
                    var handler = Progress;
                    if (handler != null) handler(phase, done, total);
                }
                sha.TransformFinalBlock(buffer, 0, 0);
                return sha.Hash;
            }
        }

        static bool LinkDelivers(string link, long length)
        {
            try { using (var viaLink = OpenRead(link)) return viaLink.Length == length; }
            catch (IOException) { return false; }
        }

        static FileStream OpenRead(string path)
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.SequentialScan);
        }

        // Wer die Datei auch nur zum Lesen offen hat (Aufnahme, Wiedergabe), verhindert den exklusiven Zugriff.
        static void EnsureIdle(string path)
        {
            try { using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None)) { } }
            catch (IOException ex)
            {
                int code = ex.HResult & 0xFFFF;
                if (code == 32 || code == 33) throw new FileBusyException(path);
                throw;
            }
        }

        static bool TryDelete(string path)
        {
            try { File.Delete(path); return true; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}
