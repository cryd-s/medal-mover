using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace MedalMover.Tests
{
    static class Program
    {
        static string _base;
        static int _failed, _passed;

        static void Check(bool ok, string what)
        {
            if (!ok) throw new Exception("erwartet: " + what);
        }

        static void Run(string name, Action<string> test)
        {
            string dir = Path.Combine(_base, Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            try { test(dir); _passed++; Console.WriteLine("PASS " + name); }
            catch (Exception ex) { _failed++; Console.WriteLine("FAIL " + name + "\n     " + ex); }
        }

        static string MakeFile(string path, int size, int seed, DateTime? written = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            byte[] data = new byte[size];
            new Random(seed).NextBytes(data);
            File.WriteAllBytes(path, data);
            File.SetLastWriteTimeUtc(path, written ?? DateTime.UtcNow.AddDays(-1));
            return path;
        }

        static Recording Rec(string root, string path, RecordingKind kind = RecordingKind.Session)
        {
            return MedalLibrary.Describe(root, path, kind);
        }

        static byte[] Meta(string key, byte tag, string value)
        {
            return Encoding.ASCII.GetBytes("\x01title" + key).Concat(new[] { tag })
                .Concat(Encoding.ASCII.GetBytes(value + "rest")).ToArray();
        }

        static void Junction(string link, string target)
        {
            using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"") { UseShellExecute = false, RedirectStandardOutput = true }))
                p.WaitForExit();
            Check(Directory.Exists(link), "Junction angelegt");
        }

        static Engine TwoTargets(string d, int files)
        {
            for (int i = 0; i < files; i++) MakeFile(d + @"\m\Clips\" + i + ".mp4", 1000, i, DateTime.UtcNow.AddDays(-10 + i));
            Directory.CreateDirectory(d + @"\t1");
            Directory.CreateDirectory(d + @"\t2");
            var engine = new Engine(new Config { MedalRoot = d + @"\m", SessionsOnly = false, Enabled = true, Targets = { d + @"\t1", d + @"\t2" } }, null);
            engine.UsedPercent = () => 95;
            engine.Kinds = () => null;
            return engine;
        }

        static string[] Litter(string dir)
        {
            return Directory.GetFiles(dir, "*.medalmover-*", SearchOption.AllDirectories);
        }

        static int Main()
        {
            _base = Path.Combine(Path.GetTempPath(), "MedalMoverTests");
            if (Directory.Exists(_base)) Directory.Delete(_base, true);
            Directory.CreateDirectory(_base);

            Run("Classify erkennt Session, Clip und Unbekannt", d =>
            {
                Check(MedalLibrary.Classify(Meta("clipType", 0x77, "session"), "a.mp4") == RecordingKind.Session, "Session");
                Check(MedalLibrary.Classify(Meta("clipType", 0x47, "clip"), "a.mp4") == RecordingKind.Clip, "Clip");
                Check(MedalLibrary.Classify(Meta("clipType", 0x77, "session"), "a-trim-1.mp4") == RecordingKind.Clip, "Schnitt ist Clip");
                Check(MedalLibrary.Classify(Meta("anderes", 0x77, "session"), "a.mp4") == RecordingKind.Unknown, "Unbekannt");
                Check(MedalLibrary.Classify(null, "a.mp4") == RecordingKind.Unknown, "Unbekannt ohne Daten");
                Check(MedalLibrary.Classify(Meta("clipType", 0x7A, "session"), "a.mp4") == RecordingKind.Session, "Session, andere Textart");
            });

            Run("AutoDeleteLimit erkennt Medals eigenes Loeschen", d =>
            {
                byte[] on = { 1 }, off = { 2 }, gb800 = { 0x33, 0x38, 0x30, 0x30 }, none = { 0 };
                var s = new Dictionary<string, byte[]>();
                Check(MedalLibrary.AutoDeleteLimit(s) == null, "ohne Eintraege aus");
                s["StorageLimitGB"] = gb800;
                Check(MedalLibrary.AutoDeleteLimit(s) == null, "nur Limit loescht nicht");
                s["AutoRunFreeUpSpaceWhenOverStorageLimit"] = on;
                Check(MedalLibrary.AutoDeleteLimit(s) == "800", "an bei 800");
                s["AutoRunFreeUpSpaceWhenOverStorageLimit"] = off;
                Check(MedalLibrary.AutoDeleteLimit(s) == null, "aus");
                s["AutoCleanupLimitGB"] = none;
                Check(MedalLibrary.AutoDeleteLimit(s) == null, "neues Limit leer");
                s["AutoCleanupLimitGB"] = gb800;
                Check(MedalLibrary.AutoDeleteLimit(s) == "800", "neues Limit");
            });

            Run("Scan findet Videos und laesst Hilfsordner aus", d =>
            {
                MakeFile(d + @"\Clips\Spiel\a.mp4", 10, 1);
                MakeFile(d + @"\Edits\b.mp4", 10, 1);
                MakeFile(d + @"\Clips\Spiel\bild.jpg", 10, 1);
                MakeFile(d + @"\Temp\c.mp4", 10, 1);
                MakeFile(d + @"\Video-Editor\x\d.mp4", 10, 1);
                var kinds = new Dictionary<string, RecordingKind>(StringComparer.OrdinalIgnoreCase);
                kinds[d + @"\clips\spiel\A.mp4"] = RecordingKind.Session;
                var found = MedalLibrary.Scan(d + @"\", kinds).OrderBy(r => r.RelativePath).ToList();
                Check(found.Count == 2, "2 Treffer, waren " + found.Count);
                Check(found[0].RelativePath == @"Clips\Spiel\a.mp4" && found[0].Kind == RecordingKind.Session, "Session a.mp4");
                Check(found[1].RelativePath == @"Edits\b.mp4" && found[1].Kind == RecordingKind.Unknown, "b.mp4");
            });

            Run("Offload hinterlaesst funktionierenden Link", d =>
            {
                DateTime when = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
                string src = MakeFile(d + @"\m\Clips\S\a.mp4", 3000000, 7, when);
                byte[] before = File.ReadAllBytes(src);
                Directory.CreateDirectory(d + @"\t");
                string dest = new Mover().Offload(Rec(d + @"\m", src), d + @"\t", CancellationToken.None);
                Check(dest == d + @"\t\Clips\S\a.mp4", "Zielpfad, war " + dest);
                Check(Native.ReadLink(src) == dest, "Link zeigt auf Ziel, war " + Native.ReadLink(src));
                Check(File.ReadAllBytes(src).SequenceEqual(before), "Inhalt ueber Link");
                Check(File.GetLastWriteTimeUtc(dest) == when, "Datum bleibt");
                Check(Litter(d).Length == 0, "keine Reste");
                var rec = MedalLibrary.Scan(d + @"\m", null).Single();
                Check(rec.IsOffloaded && rec.Size == 3000000, "Scan erkennt Auslagerung");
            });

            Run("Leere Datei und Umlaute im Namen", d =>
            {
                string src = MakeFile(d + @"\m\Clips\Spiel ü™\ä ö.mp4", 0, 1);
                Directory.CreateDirectory(d + @"\t");
                new Mover().Offload(Rec(d + @"\m", src), d + @"\t", CancellationToken.None);
                Check(Native.ReadLink(src) != null && File.ReadAllBytes(src).Length == 0, "Link auf leere Datei");
            });

            Run("Datei in Benutzung bleibt unangetastet", d =>
            {
                string src = MakeFile(d + @"\m\Clips\a.mp4", 1000, 7);
                Directory.CreateDirectory(d + @"\t");
                using (new FileStream(src, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
                {
                    try { new Mover().Offload(Rec(d + @"\m", src), d + @"\t", CancellationToken.None); Check(false, "FileBusyException"); }
                    catch (FileBusyException) { }
                }
                Check(Native.ReadLink(src) == null && new FileInfo(src).Length == 1000, "Original da");
                Check(Directory.GetFileSystemEntries(d + @"\t").Length == 0, "Ziel leer");
            });

            Run("Abbruch mitten im Kopieren raeumt auf", d =>
            {
                string src = MakeFile(d + @"\m\Clips\a.mp4", 12 * 1024 * 1024, 7);
                Directory.CreateDirectory(d + @"\t");
                var cts = new CancellationTokenSource();
                var mover = new Mover();
                mover.Progress += (phase, done, total) => { if (done > 0) cts.Cancel(); };
                try { mover.Offload(Rec(d + @"\m", src), d + @"\t", cts.Token); Check(false, "Abbruch"); }
                catch (OperationCanceledException) { }
                Check(Native.ReadLink(src) == null && new FileInfo(src).Length == 12 * 1024 * 1024, "Original da");
                Check(Directory.GetFiles(d + @"\t", "*", SearchOption.AllDirectories).Length == 0, "Ziel ohne Reste");
            });

            Run("Link scheitert: Original bleibt", d =>
            {
                string src = MakeFile(d + @"\m\Clips\a.mp4", 5000, 7);
                Directory.CreateDirectory(d + @"\t");
                var mover = new Mover();
                mover.CreateLink = (link, target) => { throw new IOException("kein Recht"); };
                try { mover.Offload(Rec(d + @"\m", src), d + @"\t", CancellationToken.None); Check(false, "Fehler"); }
                catch (IOException) { }
                Check(Native.ReadLink(src) == null && new FileInfo(src).Length == 5000, "Original da");
                Check(Directory.GetFiles(d + @"\t", "*", SearchOption.AllDirectories).Length == 0, "Kopie entfernt");
            });

            Run("Link zeigt ins Leere: Original bleibt", d =>
            {
                string src = MakeFile(d + @"\m\Clips\a.mp4", 5000, 7);
                Directory.CreateDirectory(d + @"\t");
                var mover = new Mover();
                mover.CreateLink = (link, target) => Native.CreateLink(link, target + ".falsch");
                try { mover.Offload(Rec(d + @"\m", src), d + @"\t", CancellationToken.None); Check(false, "Fehler"); }
                catch (IOException) { }
                Check(Native.ReadLink(src) == null && new FileInfo(src).Length == 5000, "Original da");
                Check(Litter(d).Length == 0, "keine Reste");
            });

            Run("Gleichnamige Datei am Ziel wird nie ueberschrieben", d =>
            {
                string src = MakeFile(d + @"\m\Clips\a.mp4", 5000, 7);
                string other = MakeFile(d + @"\t\Clips\a.mp4", 5000, 8);
                byte[] otherBytes = File.ReadAllBytes(other);
                string dest = new Mover().Offload(Rec(d + @"\m", src), d + @"\t", CancellationToken.None);
                Check(dest == d + @"\t\Clips\a (2).mp4", "neuer Name, war " + dest);
                Check(File.ReadAllBytes(other).SequenceEqual(otherBytes), "fremde Datei gleich");
            });

            Run("Identische Datei am Ziel wird weiterverwendet", d =>
            {
                string src = MakeFile(d + @"\m\Clips\a.mp4", 5000, 7);
                string same = MakeFile(d + @"\t\Clips\a.mp4", 5000, 7);
                string dest = new Mover().Offload(Rec(d + @"\m", src), d + @"\t", CancellationToken.None);
                Check(dest == same && Directory.GetFiles(d + @"\t\Clips").Length == 1, "keine zweite Kopie");
            });

            Run("Restore holt die Datei zurueck und leert das Ziel", d =>
            {
                string src = MakeFile(d + @"\m\Clips\a.mp4", 3000000, 7);
                byte[] before = File.ReadAllBytes(src);
                Directory.CreateDirectory(d + @"\t");
                string dest = new Mover().Offload(Rec(d + @"\m", src), d + @"\t", CancellationToken.None);
                new Mover().Restore(MedalLibrary.Scan(d + @"\m", null).Single(), CancellationToken.None);
                Check(Native.ReadLink(src) == null, "kein Link mehr");
                Check(File.ReadAllBytes(src).SequenceEqual(before), "Inhalt gleich");
                Check(!File.Exists(dest) && Litter(d).Length == 0, "Ziel leer, keine Reste");
            });

            Run("Restore bei fehlendem Ziel laesst den Link stehen", d =>
            {
                string src = MakeFile(d + @"\m\Clips\a.mp4", 1000, 7);
                Directory.CreateDirectory(d + @"\t");
                new Mover().Offload(Rec(d + @"\m", src), d + @"\t", CancellationToken.None);
                Directory.Move(d + @"\t", d + @"\weg");
                var rec = MedalLibrary.Scan(d + @"\m", null).Single();
                Check(rec.IsOffloaded && rec.Size == -1, "Groesse unbekannt");
                try { new Mover().Restore(rec, CancellationToken.None); Check(false, "Fehler"); }
                catch (IOException) { }
                Check(Native.ReadLink(src) == d + @"\t\Clips\a.mp4", "Link noch da");
            });

            Run("PickTarget ueberspringt fehlende und volle Ziele", d =>
            {
                Directory.CreateDirectory(d + @"\t2");
                var mover = new Mover();
                mover.FreeBytes = p => p.EndsWith("t2") ? Mover.Reserve + 100 : 0L;
                Directory.CreateDirectory(d + @"\voll");
                var targets = new[] { d + @"\fehlt", d + @"\voll", d + @"\t2" };
                Check(mover.PickTarget(targets, 100).Path == d + @"\t2", "t2");
                Check(mover.PickTarget(targets, 101).Path == null, "nichts passt");
                Check(mover.PickTarget(targets, 101).AnyReachable, "aber erreichbar");
                Check(!mover.PickTarget(new[] { d + @"\fehlt" }, 1).AnyReachable, "nicht erreichbar");
            });

            Run("Ziel: ganzes Laufwerk bekommt einen eigenen Ordner", d =>
            {
                string letter = "QRSTUVWXYZ".Select(l => l + ":").First(l => !Directory.Exists(l + "\\"));
                System.Diagnostics.Process.Start("subst", letter + " \"" + d + "\"").WaitForExit();
                try
                {
                    string full;
                    string problem = Targets.Prepare(letter + "\\", new Config(), out full);
                    Check(problem == null && full == letter + @"\Medal" && Directory.Exists(d + @"\Medal"), "Ordner Medal, war " + problem + " / " + full);
                    var config = new Config { Targets = { full } };
                    Check(Targets.Prepare(letter, config, out full) == "Dieses Ziel ist schon eingetragen.", "auch ohne Schraegstrich erkannt");
                    // Eine andere Platte mit demselben Buchstaben hat den Ordner nicht und gilt deshalb als nicht erreichbar.
                    Directory.Delete(d + @"\Medal");
                    Check(!new Mover().PickTarget(config.Targets, 1).AnyReachable, "fremde Platte abgelehnt");
                }
                finally { System.Diagnostics.Process.Start("subst", letter + " /D").WaitForExit(); }
            });

            Run("Ziel: FAT32 wird abgelehnt, exFAT und Unbekanntes nicht", d =>
            {
                string full;
                try
                {
                    Targets.FileSystem = p => "FAT32";
                    Check((Targets.Prepare(d, new Config(), out full) ?? "").Contains("FAT32"), "Hinweis auf FAT32");
                    Targets.FileSystem = p => "exFAT";
                    Check(Targets.Prepare(d, new Config(), out full) == null, "exFAT geht");
                    Targets.FileSystem = p => "";
                    Check(Targets.Prepare(d, new Config(), out full) == null, "unbekannt geht");
                }
                finally { Targets.FileSystem = Native.FileSystem; }
                Check(Native.FileSystem(d) == "NTFS", "echtes Dateisystem, war " + Native.FileSystem(d));
            });

            Run("Ziel: Medal-Laufwerk, fehlender Ordner und halber Pfad werden abgelehnt", d =>
            {
                string full;
                Check(Targets.Prepare(d, new Config { MedalRoot = d }, out full).Contains("demselben Laufwerk"), "gleiches Laufwerk");
                Check(Targets.Prepare(d + @"\fehlt", new Config(), out full).Contains("nicht erreichbar"), "fehlt");
                Check(Targets.Prepare("Medal", new Config(), out full).Contains("vollständigen Pfad"), "halber Pfad");
            });

            Run("ToUnc laesst lokale Pfade und UNC gleich", d =>
            {
                Check(Native.ToUnc(d) == d, "lokal");
                Check(Native.ToUnc(@"\\s\f\x") == @"\\s\f\x", "UNC");
            });

            Run("Candidates: aelteste zuerst, nach Auswahl gefiltert", d =>
            {
                string m = d + @"\m";
                var now = DateTime.UtcNow;
                var all = new List<Recording> {
                    Rec(m, MakeFile(m + @"\Clips\neu.mp4", 10, 1, now.AddDays(-1))),
                    Rec(m, MakeFile(m + @"\Clips\alt.mp4", 10, 1, now.AddDays(-5))),
                    Rec(m, MakeFile(m + @"\Clips\clip.mp4", 10, 1, now.AddDays(-9)), RecordingKind.Clip),
                    Rec(m, MakeFile(m + @"\Clips\unbekannt.mp4", 10, 1, now.AddDays(-8)), RecordingKind.Unknown),
                    Rec(m, MakeFile(m + @"\Clips\behalten.mp4", 10, 1, now.AddDays(-7))),
                    Rec(m, MakeFile(m + @"\Clips\frisch.mp4", 10, 1, now)) };
                var cfg = new Config { SessionsOnly = true };
                cfg.KeepLocal.Add(@"clips\BEHALTEN.mp4");
                Func<string> names = () => string.Join(",", Engine.Candidates(all, cfg, now).Select(r => Path.GetFileNameWithoutExtension(r.FullPath)));
                Check(names() == "alt,neu", "nur Sessions, war " + names());
                cfg.SessionsOnly = false;
                Check(names() == "clip,unbekannt,alt,neu", "alle, war " + names());
            });

            Run("RunOffload stoppt an der Untergrenze", d =>
            {
                string m = d + @"\m";
                for (int i = 0; i < 5; i++) MakeFile(m + @"\Clips\" + i + ".mp4", 1000, i, DateTime.UtcNow.AddDays(-10 + i));
                Directory.CreateDirectory(d + @"\t");
                var engine = new Engine(new Config { MedalRoot = m, SessionsOnly = false, LowerPercent = 70, Targets = { d + @"\t" } }, null);
                engine.UsedPercent = () => 90 - 10 * Directory.GetFiles(d + @"\t", "*", SearchOption.AllDirectories).Length;
                engine.Kinds = () => null;
                var result = engine.RunOffload(CancellationToken.None);
                Check(result.Moved == 2 && result.Warning == null, "2 verschoben, waren " + result.Moved + " " + result.Warning);
                Check(Native.ReadLink(m + @"\Clips\0.mp4") != null && Native.ReadLink(m + @"\Clips\2.mp4") == null, "die aeltesten");
            });

            Run("RunOffload warnt, wenn alle Ziele voll sind", d =>
            {
                string m = d + @"\m";
                MakeFile(m + @"\Clips\a.mp4", 1000, 1);
                Directory.CreateDirectory(d + @"\t");
                var engine = new Engine(new Config { MedalRoot = m, SessionsOnly = false, Targets = { d + @"\t" } }, null);
                engine.UsedPercent = () => 95;
                engine.Kinds = () => null;
                engine.Mover.FreeBytes = p => 0L;
                var result = engine.RunOffload(CancellationToken.None);
                Check(result.Moved == 0 && result.Warning != null && result.Warning.Contains("voll"), "Warnung, war " + result.Warning);
                Check(Native.ReadLink(m + @"\Clips\a.mp4") == null, "Original da");
            });

            Run("Ziel ist ein anderer Weg zum Medal-Ordner: Original bleibt", d =>
            {
                string src = MakeFile(d + @"\m\Clips\a.mp4", 5000, 7);
                Junction(d + @"\alias", d + @"\m");
                try { new Mover().Offload(Rec(d + @"\m", src), d + @"\alias", CancellationToken.None); Check(false, "Fehler"); }
                catch (IOException) { }
                Check(Native.ReadLink(src) == null && File.ReadAllBytes(src).Length == 5000, "Original lesbar");
                Check(Litter(d + @"\m").Length == 0, "keine Reste");
                Directory.Delete(d + @"\alias");
            });

            Run("Scheitert das erste Ziel, kommt das zweite dran", d =>
            {
                var engine = TwoTargets(d, 3);
                engine.Mover.CreateLink = (link, target) =>
                {
                    if (target.StartsWith(d + @"\t1")) throw new IOException("Ziel 1 kaputt");
                    Native.CreateLink(link, target);
                };
                var result = engine.RunOffload(CancellationToken.None);
                Check(result.Moved == 3, "3 verschoben, waren " + result.Moved);
                Check(Native.ReadLink(d + @"\m\Clips\0.mp4").StartsWith(d + @"\t2"), "auf Ziel 2");
            });

            Run("Dauerhaft fehlerhafte Aufnahmen blockieren die anderen nicht", d =>
            {
                var engine = TwoTargets(d, 4);
                engine.Mover.CreateLink = (link, target) =>
                {
                    if (link.Contains("0.mp4") || link.Contains("1.mp4")) throw new IOException("defekt");
                    Native.CreateLink(link, target);
                };
                engine.RunOffload(CancellationToken.None);
                engine.RunOffload(CancellationToken.None);
                Check(Native.ReadLink(d + @"\m\Clips\2.mp4") != null && Native.ReadLink(d + @"\m\Clips\3.mp4") != null, "2 und 3 ausgelagert");
                Check(Native.ReadLink(d + @"\m\Clips\0.mp4") == null && new FileInfo(d + @"\m\Clips\0.mp4").Length == 1000, "0 unversehrt");
            });

            Run("Entferntes Ziel wird mitten im Lauf nicht mehr benutzt", d =>
            {
                var engine = TwoTargets(d, 3);
                engine.Mover.CreateLink = (link, target) => { Native.CreateLink(link, target); engine.Update(c => c.Targets.Remove(d + @"\t1")); };
                engine.RunOffload(CancellationToken.None);
                Check(Directory.GetFiles(d + @"\t1", "*", SearchOption.AllDirectories).Length == 1, "nur eine auf Ziel 1. Protokoll: " + string.Join(" | ", engine.LogLines));
                Check(Native.ReadLink(d + @"\m\Clips\2.mp4").StartsWith(d + @"\t2"), "danach Ziel 2");
            });

            Run("Automatik ausschalten beendet den laufenden Durchgang", d =>
            {
                var engine = TwoTargets(d, 3);
                engine.Mover.CreateLink = (link, target) => { Native.CreateLink(link, target); engine.Update(c => c.Enabled = false); };
                var result = engine.RunOffload(CancellationToken.None, true);
                Check(result.Moved == 1 && result.Warning == null, "nach einer Schluss, waren " + result.Moved);
            });

            Run("SameVolume erkennt Umwege", d =>
            {
                Directory.CreateDirectory(d + @"\m");
                Junction(d + @"\alias", d + @"\m");
                Check(Native.SameVolume(d + @"\alias", @"C:\"), "Junction auf C:");
                Check(!Native.SameVolume(@"\\192.0.2.1\x", @"C:\"), "fremder Server");
                Directory.Delete(d + @"\alias");
            });

            Run("Reste eines abgebrochenen Kopierens am Ziel werden entfernt", d =>
            {
                var engine = TwoTargets(d, 1);
                string rest = MakeFile(d + @"\t1\Clips\alt.mp4.medalmover-part", 10, 1);
                string other = MakeFile(d + @"\t1\Clips\fremd.mp4", 10, 1);
                engine.RunOffload(CancellationToken.None);
                Check(!File.Exists(rest) && File.Exists(other), "nur der Rest ist weg");
            });

            Run("Ungueltiger Pfad in der Datenbank stuerzt nicht ab", d =>
            {
                Check(MedalLibrary.Classify(null, "D:\\a|<b>\"\\x.mp4") == RecordingKind.Unknown, "Unbekannt");
            });

            Run("Kurzer Zugriff eines Virenscanners verwirft die Kopie nicht", d =>
            {
                string src = MakeFile(d + @"\m\Clips\a.mp4", 5000, 7);
                Directory.CreateDirectory(d + @"\t");
                var mover = new Mover();
                mover.CreateLink = (link, target) =>
                {
                    Native.CreateLink(link, target);
                    var scanner = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    ThreadPool.QueueUserWorkItem(o => { Thread.Sleep(1500); scanner.Dispose(); });
                };
                mover.Offload(Rec(d + @"\m", src), d + @"\t", CancellationToken.None);
                Check(Native.ReadLink(src) != null, "ausgelagert");
            });

            Run("Patiently wiederholt nur bei kurzer Sperre", d =>
            {
                int calls = 0;
                Native.Patiently(TimeSpan.FromSeconds(5), () => { if (++calls < 3) throw new IOException("gesperrt", unchecked((int)0x80070005)); });
                Check(calls == 3, "dritter Versuch klappt");
                calls = 0;
                try { Native.Patiently(TimeSpan.FromSeconds(5), () => { calls++; throw new IOException("voll", unchecked((int)0x80070070)); }); Check(false, "Fehler"); }
                catch (IOException) { }
                Check(calls == 1, "andere Fehler sofort");
            });

            Run("Config speichern und laden", d =>
            {
                string f = d + @"\config.xml";
                var c = new Config { MedalRoot = @"D:\Medal", UpperPercent = 90, LowerPercent = 60, SessionsOnly = false, Enabled = true, Targets = { @"\\s\f", @"E:\x" } };
                c.KeepLocal.Add("a");
                c.Save(f);
                var r = Config.Load(f);
                Check(r.UpperPercent == 90 && r.LowerPercent == 60 && !r.SessionsOnly && r.Enabled && r.Targets.SequenceEqual(c.Targets) && r.KeepLocal.Single() == "a", "gleich");
                File.WriteAllText(f, "kaputt");
                var def = Config.Load(f);
                Check(def.UpperPercent == 85 && def.LowerPercent == 70 && def.SessionsOnly && !def.Enabled, "Vorgaben bei kaputter Datei");
            });

            Console.WriteLine(_passed + " ok, " + _failed + " fehlgeschlagen");
            try { Directory.Delete(_base, true); } catch (IOException) { }
            return _failed == 0 ? 0 : 1;
        }
    }
}
