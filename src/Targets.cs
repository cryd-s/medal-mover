using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace MedalMover
{
    /// <summary>Prüft ein neues Ziel: externe Festplatte, anderer Ordner oder Netzwerkpfad.</summary>
    public static class Targets
    {
        public static Func<string, string> FileSystem = Native.FileSystem;

        /// <summary>Liefert null, wenn <paramref name="full"/> als Ziel taugt, sonst den Grund dagegen.</summary>
        public static string Prepare(string input, Config config, out string full)
        {
            full = null;
            string path = input.Trim().Trim('"');
            if (Regex.IsMatch(path, "^[A-Za-z]:$")) path += "\\";
            try
            {
                if (!Path.IsPathRooted(path) || path.Length < 3 || (path[1] != ':' && !path.StartsWith(@"\\")))
                    return "Bitte einen vollständigen Pfad angeben, zum Beispiel E:\\Medal oder \\\\server\\freigabe\\Medal.";
                full = Native.ToUnc(Path.GetFullPath(path));
                if (full.Length > 3) full = full.TrimEnd('\\');
                if (config.MedalRoot != "" && Native.SameVolume(full, config.MedalRoot)) return "Dieses Ziel liegt auf demselben Laufwerk wie Medal, dadurch würde kein Platz frei.";
                if (!Directory.Exists(full)) return "Der Ordner " + full + " ist nicht erreichbar. Bitte prüfen, ob er existiert und die Festplatte angeschlossen oder das Netzlaufwerk eingeschaltet ist.";
                if (FileSystem(full) == "FAT32")
                    return "Dieses Laufwerk ist mit FAT32 formatiert und kann keine Dateien ab 4 GB speichern. Bitte mit exFAT oder NTFS formatieren. Achtung, dabei wird es gelöscht.";
                // Laufwerksbuchstaben wandern. Mit eigenem Ordner gilt eine fremde Platte auf E: nicht als das Ziel.
                if (full.Length == 3)
                {
                    full += "Medal";
                    Directory.CreateDirectory(full);
                }
                if (config.Targets.Contains(full, StringComparer.OrdinalIgnoreCase)) return "Dieses Ziel ist schon eingetragen.";
                string probe = Path.Combine(full, Guid.NewGuid().ToString("N") + Mover.PartSuffix);
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return null;
            }
            catch (UnauthorizedAccessException) { return "In diesen Ordner darf nicht geschrieben werden."; }
            catch (IOException ex) { return ex.Message; }
            catch (ArgumentException ex) { return ex.Message; }
            catch (NotSupportedException ex) { return ex.Message; }
        }
    }
}
