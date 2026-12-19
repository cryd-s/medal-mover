using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;

namespace MedalMover
{
    public class Config
    {
        public string MedalRoot = "";
        public bool Enabled;
        public bool SessionsOnly = true;
        public int UpperPercent = 85;
        public int LowerPercent = 70;
        public bool TrayHintShown;
        public List<string> Targets = new List<string>();
        /// <summary>Zurückgeholte Aufnahmen (relativer Pfad), die die Automatik in Ruhe lässt.</summary>
        public List<string> KeepLocal = new List<string>();

        public bool IsKept(string relativePath)
        {
            return KeepLocal.Contains(relativePath, StringComparer.OrdinalIgnoreCase);
        }

        public Config Clone()
        {
            var c = (Config)MemberwiseClone();
            c.Targets = new List<string>(Targets);
            c.KeepLocal = new List<string>(KeepLocal);
            return c;
        }

        public static Config Load(string file)
        {
            try
            {
                using (var s = File.OpenRead(file))
                {
                    var c = (Config)new XmlSerializer(typeof(Config)).Deserialize(s);
                    c.UpperPercent = Math.Max(2, Math.Min(99, c.UpperPercent));
                    c.LowerPercent = Math.Max(1, Math.Min(c.UpperPercent - 1, c.LowerPercent));
                    return c;
                }
            }
            catch (IOException) { return new Config(); }
            catch (UnauthorizedAccessException) { return new Config(); }
            catch (InvalidOperationException) { return new Config(); }
        }

        public void Save(string file)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            using (var s = File.Create(file + ".neu"))
                new XmlSerializer(typeof(Config)).Serialize(s, this);
            Native.Patiently(TimeSpan.FromSeconds(2), () => Native.ReplaceFile(file + ".neu", file));
        }
    }
}
