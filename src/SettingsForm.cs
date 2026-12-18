using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace ProgramTabs
{
    /// <summary>The settings window: everything that can otherwise only be set from the tray or tab
    /// menus. Navigation on the left, one page of cards on the right. Changes take effect and are
    /// saved immediately.</summary>
    public class SettingsForm : Form
    {
        readonly Manager manager;
        readonly Action restart;
        readonly NavBar nav;
        readonly Panel host = new Panel { Dock = DockStyle.Fill };
        readonly List<Stack> pages = new List<Stack>();
        bool loading; // true while the controls are filled, so their change events don't save

        CheckBox autoAdd, preview, autostart, sameProgram, hideSingle;
        Button install;
        Card installCard;
        ListView excluded, styles, pinList, workspaceList;
        ComboBox excludeName, colorName;

        public SettingsForm(Manager owner, Action restartAfterImport)
        {
            manager = owner;
            restart = restartAfterImport;
            Ui.Apply(!Theme.Current.Light); // before any control takes its colors
            nav = new NavBar { Dock = DockStyle.Left, Width = 190 };
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9f);
            Text = "ProgramTabs – instellingen";
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = true;
            TopMost = true;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Ui.Back;
            ForeColor = Ui.Text;
            ClientSize = new Size(780, 540);
            MinimumSize = new Size(700, 480);
            KeyPreview = true;
            KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); };

            // Segoe MDL2 Assets glyphs
            AddPage('\uE713', "Algemeen", GeneralPage());
            AddPage('\uE71D', "Programma's", ProgramsPage());
            AddPage('\uE718', "Vaste tabs", PinsPage());
            AddPage('\uE8A9', "Werkruimtes", WorkspacesPage());
            AddPage('\uE765', "Sneltoetsen", HotkeysPage());
            AddPage('\uE74E', "Back-up", BackupPage());
            nav.SelectedChanged += delegate { ShowPage(); };
            Controls.Add(host);
            Controls.Add(nav);
            ResumeLayout(false);
            PerformLayout();
            ShowPage();
        }

        /// <summary>Index of the page shown.</summary>
        public int SelectedPage { get { return nav.Selected; } set { nav.Selected = value; } }

        void AddPage(char glyph, string title, Stack page)
        {
            nav.Add(glyph, title);
            page.Controls.Add(new Label { Text = title, AutoSize = true, Font = Ui.TitleFont, Margin = new Padding(0, 0, 0, 14) });
            page.Controls.SetChildIndex(page.Controls[page.Controls.Count - 1], 0);
            page.Visible = false;
            pages.Add(page);
            host.Controls.Add(page);
        }

        void ShowPage()
        {
            for (int i = 0; i < pages.Count; i++) pages[i].Visible = i == nav.Selected;
            Reload();
        }

        // ================= pages =================

        Stack GeneralPage()
        {
            var page = new Stack();
            page.Controls.Add(Section("Tabs"));
            autoAdd = new Toggle();
            autoAdd.CheckedChanged += delegate { if (!loading) manager.AutoAdd = autoAdd.Checked; };
            page.Controls.Add(Setting("Nieuwe vensters automatisch toevoegen", "Een venster dat opent, wordt meteen een tab.", autoAdd));
            preview = new Toggle();
            preview.CheckedChanged += delegate
            {
                if (loading) return;
                Options.PreviewOnHover = preview.Checked;
                Options.Save();
            };
            page.Controls.Add(Setting("Voorbeeld bij zweven", "Laat de muis op een tab rusten om het venster te zien.", preview));

            sameProgram = new Toggle();
            sameProgram.CheckedChanged += delegate
            {
                if (loading) return;
                Options.SameProgramOnly = sameProgram.Checked;
                Options.Save();
            };
            page.Controls.Add(Setting("Alleen hetzelfde programma groeperen", "Automatisch per programma. Een los venster blijft los.", sameProgram));
            hideSingle = new Toggle();
            hideSingle.CheckedChanged += delegate
            {
                if (loading) return;
                Options.HideSingleTab = hideSingle.Checked;
                Options.Save();
                manager.RefreshAll();
            };
            page.Controls.Add(Setting("Tabbalk verbergen bij één tab", "Bij het slepen van een venster verschijnt hij weer.", hideSingle));

            page.Controls.Add(Section("Programma"));
            autostart = new Toggle();
            autostart.CheckedChanged += delegate
            {
                if (loading) return;
                try { Updater.SetAutostart(autostart.Checked, null); }
                catch (Exception ex) { Say("Kon niet instellen: " + ex.Message); }
                Reload();
            };
            page.Controls.Add(Setting("Starten met Windows", "ProgramTabs staat klaar zodra je aanmeldt.", autostart));
            page.Controls.Add(Setting("Versie " + Updater.CurrentText, "ProgramTabs kijkt zelf dagelijks naar updates.",
                Button("Controleren op updates", delegate { manager.CheckForUpdates(true); })));
            install = Button("Installeren…", delegate { manager.Install(); });
            installCard = Setting("Installeren voor deze gebruiker", "Kopieert het programma en laat het met Windows starten.", install);
            page.Controls.Add(installCard);
            return page;
        }

        Stack ProgramsPage()
        {
            var page = new Stack();

            // never shown as a tab
            excluded = List("Programma (procesnaam)", 300);
            excludeName = Combo(new ComboBox { Width = 160 });
            var never = Row();
            never.Controls.Add(excludeName);
            never.Controls.Add(Button("Uitsluiten", delegate
            {
                string p = excludeName.Text.Trim();
                if (p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) p = p.Substring(0, p.Length - 4);
                if (p.Length == 0) return;
                manager.NeverTabProgram(p);
                excludeName.Text = "";
                Reload();
            }));
            never.Controls.Add(Button("Weer als tab tonen", delegate
            {
                foreach (ListViewItem i in Selected(excluded)) manager.AllowProgram((string)i.Tag);
                Reload();
            }));
            page.Controls.Add(Section("Nooit als tab tonen"));
            page.Controls.Add(ListCard(excluded, never));

            // color and name per program
            styles = List("Programma", 160);
            styles.Columns.Add("Kleur", 90);
            styles.Columns.Add("Eigen naam", 170);
            colorName = Combo(new ComboBox { Width = 120, DropDownStyle = ComboBoxStyle.DropDownList });
            colorName.Items.Add("Geen kleur");
            foreach (Color c in Manager.Palette) colorName.Items.Add(TabStrip.ColorName(c));
            colorName.SelectedIndex = 0;
            var styleRow = Row();
            styleRow.Controls.Add(colorName);
            styleRow.Controls.Add(Button("Kleur toepassen", delegate
            {
                int i = colorName.SelectedIndex;
                foreach (ListViewItem it in Selected(styles))
                    manager.SetColorFor((string)it.Tag, i <= 0 ? (Color?)null : Manager.Palette[i - 1]);
                Reload();
            }));
            styleRow.Controls.Add(Button("Eigen naam vergeten", delegate
            {
                foreach (ListViewItem it in Selected(styles)) manager.ForgetProgramLabel((string)it.Tag);
                Reload();
            }));
            page.Controls.Add(Section("Kleur en naam per programma"));
            page.Controls.Add(ListCard(styles, styleRow));
            return page;
        }

        Stack PinsPage()
        {
            var page = new Stack();
            pinList = List("Tab", 130);
            pinList.Columns.Add("Programma", 100);
            pinList.Columns.Add("Startopdracht", 280);
            var row = Row();
            row.Controls.Add(Button("Naam…", delegate { RenamePin(); }));
            row.Controls.Add(Button("Startopdracht…", delegate { EditCommand(); }));
            row.Controls.Add(Button("Omhoog", delegate { MovePin(-1); }));
            row.Controls.Add(Button("Omlaag", delegate { MovePin(1); }));
            row.Controls.Add(Button("Niet meer vastzetten", delegate
            {
                foreach (ListViewItem i in Selected(pinList)) manager.Unpin((PinRule)i.Tag);
                Reload();
            }));
            page.Controls.Add(Hint("Vaste tabs blijven vooraan staan en kun je met één klik weer openen. Vastzetten doe je met rechtsklik op een tab."));
            page.Controls.Add(ListCard(pinList, row));
            return page;
        }

        Stack WorkspacesPage()
        {
            var page = new Stack();
            workspaceList = List("Werkruimte", 250);
            workspaceList.Columns.Add("Tabs", 60);
            workspaceList.Columns.Add("Delen", 60);
            workspaceList.CheckBoxes = true;
            workspaceList.ItemChecked += delegate(object s, ItemCheckedEventArgs e)
            {
                if (!loading) manager.SetOpenAtStart((Workspace)e.Item.Tag, e.Item.Checked);
            };
            var row = Row();
            row.Controls.Add(Button("Openen", delegate
            {
                foreach (ListViewItem i in Selected(workspaceList)) manager.OpenWorkspace((Workspace)i.Tag);
                Reload();
            }));
            row.Controls.Add(Button("Huidige indeling opslaan als…", delegate
            {
                TopMost = false; // the name dialog must come in front
                manager.SaveWorkspaceDialog();
                TopMost = true;
                Reload();
            }));
            row.Controls.Add(Button("Verwijderen", delegate
            {
                foreach (ListViewItem i in Selected(workspaceList))
                {
                    var ws = (Workspace)i.Tag;
                    if (Ask("Werkruimte '" + ws.Name + "' verwijderen?")) manager.DeleteWorkspace(ws);
                }
                Reload();
            }));
            page.Controls.Add(Hint("Een werkruimte opent een vaste set vensters in één keer. Vink aan welke bij het starten moet openen."));
            page.Controls.Add(ListCard(workspaceList, row));
            return page;
        }

        Stack HotkeysPage()
        {
            var page = new Stack();
            string help = Manager.HotkeyHelp;
            int cut = help.IndexOf("\n\n", StringComparison.Ordinal);
            page.Controls.Add(Section("Toetsenbord"));
            foreach (string line in help.Substring(0, cut).Split('\n'))
            {
                string[] part = line.Split('\t');
                var keys = new Label { Text = part[0], AutoSize = true, Font = Ui.HeadFont };
                var card = new Card { Height = 40 };
                var what = new Label { Text = part[1], AutoSize = false, AutoEllipsis = true, UseMnemonic = false, Bounds = new Rectangle(14, 11, 300, 20), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
                keys.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                card.Width = 500;
                keys.Location = new Point(360, 11);
                what.Width = 340;
                card.Controls.Add(what);
                card.Controls.Add(keys);
                page.Controls.Add(card);
            }
            page.Controls.Add(Section("Muis en tabbalk"));
            page.Controls.Add(Hint(help.Substring(cut + 2).Replace("Tabbalk:\n", "")));
            return page;
        }

        Stack BackupPage()
        {
            var page = new Stack();
            page.Controls.Add(Section("Meenemen naar een andere computer"));
            page.Controls.Add(Setting("Instellingen exporteren", "Alles in één bestand.",
                Button("Exporteren…", delegate { DoExport(); })));
            page.Controls.Add(Setting("Instellingen importeren", "Vervangt de huidige (oude blijven als .bak) en herstart.",
                Button("Importeren…", delegate { DoImport(); })));
            page.Controls.Add(Setting("Instellingenmap", "De tekstbestanden zelf bekijken.", Button("Map openen", delegate
            {
                try
                {
                    Directory.CreateDirectory(SettingsBundle.Folder);
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + SettingsBundle.Folder + "\"");
                }
                catch (Exception ex) { Say(ex.Message); }
            })));
            page.Controls.Add(Hint("Een vaste tab of werkruimte start een programma via het pad dat op de andere computer is vastgelegd. " +
                                   "Staat het programma daar ergens anders, pas dan de startopdracht aan bij Vaste tabs."));
            return page;
        }

        // ================= filling =================

        /// <summary>Reads the current state again: the menus may have changed it meanwhile.</summary>
        void Reload()
        {
            if (loading) return;
            loading = true;
            try
            {
                autoAdd.Checked = manager.AutoAdd;
                preview.Checked = Options.PreviewOnHover;
                sameProgram.Checked = Options.SameProgramOnly;
                hideSingle.Checked = Options.HideSingleTab;
                try { autostart.Checked = Updater.GetAutostart(); } catch (Exception) { }
                installCard.Visible = !Updater.IsInstalled;

                var running = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (IntPtr h in WindowUtil.EnumTabbable())
                {
                    string p = WindowUtil.GetProcessName(WindowUtil.GetPid(h));
                    if (p.Length > 0) running[p] = p;
                }

                excludeName.Items.Clear();
                foreach (string p in running.Keys) excludeName.Items.Add(p);
                var never = new List<string>(WindowUtil.NeverTab);
                never.Sort(StringComparer.OrdinalIgnoreCase);
                Fill(excluded, never, delegate(string p) { return Item(p, p); });

                // every open program, plus those that already have a color or name
                foreach (string p in manager.ProgramColors.Keys) running[p] = p;
                foreach (string p in manager.ProgramLabels.Keys) running[p] = p;
                Fill(styles, running.Keys, delegate(string p)
                {
                    ListViewItem i = Item(p, p);
                    Color c;
                    TabLabel l;
                    i.SubItems.Add(manager.ProgramColors.TryGetValue(p, out c) ? TabStrip.ColorName(c) : "");
                    i.SubItems.Add(!manager.ProgramLabels.TryGetValue(p, out l) ? "" :
                        (l.Name ?? "") + (l.IconOnly ? " (alleen icoon)" : ""));
                    return i;
                });

                Fill(pinList, manager.Pins, delegate(PinRule r)
                {
                    ListViewItem i = Item(r.CustomName ?? r.Display, r);
                    i.SubItems.Add(r.ProcessName);
                    i.SubItems.Add((r.ExePath + " " + r.Args).Trim());
                    return i;
                });

                Fill(workspaceList, manager.Workspaces, delegate(Workspace w)
                {
                    ListViewItem i = Item(w.Name, w);
                    i.SubItems.Add(w.Entries.Count.ToString());
                    i.SubItems.Add(w.SplitCount.ToString());
                    i.Checked = w.OpenAtStart;
                    return i;
                });
            }
            finally { loading = false; }
        }

        static void Fill<T>(ListView list, IEnumerable<T> rows, Func<T, ListViewItem> make)
        {
            var selected = new List<object>();
            foreach (ListViewItem i in list.SelectedItems) selected.Add(i.Tag);
            list.BeginUpdate();
            list.Items.Clear();
            foreach (T row in rows)
            {
                ListViewItem i = make(row);
                list.Items.Add(i);
                if (selected.Contains(i.Tag)) i.Selected = true;
            }
            list.EndUpdate();
        }

        // ================= actions =================

        PinRule SelectedPin()
        {
            return pinList.SelectedItems.Count > 0 ? (PinRule)pinList.SelectedItems[0].Tag : null;
        }

        void RenamePin()
        {
            PinRule r = SelectedPin();
            if (r == null) return;
            using (var dlg = new NameDialog("Naam van vaste tab", "Laat leeg om de titel van het venster te tonen.", r.CustomName ?? ""))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                manager.SetLabel(new TabItem { Pin = r }, dlg.ResultName, r.IconOnly);
            }
            Reload();
        }

        void EditCommand()
        {
            PinRule r = SelectedPin();
            if (r == null) return;
            using (var dlg = new CommandDialog(r, Cursor.Position))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                manager.SetPinCommand(r, dlg.ResultExe, dlg.ResultArgs);
            }
            Reload();
        }

        void MovePin(int dir)
        {
            PinRule r = SelectedPin();
            if (r == null) return;
            int to = manager.Pins.IndexOf(r) + dir;
            if (to < 0 || to >= manager.Pins.Count) return;
            manager.ReorderPins(r, manager.Pins[to]);
            Reload();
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
                    Say("Instellingen opgeslagen in\n" + dlg.FileName);
                }
                catch (Exception ex) { Say("Exporteren mislukt: " + ex.Message); }
            }
        }

        void DoImport()
        {
            using (var dlg = new OpenFileDialog { Filter = Filter })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                if (!Ask("De instellingen op deze computer worden vervangen door die uit\n" + dlg.FileName +
                         "\n\nProgramTabs start daarna opnieuw. Doorgaan?")) return;
                try { SettingsBundle.Import(dlg.FileName); }
                catch (Exception ex) { Say("Importeren mislukt: " + ex.Message); return; }
                Close();
                restart();
            }
        }

        // ================= small helpers =================

        void Say(string text) { MessageBox.Show(this, text, "ProgramTabs"); }

        bool Ask(string text)
        {
            return MessageBox.Show(this, text, "ProgramTabs", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        }

        static FlowLayoutPanel Row()
        {
            return new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0) };
        }

        static Button Button(string text, EventHandler click)
        {
            var b = new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.System };
            if (Ui.Dark)
            {
                b.FlatStyle = FlatStyle.Flat;
                b.BackColor = Ui.Field;
                b.ForeColor = Ui.Text;
                b.FlatAppearance.BorderColor = Ui.Border;
                b.FlatAppearance.MouseOverBackColor = Ui.Border;
            }
            b.Click += click;
            return b;
        }

        static ComboBox Combo(ComboBox box)
        {
            box.Margin = new Padding(3, 5, 3, 3);
            if (Ui.Dark) { box.BackColor = Ui.Field; box.ForeColor = Ui.Text; }
            Ui.Style(box, "DarkMode_CFD");
            return box;
        }

        static Label Section(string text)
        {
            return new Label { Text = text, AutoSize = true, Font = Ui.HeadFont, Margin = new Padding(0, 6, 0, 8) };
        }

        /// <summary>A line of explanation; wraps to the page width.</summary>
        static Label Hint(string text)
        {
            return new Label { Text = text, AutoSize = true, UseMnemonic = false, ForeColor = Ui.Muted, Margin = new Padding(0, 2, 0, 10) };
        }

        /// <summary>A card with a title and explanation on the left and its control on the right.</summary>
        static Card Setting(string title, string description, Control control)
        {
            var card = new Card { Width = 500, Height = 64 };
            card.Controls.Add(new Label { Text = title, AutoSize = false, AutoEllipsis = true, UseMnemonic = false,
                Bounds = new Rectangle(14, 11, 300, 20), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right });
            card.Controls.Add(new Label { Text = description, AutoSize = false, AutoEllipsis = true, UseMnemonic = false, ForeColor = Ui.Muted,
                Bounds = new Rectangle(14, 33, 300, 20), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right });
            control.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            if (control is Toggle) { control.Size = new Size(46, 26); control.Location = new Point(500 - 14 - 46, 19); }
            else { control.AutoSize = false; control.Size = new Size(160, 30); control.Location = new Point(500 - 14 - 160, 17); }
            control.AccessibleName = title;
            card.Controls.Add(control);
            return card;
        }

        /// <summary>A card that takes the remaining height: a list with its buttons below.</summary>
        static Card ListCard(ListView list, FlowLayoutPanel buttons)
        {
            var card = new Card { Fill = true, Height = 150, Padding = new Padding(10, 10, 10, 8) };
            buttons.Dock = DockStyle.Bottom;
            card.Controls.Add(list);
            card.Controls.Add(buttons);
            return card;
        }

        ListView List(string firstColumn, int width)
        {
            var list = new ListView { Dock = DockStyle.Fill, View = System.Windows.Forms.View.Details, FullRowSelect = true, HideSelection = false,
                BorderStyle = BorderStyle.None };
            Ui.Style(list);
            // the last column takes the rest of the width, so no empty header is left beside it
            EventHandler fit = delegate
            {
                if (list.Columns.Count == 0) return;
                int rest = list.ClientSize.Width;
                for (int i = 0; i < list.Columns.Count - 1; i++) rest -= list.Columns[i].Width;
                if (rest > 40) list.Columns[list.Columns.Count - 1].Width = rest;
            };
            list.SizeChanged += fit;
            list.VisibleChanged += fit;
            list.Columns.Add(firstColumn, width);
            // column widths don't follow the form's DPI scaling by themselves
            list.HandleCreated += delegate
            {
                using (Graphics g = list.CreateGraphics())
                    foreach (ColumnHeader c in list.Columns) c.Width = (int)(c.Width * g.DpiX / 96f);
            };
            return list;
        }

        static ListViewItem Item(string text, object tag) { return new ListViewItem(text) { Tag = tag }; }

        static List<ListViewItem> Selected(ListView list)
        {
            var items = new List<ListViewItem>();
            foreach (ListViewItem i in list.SelectedItems) items.Add(i);
            return items;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Ui.DarkTitleBar(Handle);
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            Reload();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
        }
    }
}
