using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ProgramTabs
{
    /// <summary>
    /// All settings in one file, to move them from one computer to another: pinned tabs, tab names,
    /// excluded programs, colors and workspaces. Plain text: "@@@ bestandsnaam" starts a section that
    /// holds the content of that settings file.
    /// </summary>
    public static class SettingsBundle
    {
        const string Header = "# ProgramTabs-instellingen v1";
        const string Marker = "@@@ ";
        static readonly string[] Files = { "pinned.txt", "labels.txt", "nevertab.txt", "colors.txt", "workspaces.txt", "options.txt" };

        static string Dir { get { return Path.GetDirectoryName(PinStore.FilePath); } }

        public static string Folder { get { return Dir; } }

        public static void Export(string target)
        {
            var sb = new StringBuilder();
            sb.AppendLine(Header);
            foreach (string name in Files)
            {
                sb.AppendLine(Marker + name);
                string f = Path.Combine(Dir, name);
                if (File.Exists(f))
                    foreach (string line in File.ReadAllLines(f, Encoding.UTF8)) sb.AppendLine(line);
            }
            File.WriteAllText(target, sb.ToString(), Encoding.UTF8);
        }

        /// <summary>Replaces the settings files by those in the bundle (the old ones are kept as *.bak).
        /// Throws when the file is not a ProgramTabs settings file.</summary>
        public static void Import(string source)
        {
            string[] lines = File.ReadAllLines(source, Encoding.UTF8);
            if (lines.Length == 0 || lines[0].Trim() != Header)
                throw new InvalidDataException("Dit is geen ProgramTabs-instellingenbestand.");
            var sections = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            List<string> cur = null;
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].StartsWith(Marker))
                {
                    string name = lines[i].Substring(Marker.Length).Trim();
                    cur = Array.IndexOf(Files, name) >= 0 ? new List<string>() : null; // unknown names are ignored
                    if (cur != null) sections[name] = cur;
                }
                else if (cur != null) cur.Add(lines[i]);
            }
            if (sections.Count == 0) throw new InvalidDataException("Het bestand bevat geen instellingen.");
            Directory.CreateDirectory(Dir);
            foreach (KeyValuePair<string, List<string>> kv in sections)
            {
                string f = Path.Combine(Dir, kv.Key);
                if (File.Exists(f)) File.Copy(f, f + ".bak", true);
                File.WriteAllText(f, string.Join(Environment.NewLine, kv.Value.ToArray()) + Environment.NewLine, Encoding.UTF8);
            }
        }
    }
}
