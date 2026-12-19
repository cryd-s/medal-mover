using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace MedalMover
{
    /// <summary>Eintrag unter „Autostart“ des angemeldeten Benutzers.</summary>
    static class Autostart
    {
        const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name = "MedalMover";

        static string Command { get { return "\"" + typeof(Autostart).Assembly.Location + "\" /tray"; } }

        public static bool IsOn
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(KeyPath)) return k != null && k.GetValue(Name) != null; }
        }

        public static void Set(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(KeyPath))
            {
                if (on) k.SetValue(Name, Command);
                else k.DeleteValue(Name, false);
            }
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool isFirst;
            using (var mutex = new Mutex(true, @"Local\MedalMover", out isFirst))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\MedalMover.Show"))
            {
                if (!isFirst) { show.Set(); return; }
                Run(args.Contains("/tray"), show);
                GC.KeepAlive(mutex);
            }
        }

        static void Run(bool startHidden, EventWaitHandle show)
        {
            // Fenster entsteht vor app.Run(), await braucht den Kontext aber schon dort.
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            // Über die Grafikkarte blieb WPF hier beim ersten Anzeigen hängen. Ohne sie stört das Programm auch kein Spiel.
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

            string dataDir = Environment.GetEnvironmentVariable("MEDALMOVER_DATA")
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MedalMover");
            var config = Config.Load(Path.Combine(dataDir, "config.xml"));
            if (config.MedalRoot == "") config.MedalRoot = MedalLibrary.GuessRoot(MedalLibrary.ReadKinds()) ?? "";
            if (Autostart.IsOn) Autostart.Set(true); // die EXE könnte verschoben worden sein

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var engine = new Engine(config, dataDir);
            app.DispatcherUnhandledException += (o, e) =>
            {
                engine.Log("Fehler im Fenster: " + e.Exception);
                MessageBox.Show(e.Exception.Message, "Medal Mover", MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };
            var window = new MainWindow(engine);

            using (var stream = typeof(Program).Assembly.GetManifestResourceStream("app.ico"))
            using (var icon = new Icon(stream, Forms.SystemInformation.SmallIconSize))
            using (var tray = new Forms.NotifyIcon { Icon = icon, Text = "Medal Mover", Visible = true })
            {
                var menu = new Forms.ContextMenuStrip();
                menu.Items.Add("Öffnen", null, (o, e) => window.Show());
                menu.Items.Add("Jetzt verschieben", null, (o, e) => { engine.Resume(); engine.OffloadNow(); });
                menu.Items.Add("-");
                menu.Items.Add("Beenden", null, (o, e) => app.Shutdown());
                tray.ContextMenuStrip = menu;
                tray.MouseClick += (o, e) => { if (e.Button == Forms.MouseButtons.Left) window.Show(); };
                tray.BalloonTipClicked += (o, e) => window.Show();

                engine.Warned += text => app.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!window.Window.IsActive) tray.ShowBalloonTip(10000, "Medal Mover", text, Forms.ToolTipIcon.Warning);
                }));
                window.HiddenToTray += () =>
                {
                    if (engine.Config.TrayHintShown) return;
                    tray.ShowBalloonTip(8000, "Medal Mover läuft weiter", "Das Programm findest du im Infobereich neben der Uhr. Beenden geht dort per Rechtsklick.", Forms.ToolTipIcon.Info);
                    engine.Update(c => c.TrayHintShown = true);
                };
                var tip = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                tip.Tick += (o, e) =>
                {
                    string text = engine.Busy ? "Medal Mover: " + engine.Activity : "Medal Mover";
                    tray.Text = text.Length > 63 ? text.Substring(0, 60) + "..." : text;
                };
                tip.Start();
                var wait = ThreadPool.RegisterWaitForSingleObject(show,
                    (s, timedOut) => app.Dispatcher.BeginInvoke(new Action(window.Show)), null, -1, false);

                engine.Start();
                if (!startHidden) window.Show();
                app.Run();

                wait.Unregister(null);
                tray.Visible = false;
                engine.Stop();
            }
        }
    }
}
