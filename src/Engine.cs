using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace MedalMover
{
    public class OffloadResult
    {
        public int Moved;
        public string Warning;
    }

    /// <summary>Überwacht die Belegung und arbeitet alle Aufträge nacheinander auf einem Hintergrund-Thread ab.</summary>
    public class Engine
    {
        static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(60);
        static readonly TimeSpan MinAge = TimeSpan.FromMinutes(10);

        readonly object _lock = new object();
        readonly string _dataDir;
        readonly Queue<Action<CancellationToken>> _jobs = new Queue<Action<CancellationToken>>();
        readonly AutoResetEvent _wake = new AutoResetEvent(false);
        readonly List<string> _log = new List<string>();
        volatile Config _config;
        CancellationTokenSource _cts = new CancellationTokenSource();
        Thread _thread;
        volatile bool _stopping;
        DateTime _pausedUntil = DateTime.MinValue;
        string _lastWarning;
        volatile string _current = "";
        // Aufnahmen, die an allen Zielen scheiterten. Sie kommen bis zum Neustart zuletzt dran.
        readonly HashSet<string> _failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public readonly Mover Mover = new Mover();
        public Func<double> UsedPercent;
        public Func<Dictionary<string, RecordingKind>> Kinds = MedalLibrary.ReadKinds;

        // Zustand für die Oberfläche, die ihn regelmäßig abfragt.
        public volatile bool Busy;
        public volatile string Activity = "";
        public volatile string Warning;
        public volatile int PercentDone;
        public volatile bool LinksAllowed = true;
        public volatile List<Recording> Recordings = new List<Recording>();
        public volatile int LogVersion;
        public event Action<string> Warned;

        public Engine(Config config, string dataDir)
        {
            _config = config;
            _dataDir = dataDir;
            UsedPercent = () =>
            {
                long free, total;
                if (!Native.GetSpace(_config.MedalRoot, out free, out total)) throw new IOException("Medal-Ordner ist nicht erreichbar.");
                return 100.0 * (total - free) / total;
            };
            Mover.Progress += (phase, done, total) =>
            {
                PercentDone = total == 0 ? 100 : (int)(100 * done / total);
                Activity = phase + " " + _current;
            };
        }

        public Config Config { get { return _config; } }
        public DateTime PausedUntil { get { lock (_lock) return _pausedUntil; } }

        public void Update(Action<Config> change)
        {
            lock (_lock)
            {
                var c = _config.Clone();
                change(c);
                if (_dataDir != null) c.Save(Path.Combine(_dataDir, "config.xml"));
                _config = c;
            }
            _wake.Set();
        }

        public void Start()
        {
            _thread = new Thread(Loop) { IsBackground = true, Name = "Medal Mover", Priority = ThreadPriority.BelowNormal };
            _thread.Start();
        }

        public void Stop()
        {
            _stopping = true;
            lock (_lock) { _jobs.Clear(); _cts.Cancel(); }
            _wake.Set();
            if (_thread != null) _thread.Join(10000);
        }

        /// <summary>Bricht den laufenden Auftrag ab und lässt die Automatik eine Stunde ruhen.</summary>
        public void Cancel()
        {
            lock (_lock)
            {
                _jobs.Clear();
                _cts.Cancel();
                _pausedUntil = DateTime.UtcNow.AddHours(1);
            }
            Log("Abgebrochen. Die Automatik pausiert eine Stunde.");
        }

        public void Resume()
        {
            lock (_lock) _pausedUntil = DateTime.MinValue;
            _wake.Set();
        }

        public void OffloadNow() { Enqueue(ct => Report(RunOffload(ct), true)); }
        public void Refresh() { Enqueue(ct => { }); }

        public void OffloadSelected(List<Recording> recs)
        {
            Update(c => c.KeepLocal.RemoveAll(k => recs.Any(r => string.Equals(r.RelativePath, k, StringComparison.OrdinalIgnoreCase))));
            Enqueue(ct =>
            {
                RequireLinks();
                foreach (var rec in recs.Where(r => !r.IsOffloaded)) Each(rec, () =>
                {
                    var choice = Mover.PickTarget(_config.Targets, rec.Size);
                    if (choice.Path == null) throw new IOException(NoTarget(choice));
                    OffloadOne(rec, choice.Path, ct);
                });
            });
        }

        public void RestoreSelected(List<Recording> recs)
        {
            Enqueue(ct =>
            {
                foreach (var rec in recs.Where(r => r.IsOffloaded)) Each(rec, () =>
                {
                    _current = Path.GetFileName(rec.FullPath);
                    // Vorher merken, damit die Automatik die Datei nicht gleich wieder mitnimmt.
                    Update(c => { if (!c.IsKept(rec.RelativePath)) c.KeepLocal.Add(rec.RelativePath); });
                    bool removed = Mover.Restore(rec, ct);
                    Log("Zurückgeholt: " + rec.RelativePath + (removed ? "" : " (Kopie am Ziel ließ sich nicht löschen)"));
                });
            });
        }

        void Each(Recording rec, Action action)
        {
            try { action(); }
            catch (IOException ex) { Warn(Path.GetFileName(rec.FullPath) + ": " + ex.Message, true); }
            catch (UnauthorizedAccessException ex) { Warn(Path.GetFileName(rec.FullPath) + ": " + ex.Message, true); }
        }

        void Enqueue(Action<CancellationToken> job)
        {
            lock (_lock) _jobs.Enqueue(job);
            _wake.Set();
        }

        public static IEnumerable<Recording> Candidates(IEnumerable<Recording> all, Config config, DateTime nowUtc)
        {
            return all.Where(r => !r.IsOffloaded
                    && (!config.SessionsOnly || r.Kind == RecordingKind.Session)
                    && !config.IsKept(r.RelativePath)
                    && nowUtc - r.DateUtc > MinAge)
                .OrderBy(r => r.DateUtc);
        }

        /// <summary>Lagert die ältesten Aufnahmen aus, bis die Untergrenze erreicht ist.</summary>
        public OffloadResult RunOffload(CancellationToken ct, bool automatic = false)
        {
            var result = new OffloadResult();
            var config = _config;
            if (UsedPercent() <= config.LowerPercent) return result;
            if (config.Targets.Count == 0) { result.Warning = "Es ist noch kein Ziel eingetragen."; return result; }
            RequireLinks();
            var kinds = Kinds();
            if (kinds == null && config.SessionsOnly)
            {
                result.Warning = "Die Medal-Datenbank ist nicht lesbar, ganze Sessions lassen sich nicht erkennen.";
                return result;
            }
            foreach (string target in config.Targets.Where(Directory.Exists)) CleanUp(target, Mover.PartSuffix);
            string problem = null;
            int failures = 0;
            var badTargets = new HashSet<string>();
            var queue = Candidates(MedalLibrary.Scan(config.MedalRoot, kinds), config, DateTime.UtcNow)
                .OrderBy(r => _failed.Contains(r.FullPath)).ToList();
            foreach (var rec in queue)
            {
                ct.ThrowIfCancellationRequested();
                config = _config; // Änderungen gelten ab der nächsten Aufnahme, ein Lauf kann Stunden dauern
                if (automatic && !config.Enabled) return result;
                if (!Candidates(new[] { rec }, config, DateTime.UtcNow).Any()) continue;

                var tried = new List<string>();
                bool moved = false, skip = false;
                string error = null;
                while (!moved && !skip)
                {
                    var choice = Mover.PickTarget(config.Targets.Where(t => !badTargets.Contains(t) && !tried.Contains(t)), rec.Size);
                    if (choice.Path == null)
                    {
                        if (tried.Count == 0) problem = NoTarget(choice);
                        break;
                    }
                    try
                    {
                        OffloadOne(rec, choice.Path, ct);
                        moved = true;
                    }
                    catch (FileBusyException ex) { Log("Übersprungen. " + ex.Message); skip = true; }
                    catch (Exception ex)
                    {
                        if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
                        if (!File.Exists(rec.FullPath)) { skip = true; break; } // inzwischen in Medal gelöscht
                        tried.Add(choice.Path);
                        error = Path.GetFileName(rec.FullPath) + ": " + ex.Message;
                        Log("Fehler bei " + choice.Path + ". " + error);
                    }
                }
                if (moved)
                {
                    result.Moved++;
                    failures = 0;
                    _failed.Remove(rec.FullPath);
                    // Dieselbe Aufnahme ging woanders, also liegt es am Ziel.
                    badTargets.UnionWith(tried);
                    if (UsedPercent() <= config.LowerPercent) return result;
                }
                else if (error != null && !skip)
                {
                    problem = error;
                    _failed.Add(rec.FullPath);
                    if (++failures == 2) break;
                }
            }
            result.Warning = problem ?? string.Format("Es gibt nichts mehr zu verschieben, das Laufwerk ist aber noch zu {0:0} % voll.", UsedPercent());
            return result;
        }

        void OffloadOne(Recording rec, string target, CancellationToken ct)
        {
            _current = Path.GetFileName(rec.FullPath);
            string dest = Mover.Offload(rec, target, ct);
            Log("Ausgelagert: " + rec.RelativePath + " nach " + dest);
        }

        static string NoTarget(TargetChoice choice)
        {
            return choice.AnyReachable ? "Alle erreichbaren Ziele sind voll." : "Kein Ziel ist erreichbar.";
        }

        void RequireLinks()
        {
            LinksAllowed = Native.CanCreateLinks(_config.MedalRoot);
            if (!LinksAllowed) throw new IOException("Windows erlaubt noch keine Links. Bitte im Fenster einschalten.");
        }

        void Loop()
        {
            bool first = true;
            while (!_stopping)
            {
                Action<CancellationToken> job = null;
                CancellationToken ct;
                lock (_lock)
                {
                    if (_jobs.Count > 0) job = _jobs.Dequeue();
                    if (_cts.IsCancellationRequested && !_stopping) _cts = new CancellationTokenSource();
                    ct = _cts.Token;
                }
                try
                {
                    if (first) { first = false; CleanUp(_config.MedalRoot, Mover.LinkSuffix, Mover.PartSuffix, Mover.BackSuffix); Rescan(); }
                    if (job != null) { Busy = true; Activity = "Bereite vor"; job(ct); Rescan(); }
                    else AutoCheck(ct);
                }
                catch (OperationCanceledException) { TryRescan(); }
                catch (Exception ex) { Warn(ex.Message, job != null); Postpone(); TryRescan(); }
                finally { Busy = false; Activity = ""; PercentDone = 0; _current = ""; }
                bool more;
                lock (_lock) more = _jobs.Count > 0;
                if (!more && !_stopping) _wake.WaitOne(CheckEvery);
            }
        }

        void AutoCheck(CancellationToken ct)
        {
            var c = _config;
            if (!c.Enabled || c.MedalRoot == "" || DateTime.UtcNow < PausedUntil) return;
            double used = UsedPercent();
            if (used < c.UpperPercent) { Warning = null; _lastWarning = null; return; }
            Busy = true;
            Activity = "Bereite vor";
            var result = RunOffload(ct, true);
            Report(result, false);
            if (result.Warning != null) Postpone();
            if (result.Moved > 0) Rescan();
        }

        void Postpone()
        {
            lock (_lock)
            {
                var later = DateTime.UtcNow.AddMinutes(10);
                if (later > _pausedUntil) _pausedUntil = later;
            }
        }

        void Report(OffloadResult r, bool manual)
        {
            if (r.Moved > 0) Log(r.Moved + (r.Moved == 1 ? " Aufnahme" : " Aufnahmen") + " ausgelagert.");
            if (r.Warning != null) Warn(r.Warning, manual);
            else
            {
                Warning = null;
                _lastWarning = null;
                if (manual && r.Moved == 0) Log("Nichts zu tun, die Untergrenze ist schon erreicht.");
            }
        }

        // Dieselbe Warnung meldet die Automatik nur einmal, sonst käme sie alle zehn Minuten.
        void Warn(string text, bool always)
        {
            Warning = text;
            if (!always && text == _lastWarning) return;
            _lastWarning = text;
            Log("Achtung: " + text);
            var handler = Warned;
            if (handler != null) handler(text);
        }

        void Rescan()
        {
            var c = _config;
            if (c.MedalRoot == "" || !Directory.Exists(c.MedalRoot)) { Recordings = new List<Recording>(); return; }
            LinksAllowed = Native.CanCreateLinks(c.MedalRoot);
            Recordings = MedalLibrary.Scan(c.MedalRoot, Kinds());
        }

        void TryRescan()
        {
            // Ein Fehler hier darf den Überwachungs-Thread nicht beenden.
            try { Rescan(); } catch (Exception ex) { Log("Einlesen fehlgeschlagen. " + ex.Message); }
        }

        // Reste eines Absturzes. Die Endungen vergibt nur dieses Programm.
        // Kopiert gerade ein anderer PC auf dasselbe Ziel, ist dessen Datei gesperrt und bleibt liegen.
        static void CleanUp(string root, params string[] suffixes)
        {
            if (root == "") return;
            foreach (string dir in new[] { "Clips", "Edits" }.Select(n => Path.Combine(root, n)).Where(Directory.Exists))
                foreach (string suffix in suffixes)
                    try
                    {
                        foreach (string f in Directory.GetFiles(dir, "*" + suffix, SearchOption.AllDirectories))
                            try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
        }

        public string[] LogLines { get { lock (_log) return _log.ToArray(); } }

        public void Log(string text)
        {
            string line = DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss") + "  " + text;
            lock (_log)
            {
                _log.Add(line);
                if (_log.Count > 500) _log.RemoveAt(0);
                LogVersion++;
                if (_dataDir == null) return;
                try
                {
                    Directory.CreateDirectory(_dataDir);
                    string file = Path.Combine(_dataDir, "protokoll.txt");
                    if (File.Exists(file) && new FileInfo(file).Length > 2000000) Native.ReplaceFile(file, file + ".alt");
                    File.AppendAllText(file, line + "\r\n", Encoding.UTF8);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
