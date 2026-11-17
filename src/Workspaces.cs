using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace ProgramTabs
{
    /// <summary>One program or window in a workspace: how to recognise it and how to start it.</summary>
    public class WorkspaceEntry
    {
        public PinRule Rule = new PinRule();
        public bool Pinned;   // also becomes a pinned tab when the workspace is opened
    }

    /// <summary>A named set of windows (and pinned tabs) with the number of split parts,
    /// that can be reopened with one click or when ProgramTabs starts.</summary>
    public class Workspace
    {
        public string Name = "";
        public int SplitCount = 1;
        public bool OpenAtStart;
        public List<WorkspaceEntry> Entries = new List<WorkspaceEntry>();
    }

    /// <summary>workspaces.txt next to pinned.txt. A line "@&lt;TAB&gt;naam&lt;TAB&gt;delen&lt;TAB&gt;start" begins a
    /// workspace; the lines below it are its entries: proces, titel-begin, programma, startargumenten,
    /// eigen naam, icoon, vast.</summary>
    public static class WorkspaceStore
    {
        public static string FilePath
        {
            get { return Path.Combine(Path.GetDirectoryName(PinStore.FilePath), "workspaces.txt"); }
        }

        static string Clean(string s) { return (s ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " "); }

        public static List<Workspace> Load()
        {
            var list = new List<Workspace>();
            try
            {
                if (!File.Exists(FilePath)) return list;
                Workspace cur = null;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    if (line.Trim().Length == 0 || line.StartsWith("#")) continue;
                    string[] p = line.Split('\t');
                    if (p[0] == "@")
                    {
                        if (p.Length < 2 || p[1].Trim().Length == 0) { cur = null; continue; }
                        int n;
                        cur = new Workspace
                        {
                            Name = p[1].Trim(),
                            SplitCount = p.Length > 2 && int.TryParse(p[2], out n) && n > 0 ? n : 1,
                            OpenAtStart = p.Length > 3 && p[3].Trim() == "start"
                        };
                        list.Add(cur);
                    }
                    else if (cur != null && p.Length >= 2)
                    {
                        cur.Entries.Add(new WorkspaceEntry
                        {
                            Rule = new PinRule
                            {
                                ProcessName = p[0], TitleKey = p[1],
                                ExePath = p.Length > 2 ? p[2] : "", Args = p.Length > 3 ? p[3] : "",
                                CustomName = p.Length > 4 && p[4].Length > 0 ? p[4] : null,
                                IconOnly = p.Length > 5 && p[5].Trim() == "icoon"
                            },
                            Pinned = p.Length > 6 && p[6].Trim() == "vast"
                        });
                    }
                }
            }
            catch (Exception ex) { Log.Write("workspaces load: " + ex.Message); }
            return list;
        }

        public static void Save(List<Workspace> all)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var sb = new StringBuilder();
                sb.AppendLine("# ProgramTabs werkruimtes. '@<TAB>naam<TAB>delen<TAB>start' begint een werkruimte;");
                sb.AppendLine("# daaronder: proces<TAB>titel-begin<TAB>programma<TAB>startargumenten<TAB>eigen naam<TAB>icoon<TAB>vast");
                foreach (Workspace w in all)
                {
                    sb.AppendLine("@\t" + Clean(w.Name) + "\t" + w.SplitCount + "\t" + (w.OpenAtStart ? "start" : ""));
                    foreach (WorkspaceEntry e in w.Entries)
                        sb.AppendLine(Clean(e.Rule.ProcessName) + "\t" + Clean(e.Rule.TitleKey) + "\t" + Clean(e.Rule.ExePath) + "\t" +
                            Clean(e.Rule.Args) + "\t" + Clean(e.Rule.CustomName) + "\t" + (e.Rule.IconOnly ? "icoon" : "") + "\t" +
                            (e.Pinned ? "vast" : ""));
                }
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex) { Log.Write("workspaces save: " + ex.Message); }
        }
    }

    /// <summary>Small dialog that asks for one line of text.</summary>
    public class NameDialog : Form
    {
        readonly TextBox box;
        public string ResultName { get { return box.Text.Trim(); } }

        public NameDialog(string title, string prompt, string current)
        {
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9f);
            Padding = new Padding(12);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, AutoSize = true };
            layout.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(380, 0), Text = prompt });
            box = new TextBox { Width = 380, Text = current ?? "" };
            layout.Controls.Add(box);
            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 0) };
            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
            var cancel = new Button { Text = "Annuleren", DialogResult = DialogResult.Cancel, AutoSize = true };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);
            layout.Controls.Add(buttons);
            Controls.Add(layout);
            AcceptButton = ok;
            CancelButton = cancel;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Load += delegate { box.SelectAll(); box.Focus(); };
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
        }
    }
}
