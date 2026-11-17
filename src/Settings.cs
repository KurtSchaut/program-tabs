using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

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

    /// <summary>The settings window: what is stored, and export / import of it.</summary>
    public class SettingsForm : Form
    {
        readonly Action restart;

        public SettingsForm(Action restartAfterImport)
        {
            restart = restartAfterImport;
            Text = "ProgramTabs – instellingen";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9f);
            Padding = new Padding(14);

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, AutoSize = true };
            layout.Controls.Add(new Label
            {
                AutoSize = true, MaximumSize = new Size(420, 0),
                Text = "Opgeslagen instellingen:\n\n" +
                       "  Vaste tabs: " + PinStore.Load().Count + "\n" +
                       "  Tabnamen per programma: " + LabelStore.Load().Count + "\n" +
                       "  Uitgesloten programma's: " + NeverTabStore.Load().Count + "\n" +
                       "  Kleuren per programma: " + ColorStore.Load().Count + "\n" +
                       "  Werkruimtes: " + WorkspaceStore.Load().Count + "\n\n" +
                       "Met exporteren zet je ze in één bestand, bijvoorbeeld om thuis in te stellen en op het werk te gebruiken. " +
                       "Importeren vervangt de instellingen op deze computer (de oude blijven als .bak staan) en start ProgramTabs opnieuw.\n\n" +
                       "Let op: een vaste tab of werkruimte start een programma via het pad dat op de andere computer is vastgelegd. " +
                       "Staat het programma daar ergens anders, pas dan de startopdracht aan (rechtsklik op de tab)."
            });
            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 12, 0, 0) };
            var export = new Button { Text = "Exporteren…", AutoSize = true };
            var import = new Button { Text = "Importeren…", AutoSize = true };
            var folder = new Button { Text = "Map openen", AutoSize = true };
            var close = new Button { Text = "Sluiten", AutoSize = true, DialogResult = DialogResult.Cancel };
            export.Click += delegate { DoExport(); };
            import.Click += delegate { DoImport(); };
            folder.Click += delegate
            {
                try
                {
                    Directory.CreateDirectory(SettingsBundle.Folder);
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + SettingsBundle.Folder + "\"");
                }
                catch (Exception ex) { MessageBox.Show(ex.Message, "ProgramTabs"); }
            };
            buttons.Controls.Add(export);
            buttons.Controls.Add(import);
            buttons.Controls.Add(folder);
            buttons.Controls.Add(close);
            layout.Controls.Add(buttons);
            Controls.Add(layout);
            CancelButton = close;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
        }

        const string Filter = "ProgramTabs-instellingen (*.ptsettings)|*.ptsettings|Alle bestanden (*.*)|*.*";

        void DoExport()
        {
            using (var dlg = new SaveFileDialog { Filter = Filter, FileName = "programtabs-instellingen.ptsettings", DefaultExt = "ptsettings" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    SettingsBundle.Export(dlg.FileName);
                    MessageBox.Show(this, "Instellingen opgeslagen in\n" + dlg.FileName, "ProgramTabs");
                }
                catch (Exception ex) { MessageBox.Show(this, "Exporteren mislukt: " + ex.Message, "ProgramTabs"); }
            }
        }

        void DoImport()
        {
            using (var dlg = new OpenFileDialog { Filter = Filter })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                if (MessageBox.Show(this, "De instellingen op deze computer worden vervangen door die uit\n" + dlg.FileName +
                        "\n\nProgramTabs start daarna opnieuw. Doorgaan?", "ProgramTabs",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                try { SettingsBundle.Import(dlg.FileName); }
                catch (Exception ex) { MessageBox.Show(this, "Importeren mislukt: " + ex.Message, "ProgramTabs"); return; }
                Close();
                restart();
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
        }
    }
}
