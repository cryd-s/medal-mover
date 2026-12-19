using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace MedalMover
{
    public class RecordingRow
    {
        public Recording Rec { get; set; }
        public string Name { get; set; }
        public string Kind { get; set; }
        public long Size { get; set; }
        public string SizeText { get; set; }
        public DateTime Date { get; set; }
        public string DateText { get; set; }
        public string Place { get; set; }
    }

    public class TargetRow
    {
        public string Path { get; set; }
        public string State { get; set; }
        public bool CanMoveUp { get; set; }
    }

    /// <summary>Verbindet das Fenster aus MainWindow.xaml mit der Engine.</summary>
    public class MainWindow
    {
        public readonly Window Window;
        readonly Engine _engine;
        readonly DispatcherTimer _poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        readonly DispatcherTimer _applyLimits = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        List<Recording> _shown;
        Config _shownConfig;
        int _shownLog = -1;
        DateTime _targetsRead = DateTime.MinValue;
        bool _readingTargets, _loading;

        /// <summary>Wird gerufen, wenn das Fenster in den Infobereich verschwinden soll.</summary>
        public event Action HiddenToTray;
        public bool ReallyClose;

        public MainWindow(Engine engine)
        {
            _engine = engine;
            using (var s = typeof(MainWindow).Assembly.GetManifestResourceStream("MainWindow.xaml"))
                Window = (Window)XamlReader.Load(s);
            using (var s = typeof(MainWindow).Assembly.GetManifestResourceStream("app.ico"))
            {
                var frames = BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames;
                Window.Icon = frames.First(f => f.PixelWidth == 32);
                Get<Image>("Logo").Source = frames.First(f => f.PixelWidth == 48);
            }
            Window.SourceInitialized += (o, e) => Native.BlackTitleBar(new WindowInteropHelper(Window).Handle);

            Window.Closing += (o, e) => { if (!ReallyClose) { e.Cancel = true; Hide(); } };
            Window.StateChanged += (o, e) => { if (Window.WindowState == WindowState.Minimized) Hide(); };

            Get<Button>("NowButton").Click += (o, e) => { _engine.Resume(); _engine.OffloadNow(); };
            Get<Button>("CancelButton").Click += (o, e) => _engine.Cancel();
            Get<Button>("LinkButton").Click += (o, e) => EnableLinks();
            Get<Button>("RefreshButton").Click += (o, e) => _engine.Refresh();
            Get<Button>("BrowseRoot").Click += (o, e) => ChooseRoot();
            Get<Button>("BrowseTarget").Click += (o, e) => { string p = PickFolder("Zielordner wählen"); if (p != null) AddTarget(p); };
            Get<Button>("AddTarget").Click += (o, e) => AddTarget(Get<TextBox>("TargetBox").Text);
            Get<ItemsControl>("TargetList").AddHandler(Button.ClickEvent, new RoutedEventHandler(TargetButton));
            Get<Button>("OffloadButton").Click += (o, e) => OffloadSelected();
            Get<Button>("RestoreButton").Click += (o, e) => RestoreSelected();
            Get<DataGrid>("Grid").SelectionChanged += (o, e) => ShowSelection();

            Toggle(Get<CheckBox>("EnabledBox"), on => { _engine.Update(c => c.Enabled = on); if (on) _engine.Resume(); });
            Toggle(Get<RadioButton>("SessionsRadio"), on => { if (on) _engine.Update(c => c.SessionsOnly = true); });
            Toggle(Get<RadioButton>("AllRadio"), on => { if (on) _engine.Update(c => c.SessionsOnly = false); });
            Toggle(Get<CheckBox>("AutostartBox"), on => Autostart.Set(on));
            Get<Slider>("UpperSlider").ValueChanged += (o, e) => LimitMoved(true);
            Get<Slider>("LowerSlider").ValueChanged += (o, e) => LimitMoved(false);
            // Erst übernehmen, wenn der Regler ruht, sonst startet das Verschieben mitten im Ziehen.
            _applyLimits.Tick += (o, e) => ApplyLimits();

            _loading = true;
            Get<CheckBox>("AutostartBox").IsChecked = Autostart.IsOn;
            _loading = false;
            Get<TextBlock>("TargetHint").Text = "Lokaler Ordner oder Netzwerkpfad wie \\\\server\\freigabe\\Medal. Ist das erste Ziel voll, geht es mit dem nächsten weiter. Am Ziel wird nichts gelöscht, 5 GB bleiben dort immer frei.";
            _poll.Tick += (o, e) => Refresh();
            _poll.Start();
            Refresh();
        }

        T Get<T>(string name) where T : class { return (T)Window.FindName(name); }

        void Toggle(System.Windows.Controls.Primitives.ToggleButton box, Action<bool> changed)
        {
            RoutedEventHandler h = (o, e) => { if (!_loading) Try(() => changed(box.IsChecked == true)); };
            box.Checked += h;
            box.Unchecked += h;
        }

        void Try(Action action)
        {
            try { action(); }
            catch (IOException ex) { Tell(ex.Message); }
            catch (UnauthorizedAccessException ex) { Tell(ex.Message); }
        }

        void Tell(string text) { MessageBox.Show(Window, text, "Medal Mover", MessageBoxButton.OK, MessageBoxImage.Warning); }

        void Hide()
        {
            Window.Hide();
            var h = HiddenToTray;
            if (h != null) h();
        }

        public void Show()
        {
            Window.Show();
            Window.WindowState = WindowState.Normal;
            Window.Activate();
            _engine.Refresh();
        }

        public static string FormatSize(long bytes)
        {
            if (bytes < 0) return "?";
            double mb = bytes / 1048576.0;
            return mb >= 1024 ? (mb / 1024).ToString("0.0") + " GB" : mb.ToString("0") + " MB";
        }

        // ---- Anzeige ----

        void Refresh()
        {
            if (!Window.IsVisible && _shownConfig != null) return;
            var c = _engine.Config;
            if (c != _shownConfig) ShowConfig(c);
            ShowDrive(c);
            ShowStatus(c);
            if (_engine.Recordings != _shown) ShowRecordings(c);
            if (_engine.LogVersion != _shownLog)
            {
                _shownLog = _engine.LogVersion;
                var box = Get<TextBox>("LogBox");
                box.Text = string.Join("\r\n", _engine.LogLines);
                box.ScrollToEnd();
            }
            if (DateTime.UtcNow - _targetsRead > TimeSpan.FromSeconds(30)) ReadTargets();
        }

        void ShowConfig(Config c)
        {
            _shownConfig = c;
            _shown = null; // "lokal behalten" kann sich geändert haben
            _loading = true;
            Get<CheckBox>("EnabledBox").IsChecked = c.Enabled;
            Get<RadioButton>("SessionsRadio").IsChecked = c.SessionsOnly;
            Get<RadioButton>("AllRadio").IsChecked = !c.SessionsOnly;
            if (!_applyLimits.IsEnabled)
            {
                Get<Slider>("UpperSlider").Value = c.UpperPercent;
                Get<Slider>("LowerSlider").Value = c.LowerPercent;
            }
            ShowLimits();
            Get<TextBlock>("RootText").Text = c.MedalRoot == "" ? "nicht gefunden, bitte auswählen" : c.MedalRoot;
            _loading = false;
            ReadTargets();
        }

        void ShowLimits()
        {
            Get<TextBlock>("UpperText").Text = (int)Get<Slider>("UpperSlider").Value + " %";
            Get<TextBlock>("LowerText").Text = (int)Get<Slider>("LowerSlider").Value + " %";
        }

        void LimitMoved(bool upper)
        {
            ShowLimits();
            if (_loading) return;
            Slider up = Get<Slider>("UpperSlider"), low = Get<Slider>("LowerSlider");
            if (low.Value >= up.Value)
            {
                if (upper) low.Value = up.Value - 1;
                else up.Value = low.Value + 1;
            }
            _applyLimits.Stop();
            _applyLimits.Start();
        }

        void ApplyLimits()
        {
            _applyLimits.Stop();
            int upper = (int)Get<Slider>("UpperSlider").Value, lower = (int)Get<Slider>("LowerSlider").Value;
            Try(() => _engine.Update(c => { c.UpperPercent = upper; c.LowerPercent = lower; }));
        }

        void ShowDrive(Config c)
        {
            long free, total;
            bool ok = Native.GetSpace(c.MedalRoot, out free, out total);
            double used = ok ? 100.0 * (total - free) / total : 0;
            Get<TextBlock>("PercentText").Text = ok ? Math.Round(used) + " %" : "–";
            Get<TextBlock>("DriveText").Text = ok ? "SPEICHER " + Path.GetPathRoot(c.MedalRoot).TrimEnd('\\') : "SPEICHER";
            Get<TextBlock>("FreeText").Text = ok ? FormatSize(free) + " von " + FormatSize(total) + " frei" : "Medal-Ordner ist nicht erreichbar";
            double width = Get<Grid>("Bar").ActualWidth;
            var fill = Get<Border>("BarFill");
            fill.Width = width * used / 100;
            fill.Background = (Brush)Window.FindResource(used >= c.UpperPercent ? "Danger" : used > c.LowerPercent ? "Warning" : "Brand");
            Get<Border>("UpperMark").Margin = new Thickness(width * Get<Slider>("UpperSlider").Value / 100, 0, 0, 0);
            Get<Border>("LowerMark").Margin = new Thickness(width * Get<Slider>("LowerSlider").Value / 100, 0, 0, 0);
        }

        void ShowStatus(Config c)
        {
            bool busy = _engine.Busy;
            string text;
            if (busy) text = _engine.Activity + (_engine.PercentDone > 0 ? "  " + _engine.PercentDone + " %" : "");
            else if (!c.Enabled) text = "Die Automatik ist aus.";
            else if (_engine.PausedUntil > DateTime.UtcNow) text = "Die Automatik pausiert bis " + _engine.PausedUntil.ToLocalTime().ToString("HH:mm") + " Uhr.";
            else text = "Die Automatik ist an und verschiebt ab " + c.UpperPercent + " %.";
            Get<TextBlock>("StatusText").Text = text;
            var bar = Get<ProgressBar>("Progress");
            bar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            bar.Value = _engine.PercentDone;
            Get<Button>("CancelButton").Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("NowButton").IsEnabled = !busy && c.MedalRoot != "";
            Get<Border>("LinkBanner").Visibility = _engine.LinksAllowed ? Visibility.Collapsed : Visibility.Visible;
            string warning = _engine.LinksAllowed ? _engine.Warning : null;
            Get<TextBlock>("WarnText").Text = warning ?? "";
            Get<Border>("WarnBanner").Visibility = warning == null ? Visibility.Collapsed : Visibility.Visible;
            string limit = MedalLibrary.AutoDeleteGB;
            Get<Border>("MedalBanner").Visibility = limit == null ? Visibility.Collapsed : Visibility.Visible;
            if (limit != null) Get<TextBlock>("MedalText").Text = "Medal löscht selbst alte Aufnahmen, sobald die Bibliothek größer als " + limit
                + " GB ist. Ausgelagerte zählt es dabei mit. Damit nichts aus Medal verschwindet, schalte dort in den Einstellungen unter „PC Storage“ das automatische Löschen aus.";
        }

        void ShowRecordings(Config c)
        {
            _shown = _engine.Recordings;
            var grid = Get<DataGrid>("Grid");
            var selected = new HashSet<string>(Selected().Select(r => r.FullPath));
            var sort = grid.Items.SortDescriptions.ToList();
            var directions = grid.Columns.Select(col => col.SortDirection).ToList();
            var rows = _shown.OrderByDescending(r => r.DateUtc).Select(r => new RecordingRow
            {
                Rec = r,
                Name = ShortName(r.FullPath),
                Kind = r.Kind == RecordingKind.Session ? "Session" : r.Kind == RecordingKind.Clip ? "Clip" : "Unbekannt",
                Size = r.Size,
                SizeText = FormatSize(r.Size),
                Date = r.DateUtc,
                DateText = r.DateUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm"),
                Place = r.IsOffloaded ? (r.Size < 0 ? "Ziel offline" : "ausgelagert")
                    : c.IsKept(r.RelativePath) ? "bleibt lokal" : "lokal"
            }).ToList();
            grid.ItemsSource = rows;
            foreach (var s in sort) grid.Items.SortDescriptions.Add(s);
            for (int i = 0; i < directions.Count; i++) grid.Columns[i].SortDirection = directions[i];
            foreach (var row in rows.Where(r => selected.Contains(r.Rec.FullPath))) grid.SelectedItems.Add(row);

            var local = _shown.Where(r => !r.IsOffloaded).ToList();
            Get<TextBlock>("SessionsSize").Text = FormatSize(local.Where(r => r.Kind == RecordingKind.Session).Sum(r => r.Size)) + " auf diesem Laufwerk";
            Get<TextBlock>("AllSize").Text = FormatSize(local.Sum(r => r.Size)) + " auf diesem Laufwerk";
            ShowSelection();
        }

        // Medal benennt Dateien "MedalTV" + Spiel + Zeitstempel, bei Schnitten folgt "-trim-" + Nummer.
        // Das Datum steht schon in einer eigenen Spalte, der volle Pfad erscheint beim Darüberfahren.
        static string ShortName(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            var m = Regex.Match(name, @"^MedalTV(.+?)\d{14,17}(-trim-\d+)?$");
            return !m.Success ? name : m.Groups[1].Value + (m.Groups[2].Success ? " (Schnitt)" : "");
        }

        List<Recording> Selected()
        {
            return Get<DataGrid>("Grid").SelectedItems.Cast<RecordingRow>().Select(r => r.Rec).ToList();
        }

        void ShowSelection()
        {
            var sel = Selected();
            Get<Button>("OffloadButton").IsEnabled = sel.Any(r => !r.IsOffloaded);
            Get<Button>("RestoreButton").IsEnabled = sel.Any(r => r.IsOffloaded);
            Get<TextBlock>("SelectionText").Text = sel.Count == 0
                ? (_shown == null ? 0 : _shown.Count) + " Aufnahmen"
                : sel.Count + " ausgewählt, " + FormatSize(sel.Sum(r => Math.Max(0, r.Size)));
        }

        // Nicht erreichbare Freigaben blockieren sekundenlang, deshalb nie im Fenster-Thread.
        async void ReadTargets()
        {
            if (_readingTargets) return;
            _readingTargets = true;
            var targets = _engine.Config.Targets;
            Func<int, string, TargetRow> row = (i, state) => new TargetRow { Path = targets[i], CanMoveUp = i > 0, State = state };
            var list = Get<ItemsControl>("TargetList");
            var old = (list.ItemsSource as List<TargetRow> ?? new List<TargetRow>()).GroupBy(r => r.Path).ToDictionary(g => g.Key, g => g.First().State);
            string state0;
            list.ItemsSource = targets.Select((t, i) => row(i, old.TryGetValue(t, out state0) ? state0 : "wird geprüft")).ToList();
            Get<TextBlock>("NoTargets").Visibility = targets.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            var states = await Task.Run(() => targets.Select(t =>
            {
                long free, total;
                return Directory.Exists(t) && Native.GetSpace(t, out free, out total) ? FormatSize(free) + " frei" : "nicht erreichbar";
            }).ToList());
            list.ItemsSource = targets.Select((t, i) => row(i, states[i])).ToList();
            _targetsRead = DateTime.UtcNow;
            _readingTargets = false;
            if (_engine.Config.Targets != targets && !_engine.Config.Targets.SequenceEqual(targets)) ReadTargets();
        }

        // ---- Aktionen ----

        string PickFolder(string title)
        {
            using (var d = new Forms.FolderBrowserDialog { Description = title, ShowNewFolderButton = true })
                return d.ShowDialog() == Forms.DialogResult.OK ? d.SelectedPath : null;
        }

        void ChooseRoot()
        {
            string p = PickFolder("Medal-Ordner wählen (enthält die Ordner Clips und Edits)");
            if (p == null) return;
            if (!Directory.Exists(Path.Combine(p, "Clips")))
            {
                Tell("In diesem Ordner gibt es keinen Unterordner „Clips“. Bitte den Ordner wählen, den Medal in seinen Einstellungen nennt.");
                return;
            }
            string clash = _engine.Config.Targets.FirstOrDefault(t => Native.SameVolume(t, p));
            if (clash != null) { Tell("Das Ziel " + clash + " liegt auf demselben Laufwerk. Bitte zuerst entfernen."); return; }
            Try(() => _engine.Update(c => c.MedalRoot = p.TrimEnd('\\')));
            _engine.Refresh();
        }

        async void AddTarget(string input)
        {
            string path = input.Trim().Trim('"');
            if (path == "") return;
            var button = Get<Button>("AddTarget");
            button.IsEnabled = false;
            var config = _engine.Config;
            string full = null;
            string problem = await Task.Run(() =>
            {
                try
                {
                    if (!Path.IsPathRooted(path) || path.Length < 3 || (path[1] != ':' && !path.StartsWith(@"\\")))
                        return "Bitte einen vollständigen Pfad angeben, zum Beispiel E:\\Medal oder \\\\server\\freigabe\\Medal.";
                    full = Native.ToUnc(Path.GetFullPath(path));
                    if (full.Length > 3) full = full.TrimEnd('\\');
                    if (config.MedalRoot != "" && Native.SameVolume(full, config.MedalRoot)) return "Dieses Ziel liegt auf demselben Laufwerk wie Medal, dadurch würde kein Platz frei.";
                    if (config.Targets.Contains(full, StringComparer.OrdinalIgnoreCase)) return "Dieses Ziel ist schon eingetragen.";
                    if (!Directory.Exists(full)) return "Der Ordner " + full + " ist nicht erreichbar. Bitte prüfen, ob er existiert und das Netzlaufwerk eingeschaltet ist.";
                    string probe = Path.Combine(full, Guid.NewGuid().ToString("N") + Mover.PartSuffix);
                    File.WriteAllText(probe, "");
                    File.Delete(probe);
                    return null;
                }
                catch (UnauthorizedAccessException) { return "In diesen Ordner darf nicht geschrieben werden."; }
                catch (Exception ex)
                {
                    if (ex is IOException || ex is ArgumentException || ex is NotSupportedException) return ex.Message;
                    throw;
                }
            });
            button.IsEnabled = true;
            if (problem != null) { Tell(problem); return; }
            Get<TextBox>("TargetBox").Text = "";
            Try(() => _engine.Update(c => c.Targets.Add(full)));
        }

        void TargetButton(object sender, RoutedEventArgs e)
        {
            var button = (Button)e.OriginalSource;
            string path = ((TargetRow)button.DataContext).Path;
            Try(() => _engine.Update(c =>
            {
                int i = c.Targets.IndexOf(path);
                if (i < 0) return;
                c.Targets.RemoveAt(i);
                if ((string)button.Tag == "up") c.Targets.Insert(Math.Max(0, i - 1), path);
            }));
        }

        void OffloadSelected()
        {
            if (_engine.Config.Targets.Count == 0) { Tell("Bitte zuerst unter „Einstellungen“ ein Ziel eintragen."); return; }
            Try(() => _engine.OffloadSelected(Selected()));
        }

        void RestoreSelected()
        {
            var sel = Selected().Where(r => r.IsOffloaded).ToList();
            var answer = MessageBox.Show(Window, sel.Count + " Aufnahmen auf das Medal-Laufwerk zurückholen?\n\nDie Kopie am Ziel wird nach der Prüfung entfernt. Die Automatik lässt diese Aufnahmen danach in Ruhe.",
                "Medal Mover", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.OK) _engine.RestoreSelected(sel);
        }

        async void EnableLinks()
        {
            try
            {
                var p = Process.Start(new ProcessStartInfo
                {
                    FileName = Path.Combine(Environment.SystemDirectory, "reg.exe"),
                    Arguments = @"add HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock /v AllowDevelopmentWithoutDevLicense /t REG_DWORD /d 1 /f",
                    Verb = "runas",
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
                await Task.Run(() => p.WaitForExit());
                _engine.Resume();
                _engine.Refresh();
            }
            catch (Win32Exception) { } // Abfrage abgelehnt
        }
    }
}
