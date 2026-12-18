using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace ProgramTabs
{
    /// <summary>
    /// A set of windows shown as tabs. A group has one view, or two side by side ("split view").
    /// All views of a group show the same tabs; each view shows its own active tab.
    /// </summary>
    public class TabGroup
    {
        public readonly List<IntPtr> Windows = new List<IntPtr>();
        public readonly List<View> Views = new List<View>();
        /// <summary>The view each window physically sits in (stacked behind that view's active window).</summary>
        public readonly Dictionary<IntPtr, View> PlacedIn = new Dictionary<IntPtr, View>();
        public bool IsSplit { get { return Views.Count > 1; } }
    }

    /// <summary>One rectangle with a tab bar above it. In split view a group has two.</summary>
    public class View
    {
        public TabGroup Group;
        public RECT Bounds;              // visible frame shared by the windows placed in this view
        public RECT? RestoreBounds;      // for "maximize" toggle
        public IntPtr Active;            // tab shown in this view (may be a mirror of a window placed elsewhere)
        public RECT StripRect;
        public bool StripVisible;
        public bool Dragging;
        public bool Resizing;            // the current drag is a resize by an edge, not a move
        public int DragWidth, DragHeight; // size of the dragged window when the drag started
        public RECT LastZone;            // last FancyZones zone this view was fitted into, and when
        public int LastZoneTick;
        public float Scale = 1f;
        public TabStrip Strip;
        public MirrorForm Mirror;
        public Timer SyncTimer;
    }

    /// <summary>
    /// Core logic: keeps the windows of a view stacked on the same rectangle,
    /// with a TabStrip floating above the active one.
    /// </summary>
    public class Manager : ApplicationContext
    {
        readonly List<TabGroup> groups = new List<TabGroup>();
        readonly Dictionary<IntPtr, Bitmap> icons = new Dictionary<IntPtr, Bitmap>();
        readonly HashSet<IntPtr> userDetached = new HashSet<IntPtr>();
        readonly Dictionary<IntPtr, DateTime> pendingNew = new Dictionary<IntPtr, DateTime>();
        readonly List<IntPtr> hooks = new List<IntPtr>();
        readonly Native.WinEventDelegate winEventProc; // keep a reference so the GC doesn't collect it
        readonly Timer pendingTimer;
        readonly NotifyIcon tray;
        readonly HotkeyWindow hotkeys;
        readonly List<PinRule> pins = PinStore.Load();
        readonly Dictionary<IntPtr, PinRule> pinned = new Dictionary<IntPtr, PinRule>();
        readonly Dictionary<string, Bitmap> exeIcons = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        View reopenTarget;
        ToolStripMenuItem autoAddItem;
        View lastView;
        IntPtr movingWindow;
        View highlighted;
        bool autoAdd;

        public Manager(bool groupAllAtStart, int splitAtStart)
        {
            winEventProc = OnWinEvent;
            WindowUtil.NeverTab = NeverTabStore.Load();
            Options.Load();
            uint flags = Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS;
            uint[,] ranges = {
                { Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND },
                { Native.EVENT_SYSTEM_MOVESIZESTART, Native.EVENT_SYSTEM_MINIMIZEEND },
                { Native.EVENT_OBJECT_DESTROY, Native.EVENT_OBJECT_HIDE },
                { Native.EVENT_OBJECT_LOCATIONCHANGE, Native.EVENT_OBJECT_NAMECHANGE },
                { Native.EVENT_OBJECT_CLOAKED, Native.EVENT_OBJECT_UNCLOAKED },
            };
            for (int i = 0; i < ranges.GetLength(0); i++)
                hooks.Add(Native.SetWinEventHook(ranges[i, 0], ranges[i, 1], IntPtr.Zero, winEventProc, 0, 0, flags));

            pendingTimer = new Timer { Interval = 250 };
            pendingTimer.Tick += delegate { ProcessPending(); };
            pendingTimer.Start();

            tray = CreateTray();
            hotkeys = new HotkeyWindow();
            hotkeys.Register(1, Native.MOD_CONTROL | Native.MOD_ALT, (uint)Keys.T, ToggleForeground);
            hotkeys.Register(2, Native.MOD_CONTROL | Native.MOD_ALT, (uint)Keys.G, GroupAll);
            hotkeys.Register(3, Native.MOD_CONTROL | Native.MOD_ALT, (uint)Keys.U, UngroupAll);
            hotkeys.Register(4, Native.MOD_CONTROL | Native.MOD_ALT, (uint)Keys.PageDown, delegate { CycleForeground(1); });
            hotkeys.Register(5, Native.MOD_CONTROL | Native.MOD_ALT, (uint)Keys.PageUp, delegate { CycleForeground(-1); });
            hotkeys.Register(6, Native.MOD_CONTROL | Native.MOD_ALT, (uint)Keys.S, ToggleSplitForeground);

            StartUpdateChecks();

            if (groupAllAtStart)
            {
                GroupAll();
                if (splitAtStart > 1) foreach (TabGroup g in groups.ToArray()) SplitInto(g, splitAtStart);
            }
            else tray.ShowBalloonTip(4000, "ProgramTabs", "Ctrl+Alt+G groepeert alle vensters als tabs.", ToolTipIcon.Info);

            // Closed pinned tabs are only shown in a group. When nothing was groupable at start
            // (e.g. started with Windows before any program is open), make an empty group so the
            // pinned tabs are still there to click.
            if (groupAllAtStart && groups.Count == 0 && pins.Count > 0)
            {
                System.Drawing.Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                View first = NewGroup(WorkAreaBounds(new RECT(wa.Left, wa.Top, wa.Right, wa.Bottom)));
                RefreshViews(first.Group, null);
                Log.Write("empty group created for " + pins.Count + " pinned tabs");
            }
            Log.Write("started; groupAll="+ groupAllAtStart + " split=" + splitAtStart);

            // Workspaces marked "open at start" come up a moment after Windows has settled.
            foreach (Workspace w in workspaces.ToArray())
            {
                Workspace ws = w;
                if (ws.OpenAtStart) Later(4000, delegate { OpenWorkspace(ws); });
            }
        }

        // ================= tray =================

        NotifyIcon CreateTray()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Alle vensters groeperen\tCtrl+Alt+G", null, delegate { GroupAll(); });
            menu.Items.Add("Gesplitst beeld aan/uit\tCtrl+Alt+S", null, delegate { ToggleSplitForeground(); });
            menu.Items.Add("Alles losmaken\tCtrl+Alt+U", null, delegate { UngroupAll(); });
            autoAddItem = new ToolStripMenuItem("Nieuwe vensters automatisch als tab toevoegen");
            autoAddItem.Click += delegate { autoAdd = !autoAdd; autoAddItem.Checked = autoAdd; };
            menu.Items.Add(autoAddItem);
            var previewItem = new ToolStripMenuItem("Voorbeeld tonen bij zweven over een tab") { Checked = Options.PreviewOnHover };
            previewItem.Click += delegate { Options.PreviewOnHover = !Options.PreviewOnHover; previewItem.Checked = Options.PreviewOnHover; Options.Save(); };
            menu.Items.Add(previewItem);
            workspaceMenu = new ToolStripMenuItem("Werkruimtes");
            menu.Items.Add(workspaceMenu);
            neverMenu = new ToolStripMenuItem("Uitgesloten programma's");
            menu.Items.Add(neverMenu);
            menu.Items.Add("Instellingen…", null, delegate { ShowSettings(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Sneltoetsen…", null, delegate { MessageBox.Show(HotkeyHelp, "ProgramTabs – sneltoetsen"); });
            menu.Items.Add(new ToolStripSeparator());
            var autostartItem = new ToolStripMenuItem("Starten met Windows");
            menu.Opening += delegate
            {
                RebuildNeverMenu();
                RebuildWorkspaceMenu();
                try { autostartItem.Checked = Updater.GetAutostart(); } catch (Exception) { }
                installItem.Visible = !Updater.IsInstalled;
            };
            autostartItem.Click += delegate
            {
                try { Updater.SetAutostart(!Updater.GetAutostart(), null); }
                catch (Exception ex) { MessageBox.Show("Kon niet instellen: " + ex.Message, "ProgramTabs"); }
            };
            menu.Items.Add(autostartItem);
            installItem = new ToolStripMenuItem("Installeren voor deze gebruiker…");
            installItem.Click += delegate { Install(); };
            menu.Items.Add(installItem);
            menu.Items.Add("Controleren op updates", null, delegate { CheckForUpdates(true); });
            menu.Items.Add(new ToolStripMenuItem("Versie " + Updater.CurrentText) { Enabled = false });
            menu.Items.Add("Afsluiten", null, delegate { ExitThread(); });

            var ni = new NotifyIcon { Icon = MakeTrayIcon(), Text = "ProgramTabs", ContextMenuStrip = menu, Visible = true };
            ni.DoubleClick += delegate { GroupAll(); };
            return ni;
        }

        public const string HotkeyHelp =
            "Ctrl+Alt+G\tAlle vensters groeperen (één groep per scherm)\n" +
            "Ctrl+Alt+S\tGesplitst beeld aan/uit (delen naast elkaar met dezelfde tabs)\n" +
            "Ctrl+Alt+T\tActief venster toevoegen aan / losmaken uit groep\n" +
            "Ctrl+Alt+PgDn/PgUp\tVolgende / vorige tab\n" +
            "Ctrl+Alt+U\tAlles losmaken\n\n" +
            "Tabbalk:\n" +
            "  klik = wisselen, × of middelklik = sluiten (rechtsklik → losmaken)\n" +
            "  sleep tab = herschikken, sleep tab naar een ander deel = daar tonen\n" +
            "  sleep tab naar buiten = losmaken\n" +
            "  sleep een venster op een tabbalk = toevoegen\n" +
            "  knop + rechts = nog een deel toevoegen (kloon met dezelfde tabs, kan meermaals)\n" +
            "  knop × rechts = dit deel sluiten\n\n" +
            "Gesplitst beeld: kies je in twee delen hetzelfde venster, dan toont\n" +
            "het andere deel een live spiegelbeeld. Klik erop om daar te werken.\n\n" +
            "FancyZones: sleep het venster van een deel met Shift naar een zone;\n" +
            "tabbalk en venster vullen samen de zone. Elk deel kan in een eigen zone,\n" +
            "ook op een ander scherm.";

        // ================= settings window =================

        public bool AutoAdd
        {
            get { return autoAdd; }
            set { autoAdd = value; if (autoAddItem != null) autoAddItem.Checked = value; }
        }

        public List<PinRule> Pins { get { return pins; } }
        public List<Workspace> Workspaces { get { return workspaces; } }
        public Dictionary<string, Color> ProgramColors { get { return programColors; } }
        public Dictionary<string, TabLabel> ProgramLabels { get { return programLabels; } }

        public void DeleteWorkspace(Workspace ws) { workspaces.Remove(ws); WorkspaceStore.Save(workspaces); }

        public void SetOpenAtStart(Workspace ws, bool value) { ws.OpenAtStart = value; WorkspaceStore.Save(workspaces); }

        public void ForgetProgramLabel(string process)
        {
            programLabels.Remove(process);
            LabelStore.Save(programLabels);
            foreach (TabGroup g in groups) RefreshViews(g, null);
        }


        SettingsForm settingsForm;

        void ShowSettings()
        {
            if (settingsForm != null && !settingsForm.IsDisposed) { settingsForm.Activate(); return; }
            settingsForm = new SettingsForm(this, RestartAfterImport);
            settingsForm.Show();
        }

        /// <summary>Starts a fresh ProgramTabs (it waits for this one to close) so imported settings take effect.</summary>
        void RestartAfterImport()
        {
            try
            {
                var args = new List<string>(Environment.GetCommandLineArgs());
                args.RemoveAt(0);
                if (!args.Contains("--updated")) args.Add("--updated");
                var quoted = new List<string>();
                foreach (string a in args) quoted.Add("\"" + a.Replace("\"", "\\\"") + "\"");
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                    Application.ExecutablePath, string.Join(" ", quoted.ToArray())) { UseShellExecute = false });
                ExitThread();
            }
            catch (Exception ex)
            {
                MessageBox.Show("De instellingen zijn geïmporteerd. Herstart ProgramTabs zelf om ze te gebruiken.\n(" + ex.Message + ")", "ProgramTabs");
            }
        }

        // ================= exclusions & full screen =================

        ToolStripMenuItem neverMenu;
        IntPtr fsWindow; // the foreground window that is currently full screen (tab bars stay out of its way)

        void RebuildNeverMenu()
        {
            neverMenu.DropDownItems.Clear();
            if (WindowUtil.NeverTab.Count == 0)
            {
                neverMenu.DropDownItems.Add(new ToolStripMenuItem("Geen. Rechtsklik op een tab → 'Nooit als tab tonen'.") { Enabled = false });
                return;
            }
            var names = new List<string>(WindowUtil.NeverTab);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string n in names)
            {
                string proc = n;
                neverMenu.DropDownItems.Add(proc + " weer als tab tonen", null, delegate { AllowProgram(proc); });
            }
        }

        /// <summary>Never show this program's windows as tabs: detaches its open windows and remembers the choice.</summary>
        public void NeverTabProgram(string process)
        {
            if (string.IsNullOrEmpty(process)) return;
            WindowUtil.NeverTab.Add(process);
            NeverTabStore.Save(WindowUtil.NeverTab);
            Log.Write("never tab: " + process);
            foreach (TabGroup g in groups.ToArray())
                foreach (IntPtr h in g.Windows.ToArray())
                {
                    if (pinned.ContainsKey(h)) continue;
                    if (!string.Equals(WindowUtil.GetProcessName(WindowUtil.GetPid(h)), process, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!groups.Contains(g)) break;
                    RemoveFromGroup(g, h);
                    userDetached.Add(h);
                }
            tray.ShowBalloonTip(3000, "ProgramTabs", process + " wordt niet meer als tab getoond. Terugzetten kan via het pictogram bij de klok.", ToolTipIcon.Info);
        }

        public void AllowProgram(string process)
        {
            WindowUtil.NeverTab.Remove(process);
            NeverTabStore.Save(WindowUtil.NeverTab);
            Log.Write("allow tab: " + process);
        }

        /// <summary>Tracks full-screen windows (presentation, shared screen, video). While one is in front
        /// the tab bars on its monitor are hidden and its window is left alone; afterwards the tab is
        /// placed back in its group.</summary>
        void UpdateFullscreen(IntPtr hwnd, bool foregroundEvent)
        {
            if (WindowUtil.IsFullscreen(hwnd) && Native.IsWindowVisible(hwnd))
            {
                if (fsWindow == hwnd) return;
                fsWindow = hwnd;
                Log.Write("fullscreen start: " + WindowUtil.GetTitle(hwnd));
                foreach (TabGroup g in groups.ToArray()) RefreshViews(g, null);
                return;
            }
            if (fsWindow == IntPtr.Zero || !(hwnd == fsWindow || foregroundEvent)) return;
            IntPtr old = fsWindow;
            fsWindow = IntPtr.Zero;
            Log.Write("fullscreen end");
            TabGroup og = FindGroup(old);
            if (og != null && Native.IsWindow(old) && !WindowUtil.IsFullscreen(old))
            {
                View ov = og.PlacedIn[old];
                if (ov.Active == old && !Native.IsIconic(old)) Place(ov, old, true);
            }
            foreach (TabGroup g in groups.ToArray()) RefreshViews(g, null);
        }

        bool FullscreenOnMonitorOf(RECT r)
        {
            if (fsWindow == IntPtr.Zero) return false;
            if (!Native.IsWindow(fsWindow)) { fsWindow = IntPtr.Zero; return false; }
            return WindowUtil.GetMonitorHandle(WindowUtil.GetFrame(fsWindow)) == WindowUtil.GetMonitorHandle(r);
        }

        // ================= updates & install =================

        ToolStripMenuItem installItem;
        Control invoker;              // to get back on the UI thread after background work
        Timer updateTimer;
        Updater.Release pendingRelease;
        bool updateBusy;

        void StartUpdateChecks()
        {
            invoker = new Control();
            invoker.CreateControl();
            IntPtr unused = invoker.Handle;
            tray.BalloonTipClicked += delegate { if (pendingRelease != null) AskAndUpdate(pendingRelease); };
            // First check shortly after start, then once a day.
            updateTimer = new Timer { Interval = 60 * 1000 };
            updateTimer.Tick += delegate
            {
                updateTimer.Interval = 24 * 60 * 60 * 1000;
                CheckForUpdates(false);
            };
            updateTimer.Start();
        }

        /// <summary>Checks GitHub in the background. manual = also report "up to date" / errors.</summary>
        public void CheckForUpdates(bool manual)
        {
            if (updateBusy) return;
            updateBusy = true;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                Updater.Release r = Updater.GetLatest();
                invoker.BeginInvoke((MethodInvoker)delegate
                {
                    updateBusy = false;
                    if (Updater.IsNewer(r))
                    {
                        pendingRelease = r;
                        if (manual) AskAndUpdate(r);
                        else tray.ShowBalloonTip(8000, "ProgramTabs " + r.Version.ToString(3) + " is beschikbaar",
                            "Klik hier om bij te werken (je hebt " + Updater.CurrentText + ").", ToolTipIcon.Info);
                    }
                    else if (manual)
                    {
                        MessageBox.Show(r == null
                            ? "Kon niet controleren op updates (geen internet of GitHub niet bereikbaar)."
                            : "Je hebt de nieuwste versie (" + Updater.CurrentText + ").", "ProgramTabs");
                    }
                });
            });
        }

        void AskAndUpdate(Updater.Release r)
        {
            string notes = string.IsNullOrEmpty(r.Notes) ? "" : "\n\nWat is er nieuw:\n" + (r.Notes.Length > 600 ? r.Notes.Substring(0, 600) + "…" : r.Notes);
            if (MessageBox.Show("Versie " + r.Version.ToString(3) + " is beschikbaar (je hebt " + Updater.CurrentText + ")." + notes +
                    "\n\nNu bijwerken? ProgramTabs herstart even; je vensters blijven gewoon open.",
                    "ProgramTabs bijwerken", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            updateBusy = true;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                string file = null; Exception error = null;
                try { file = Updater.Download(r); } catch (Exception ex) { error = ex; }
                invoker.BeginInvoke((MethodInvoker)delegate
                {
                    updateBusy = false;
                    if (error != null) { MessageBox.Show("Bijwerken mislukt: " + error.Message, "ProgramTabs"); return; }
                    try
                    {
                        Updater.ApplyAndRestart(file);
                        ExitThread();
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("Bijwerken mislukt: " + ex.Message +
                            "\n\nStaat ProgramTabs in een map waar je niet mag schrijven? Gebruik dan 'Installeren voor deze gebruiker'.", "ProgramTabs");
                    }
                });
            });
        }

        public void Install()
        {
            if (MessageBox.Show("ProgramTabs wordt gekopieerd naar\n" + Updater.InstallDir +
                    "\nen start voortaan automatisch met Windows. Updates werken dan zonder admin-rechten.\n\nDoorgaan?",
                    "ProgramTabs installeren", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            try
            {
                Updater.InstallAndRestart();
                ExitThread();
            }
            catch (Exception ex) { MessageBox.Show("Installeren mislukt: " + ex.Message, "ProgramTabs"); }
        }

        static Icon MakeTrayIcon()
        {
            using (var bmp = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    using (var b1 = new SolidBrush(Color.FromArgb(0x4C, 0xC2, 0xFF)))
                    using (var b2 = new SolidBrush(Color.FromArgb(0x9A, 0xA3, 0xAF)))
                    using (var b3 = new SolidBrush(Color.White))
                    {
                        g.FillRectangle(b1, 2, 4, 12, 7);
                        g.FillRectangle(b2, 16, 6, 12, 5);
                        g.FillRectangle(b1, 2, 11, 28, 18);
                        g.FillRectangle(b3, 5, 14, 22, 12);
                    }
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        protected override void ExitThreadCore()
        {
            foreach (IntPtr h in hooks) if (h != IntPtr.Zero) Native.UnhookWinEvent(h);
            hooks.Clear();
            hotkeys.Dispose();
            foreach (TabGroup g in groups.ToArray()) DisposeGroup(g);
            tray.Visible = false;
            tray.Dispose();
            Log.Write("exit");
            base.ExitThreadCore();
        }

        // ================= queries =================

        public Bitmap GetIcon(IntPtr h)
        {
            Bitmap b;
            DateTime tried;
            // A new window often sets its icon a moment after it appears: retry a missing icon every 3 s.
            if (!icons.TryGetValue(h, out b) ||
                (b == null && (!iconTried.TryGetValue(h, out tried) || (DateTime.Now - tried).TotalSeconds > 3)))
            {
                b = WindowUtil.GetIcon(h);
                icons[h] = b;
                iconTried[h] = DateTime.Now;
            }
            return b;
        }

        readonly Dictionary<IntPtr, DateTime> iconTried = new Dictionary<IntPtr, DateTime>();

        public TabGroup FindGroup(IntPtr h)
        {
            foreach (TabGroup g in groups) if (g.PlacedIn.ContainsKey(h)) return g;
            return null;
        }

        /// <summary>True when the view shows a live mirror because its tab is physically in the other view.</summary>
        public bool IsMirrored(View v)
        {
            View p;
            return v.Active != IntPtr.Zero && v.Group.PlacedIn.TryGetValue(v.Active, out p) && p != v;
        }

        /// <summary>True when h is the active tab of another view of the same group.</summary>
        public bool IsActiveElsewhere(View v, IntPtr h)
        {
            foreach (View o in v.Group.Views) if (o != v && o.Active == h) return true;
            return false;
        }

        public View ViewAtStrip(POINT p)
        {
            foreach (TabGroup g in groups)
                foreach (View v in g.Views)
                {
                    RECT r = v.StripRect;
                    int extra = (int)(8 * v.Scale);
                    if (v.StripVisible && p.X >= r.Left && p.X < r.Right && p.Y >= r.Top - extra && p.Y < r.Bottom + extra)
                        return v;
                }
            return null;
        }

        bool Alive(View v) { return v != null && groups.Contains(v.Group) && v.Group.Views.Contains(v); }

        // ================= pinned tabs =================

        public bool IsPinned(IntPtr h) { return pinned.ContainsKey(h); }

        // ================= tab names / icon-only =================

        // Three levels, most specific first:
        //   1. pinned tab   -> stored in its PinRule (pinned.txt)
        //   2. this window  -> in memory, until the window closes
        //   3. this program -> labels.txt, applies to every window of that program, also in the future
        readonly Dictionary<IntPtr, TabLabel> labels = new Dictionary<IntPtr, TabLabel>();
        readonly Dictionary<string, TabLabel> programLabels = LabelStore.Load();

        public string ProcessOf(TabItem it)
        {
            return it.Pin != null ? it.Pin.ProcessName : WindowUtil.GetProcessName(WindowUtil.GetPid(it.Hwnd));
        }

        public string FriendlyNameOf(TabItem it)
        {
            string path = it.Pin != null ? it.Pin.ExePath : WindowUtil.GetProcessPath(WindowUtil.GetPid(it.Hwnd));
            return WindowUtil.GetFriendlyName(ProcessOf(it), path);
        }

        // ---- accent color per program (colors.txt) ----

        readonly Dictionary<string, Color> programColors = ColorStore.Load();

        public static readonly Color[] Palette =
        {
            Color.FromArgb(0xE5, 0x48, 0x4D), Color.FromArgb(0xF5, 0xA5, 0x24), Color.FromArgb(0xE8, 0xC8, 0x3A),
            Color.FromArgb(0x3F, 0xB9, 0x50), Color.FromArgb(0x2B, 0xC4, 0xB0), Color.FromArgb(0x4C, 0x9A, 0xFF),
            Color.FromArgb(0xA3, 0x71, 0xF7), Color.FromArgb(0xF0, 0x62, 0xA4)
        };

        /// <summary>The accent color chosen for this tab's program, or null.</summary>
        public Color? GetProgramColor(TabItem it)
        {
            Color c;
            return programColors.TryGetValue(ProcessOf(it), out c) ? (Color?)c : null;
        }

        public void SetProgramColor(TabItem it, Color? color)
        {
            SetColorFor(ProcessOf(it), color);
        }

        public void SetColorFor(string proc, Color? color)
        {
            if (proc.Length == 0) return;
            if (color.HasValue) programColors[proc] = color.Value; else programColors.Remove(proc);
            ColorStore.Save(programColors);
            foreach (TabGroup g in groups) foreach (View v in g.Views) v.Strip.Invalidate();
        }

        /// <summary>The label for this tab only (pin or window level), or null.</summary>
        TabLabel OwnLabel(TabItem it)
        {
            if (it.Pin != null)
                return it.Pin.CustomName != null || it.Pin.IconOnly ? new TabLabel { Name = it.Pin.CustomName, IconOnly = it.Pin.IconOnly } : null;
            TabLabel l;
            return labels.TryGetValue(it.Hwnd, out l) ? l : null;
        }

        public TabLabel GetProgramLabel(TabItem it)
        {
            TabLabel l;
            return programLabels.TryGetValue(ProcessOf(it), out l) ? l : null;
        }

        public bool HasOwnLabel(TabItem it) { return OwnLabel(it) != null; }

        TabLabel EffectiveLabel(TabItem it) { return OwnLabel(it) ?? GetProgramLabel(it); }

        /// <summary>User-chosen tab name, or null for the default (window title).</summary>
        public string GetCustomName(TabItem it)
        {
            TabLabel l = EffectiveLabel(it);
            return l != null ? l.Name : null;
        }

        public bool IsIconOnly(TabItem it)
        {
            TabLabel l = EffectiveLabel(it);
            return l != null && l.IconOnly;
        }

        /// <summary>Name/icon-only for every window of this tab's program, now and in the future.
        /// Clears this tab's own label so the program label becomes visible.</summary>
        public void SetProgramLabel(TabItem it, string name, bool iconOnly)
        {
            if (name != null && name.Trim().Length == 0) name = null;
            string proc = ProcessOf(it);
            if (proc.Length == 0) return;
            if (name == null && !iconOnly) programLabels.Remove(proc);
            else programLabels[proc] = new TabLabel { Name = name, IconOnly = iconOnly };
            LabelStore.Save(programLabels);
            SetLabel(it, null, false);
        }

        /// <summary>Sets name (null = default) and icon-only for this tab only. Persisted for pinned tabs.</summary>
        public void SetLabel(TabItem it, string name, bool iconOnly)
        {
            if (name != null && name.Trim().Length == 0) name = null;
            if (it.Pin != null)
            {
                it.Pin.CustomName = name;
                it.Pin.IconOnly = iconOnly;
                PinStore.Save(pins);
            }
            else if (name == null && !iconOnly) labels.Remove(it.Hwnd);
            else labels[it.Hwnd] = new TabLabel { Name = name, IconOnly = iconOnly };
            foreach (TabGroup g in groups) RefreshViews(g, null);
        }

        /// <summary>The tabs a strip shows: pinned ones first (open or closed "ghosts"), then the rest.
        /// Closed pinned tabs are shown in the first group only.</summary>
        public List<TabItem> GetTabItems(TabGroup g)
        {
            var items = new List<TabItem>();
            bool primary = groups.Count > 0 && groups[0] == g;
            foreach (PinRule r in pins)
            {
                IntPtr open = WindowForRule(r);
                if (open != IntPtr.Zero) { if (g.PlacedIn.ContainsKey(open)) items.Add(new TabItem { Hwnd = open, Pin = r }); }
                else if (primary) items.Add(new TabItem { Pin = r });
            }
            foreach (IntPtr h in g.Windows)
                if (!pinned.ContainsKey(h)) items.Add(new TabItem { Hwnd = h });
            return items;
        }

        IntPtr WindowForRule(PinRule r)
        {
            foreach (KeyValuePair<IntPtr, PinRule> kv in pinned) if (kv.Value == r) return kv.Key;
            return IntPtr.Zero;
        }

        PinRule UnclaimedRuleFor(IntPtr h)
        {
            foreach (PinRule r in pins)
                if (WindowForRule(r) == IntPtr.Zero && r.Matches(h)) return r;
            return null;
        }

        /// <summary>Marks h as pinned if it matches a remembered pin that has no open window yet.</summary>
        void ClaimPin(IntPtr h)
        {
            if (pinned.ContainsKey(h)) return;
            PinRule r = UnclaimedRuleFor(h);
            if (r != null) { pinned[h] = r; Log.Write("pin claimed: " + r.Display); }
        }

        public void Pin(IntPtr h)
        {
            TabGroup g = FindGroup(h);
            if (g == null || pinned.ContainsKey(h)) return;
            PinRule r = PinRule.FromWindow(h);
            pins.RemoveAll(delegate(PinRule o)
            {
                return WindowForRule(o) == IntPtr.Zero &&
                       string.Equals(o.ProcessName, r.ProcessName, StringComparison.OrdinalIgnoreCase) &&
                       string.Equals(o.TitleKey, r.TitleKey, StringComparison.OrdinalIgnoreCase);
            });
            TabLabel l;
            if (labels.TryGetValue(h, out l)) { r.CustomName = l.Name; r.IconOnly = l.IconOnly; labels.Remove(h); }
            pins.Add(r);
            pinned[h] = r;
            PinStore.Save(pins);
            SortPinnedFirst(g);
            RefreshViews(g, null);
        }

        /// <summary>The open, non-pinned windows of a program in this group (pinned tabs are protected).</summary>
        public List<IntPtr> WindowsOfProgram(TabGroup g, string process)
        {
            var list = new List<IntPtr>();
            if (string.IsNullOrEmpty(process)) return list;
            foreach (IntPtr h in g.Windows)
                if (!pinned.ContainsKey(h) &&
                    string.Equals(WindowUtil.GetProcessName(WindowUtil.GetPid(h)), process, StringComparison.OrdinalIgnoreCase))
                    list.Add(h);
            return list;
        }

        /// <summary>Asks every non-pinned window of the program to close, like its own close button
        /// (so the program still asks about unsaved work).</summary>
        public void CloseAllOfProgram(TabGroup g, string process)
        {
            List<IntPtr> wins = WindowsOfProgram(g, process);
            Log.Write("close all of " + process + ": " + wins.Count);
            foreach (IntPtr h in wins) WindowUtil.Close(h);
        }

        /// <summary>The open, non-pinned tabs other than h; with rightOnly just those after it in the bar.</summary>
        public List<IntPtr> OtherTabs(TabGroup g, IntPtr h, bool rightOnly)
        {
            var list = new List<IntPtr>();
            bool after = false;
            foreach (TabItem it in GetTabItems(g))
            {
                if (it.Hwnd == h) { after = true; continue; }
                if (!it.IsGhost && !it.IsPinned && (after || !rightOnly)) list.Add(it.Hwnd);
            }
            return list;
        }

        /// <summary>Shows tab h and asks those windows to close (they still ask about unsaved work).</summary>
        public void CloseTabs(View v, IntPtr h, List<IntPtr> others)
        {
            Log.Write("close other tabs: " + others.Count);
            ActivateInView(v, h, true);
            foreach (IntPtr w in others) WindowUtil.Close(w);
        }

        public void SetPinCommand(PinRule r, string exe, string args)
        {
            r.ExePath = exe;
            r.Args = args;
            PinStore.Save(pins);
        }

        public void Unpin(PinRule r)
        {
            pins.Remove(r);
            IntPtr h = WindowForRule(r);
            if (h != IntPtr.Zero)
            {
                pinned.Remove(h);
                if (r.CustomName != null || r.IconOnly) labels[h] = new TabLabel { Name = r.CustomName, IconOnly = r.IconOnly };
            }
            PinStore.Save(pins);
            foreach (TabGroup g in groups) RefreshViews(g, null);
        }

        /// <summary>Starts the program of a closed pinned tab; its new window lands in view v.</summary>
        public void Reopen(View v, PinRule r)
        {
            string error = TryStart(v, r);
            if (error != null) MessageBox.Show(error, "ProgramTabs");
        }

        /// <summary>Starts the program of a rule; its new window lands in view v. Returns null on
        /// success, otherwise a message saying what went wrong.</summary>
        string TryStart(View v, PinRule r)
        {
            // Store apps (WhatsApp, Claude, …) can't be started from their exe: use their app ID.
            if (PackagedApps.IsPackagedPath(r.ExePath))
            {
                reopenTarget = v;
                try
                {
                    if (PackagedApps.TryStart(r.ExePath)) return null;
                }
                catch (Exception ex) { Log.Write("packaged start: " + ex.Message); }
                return "Deze Store-app kon niet gestart worden. Is ze nog geïnstalleerd?\n" + r.ExePath;
            }
            if (r.ExePath.Length == 0 || !System.IO.File.Exists(r.ExePath))
                return "Het programma is niet gevonden:\n" + r.ExePath;
            reopenTarget = v;
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(r.ExePath, r.Args) { UseShellExecute = true });
                Log.Write("reopen " + r.Display);
                return null;
            }
            catch (Exception ex) { return "Openen mislukt: " + ex.Message; }
        }

        // ================= workspaces =================

        readonly List<Workspace> workspaces = WorkspaceStore.Load();
        ToolStripMenuItem workspaceMenu;

        static PinRule CloneRule(PinRule p)
        {
            return new PinRule { ProcessName = p.ProcessName, TitleKey = p.TitleKey, ExePath = p.ExePath, Args = p.Args,
                CustomName = p.CustomName, IconOnly = p.IconOnly };
        }

        static bool SameEntry(PinRule a, PinRule b)
        {
            return string.Equals(a.ProcessName, b.ProcessName, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(a.TitleKey, b.TitleKey, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(a.Args, b.Args, StringComparison.OrdinalIgnoreCase);
        }

        void RebuildWorkspaceMenu()
        {
            workspaceMenu.DropDownItems.Clear();
            foreach (Workspace w in workspaces.ToArray())
            {
                Workspace ws = w;
                workspaceMenu.DropDownItems.Add(ws.Name + " openen (" + ws.Entries.Count + ")", null, delegate { OpenWorkspace(ws); });
            }
            if (workspaces.Count > 0) workspaceMenu.DropDownItems.Add(new ToolStripSeparator());
            workspaceMenu.DropDownItems.Add("Huidige indeling opslaan als…", null, delegate { SaveWorkspaceDialog(); });
            if (workspaces.Count == 0) return;
            var startMenu = new ToolStripMenuItem("Openen bij het starten");
            var deleteMenu = new ToolStripMenuItem("Verwijderen");
            foreach (Workspace w in workspaces.ToArray())
            {
                Workspace ws = w;
                var item = new ToolStripMenuItem(ws.Name) { Checked = ws.OpenAtStart };
                item.Click += delegate { ws.OpenAtStart = !ws.OpenAtStart; WorkspaceStore.Save(workspaces); };
                startMenu.DropDownItems.Add(item);
                deleteMenu.DropDownItems.Add(ws.Name, null, delegate { workspaces.Remove(ws); WorkspaceStore.Save(workspaces); });
            }
            workspaceMenu.DropDownItems.Add(startMenu);
            workspaceMenu.DropDownItems.Add(deleteMenu);
        }

        public void SaveWorkspaceDialog()
        {
            int windows = 0;
            foreach (TabGroup g in groups) windows += g.Windows.Count;
            if (windows == 0 && pins.Count == 0)
            {
                MessageBox.Show("Er zijn geen getabde vensters om op te slaan. Groepeer eerst vensters (Ctrl+Alt+G).", "ProgramTabs");
                return;
            }
            using (var dlg = new NameDialog("Werkruimte opslaan",
                "Naam voor deze werkruimte. Een bestaande werkruimte met dezelfde naam wordt vervangen.", ""))
            {
                if (dlg.ShowDialog() != DialogResult.OK || dlg.ResultName.Length == 0) return;
                SaveWorkspace(dlg.ResultName);
            }
        }

        /// <summary>Stores the open tabs (and closed pinned tabs) and the number of split parts under a name.</summary>
        void SaveWorkspace(string name)
        {
            var ws = new Workspace { Name = name, SplitCount = groups.Count > 0 ? groups[0].Views.Count : 1 };
            foreach (TabGroup g in groups)
                foreach (IntPtr h in g.Windows)
                {
                    PinRule p;
                    bool isPin = pinned.TryGetValue(h, out p);
                    PinRule r = isPin ? CloneRule(p) : PinRule.FromWindow(h);
                    if (r.ProcessName.Length == 0 || ws.Entries.Exists(delegate(WorkspaceEntry e) { return SameEntry(e.Rule, r); })) continue;
                    ws.Entries.Add(new WorkspaceEntry { Rule = r, Pinned = isPin });
                }
            foreach (PinRule p in pins)
                if (WindowForRule(p) == IntPtr.Zero && !ws.Entries.Exists(delegate(WorkspaceEntry e) { return SameEntry(e.Rule, p); }))
                    ws.Entries.Add(new WorkspaceEntry { Rule = CloneRule(p), Pinned = true });
            int at = workspaces.FindIndex(delegate(Workspace o) { return string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase); });
            if (at >= 0) { ws.OpenAtStart = workspaces[at].OpenAtStart; workspaces[at] = ws; }
            else workspaces.Add(ws);
            WorkspaceStore.Save(workspaces);
            Log.Write("workspace saved: " + name + " (" + ws.Entries.Count + " entries, " + ws.SplitCount + " parts)");
            tray.ShowBalloonTip(3000, "ProgramTabs", "Werkruimte '" + name + "' opgeslagen (" + ws.Entries.Count + " tabs).", ToolTipIcon.Info);
        }

        /// <summary>Brings the workspace up: windows that are already open are added as tabs, missing
        /// programs are started, pinned tabs are restored and the split is applied.</summary>
        public void OpenWorkspace(Workspace ws)
        {
            Log.Write("open workspace: " + ws.Name);
            autoAdd = true;
            if (autoAddItem != null) autoAddItem.Checked = true;

            // Pinned entries become pinned tabs again.
            bool pinsChanged = false;
            foreach (WorkspaceEntry e in ws.Entries)
                if (e.Pinned && !pins.Exists(delegate(PinRule o) { return SameEntry(o, e.Rule); }))
                {
                    pins.Add(CloneRule(e.Rule));
                    pinsChanged = true;
                }
            if (pinsChanged) PinStore.Save(pins);

            View target = groups.Count > 0 ? groups[0].Views[0] : null;
            if (target == null)
            {
                System.Drawing.Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                target = NewGroup(WorkAreaBounds(new RECT(wa.Left, wa.Top, wa.Right, wa.Bottom)));
            }

            List<IntPtr> open = WindowUtil.EnumTabbable();
            var used = new HashSet<IntPtr>();
            var failed = new List<string>();
            foreach (WorkspaceEntry e in ws.Entries)
            {
                // An entry without start arguments is satisfied by any window of its program
                // (starting Word again would only open a blank document); one with arguments
                // (a web page, a folder) needs the matching window.
                IntPtr found = IntPtr.Zero;
                foreach (IntPtr h in open)
                {
                    if (used.Contains(h)) continue;
                    if (!string.Equals(WindowUtil.GetProcessName(WindowUtil.GetPid(h)), e.Rule.ProcessName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (e.Rule.Args.Length > 0 && !e.Rule.Matches(h)) continue;
                    found = h;
                    break;
                }
                if (found != IntPtr.Zero)
                {
                    used.Add(found);
                    if (FindGroup(found) == null) { userDetached.Remove(found); AddToGroup(target, found, false); }
                    continue;
                }
                string error = TryStart(target, e.Rule);
                if (error != null) { Log.Write("workspace start failed: " + e.Rule.Display + ": " + error); failed.Add(e.Rule.Display); }
            }
            foreach (TabGroup g in groups.ToArray()) RefreshViews(g, null);

            if (ws.SplitCount > 1)
            {
                TabGroup sg = target.Group;
                int n = ws.SplitCount;
                // The started programs need a moment to show their windows.
                Later(3000, delegate { if (groups.Contains(sg) && !sg.IsSplit) SplitInto(sg, n); });
            }
            if (failed.Count > 0)
                MessageBox.Show("Deze programma's konden niet gestart worden:\n" + string.Join("\n", failed.ToArray()), "ProgramTabs");
        }

        // ---- remembered icons of pinned tabs (so a closed tab keeps its real logo) ----

        readonly HashSet<PinRule> iconSaved = new HashSet<PinRule>();
        readonly Dictionary<string, Bitmap> savedIcons = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);

        static string IconFileFor(PinRule r)
        {
            string name = r.ProcessName + "_" + r.TitleKey;
            foreach (char c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return System.IO.Path.Combine(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(PinStore.FilePath), "icons"), name + ".png");
        }

        /// <summary>Saves the icon of an open pinned window to disk (once per session).</summary>
        public void RememberPinIcon(IntPtr h)
        {
            PinRule r;
            if (!pinned.TryGetValue(h, out r) || iconSaved.Contains(r)) return;
            Bitmap b = GetIcon(h);
            if (b == null) return;
            try
            {
                string file = IconFileFor(r);
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file));
                b.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                iconSaved.Add(r);
                Bitmap old;
                if (savedIcons.TryGetValue(file, out old)) { if (old != null) old.Dispose(); savedIcons.Remove(file); }
            }
            catch (Exception ex) { Log.Write("save icon: " + ex.Message); }
        }

        /// <summary>Icon for a closed pinned tab: the remembered logo, else the program file's icon.</summary>
        public Bitmap GetPinIcon(PinRule r)
        {
            string file = IconFileFor(r);
            Bitmap b;
            if (!savedIcons.TryGetValue(file, out b))
            {
                b = null;
                try
                {
                    if (System.IO.File.Exists(file))
                        using (var ms = new System.IO.MemoryStream(System.IO.File.ReadAllBytes(file)))
                            b = new Bitmap(ms);
                    else if (PackagedApps.IsPackagedPath(r.ExePath))
                    {
                        // Store app never seen open: ask Windows for its Start-menu logo and remember it.
                        b = PackagedApps.GetLogo(r.ExePath, 32);
                        if (b != null)
                        {
                            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file));
                            b.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                        }
                    }
                }
                catch (Exception ex) { Log.Write("pin icon: " + ex.Message); }
                savedIcons[file] = b;
            }
            return b ?? GetExeIcon(r.ExePath);
        }

        public Bitmap GetExeIcon(string path)
        {
            Bitmap b;
            if (exeIcons.TryGetValue(path, out b)) return b;
            b = null;
            try
            {
                if (System.IO.File.Exists(path))
                    using (Icon ic = Icon.ExtractAssociatedIcon(path)) if (ic != null) b = ic.ToBitmap();
            }
            catch (Exception) { }
            exeIcons[path] = b;
            return b;
        }

        /// <summary>Keeps g.Windows ordered: pinned windows (in pin order) first.</summary>
        void SortPinnedFirst(TabGroup g)
        {
            var first = new List<IntPtr>();
            foreach (PinRule r in pins)
            {
                IntPtr h = WindowForRule(r);
                if (h != IntPtr.Zero && g.PlacedIn.ContainsKey(h)) first.Add(h);
            }
            var rest = new List<IntPtr>();
            foreach (IntPtr h in g.Windows) if (!first.Contains(h)) rest.Add(h);
            g.Windows.Clear();
            g.Windows.AddRange(first);
            g.Windows.AddRange(rest);
        }

        /// <summary>A window that was just appended goes next to the other tabs of its program (pinned tabs
        /// stay out of it). Tabs the user has dragged elsewhere are not touched.</summary>
        void KeepWithSameProgram(TabGroup g, IntPtr h)
        {
            if (pinned.ContainsKey(h)) return;
            int self = g.Windows.IndexOf(h);
            if (self < 0) return;
            string proc = WindowUtil.GetProcessName(WindowUtil.GetPid(h));
            if (proc.Length == 0) return;
            int last = -1;
            for (int i = 0; i < g.Windows.Count; i++)
            {
                IntPtr w = g.Windows[i];
                if (w == h || pinned.ContainsKey(w)) continue;
                if (string.Equals(WindowUtil.GetProcessName(WindowUtil.GetPid(w)), proc, StringComparison.OrdinalIgnoreCase)) last = i;
            }
            if (last < 0 || last + 1 >= self) return;
            g.Windows.RemoveAt(self);
            g.Windows.Insert(last + 1, h);
        }

        void PinnedRefusal()
        {
            tray.ShowBalloonTip(3000, "ProgramTabs",
                "Deze tab is vastgezet. Rechtsklik op de tab → 'Niet meer vastzetten' om hem los te maken.", ToolTipIcon.Info);
        }

        // ================= grouping =================

        /// <summary>Groups every tabbable window: one group per monitor, filling the work area.</summary>
        public void GroupAll()
        {
            List<IntPtr> wins = WindowUtil.EnumTabbable(); // z-order: top first
            var perMonitor = new Dictionary<IntPtr, View>();
            foreach (TabGroup g in groups)
            {
                IntPtr m = WindowUtil.GetMonitorHandle(g.Views[0].Bounds);
                if (!perMonitor.ContainsKey(m)) perMonitor[m] = g.Views[0];
            }
            var touched = new List<View>();
            foreach (IntPtr h in wins)
            {
                if (FindGroup(h) != null) continue;
                userDetached.Remove(h);
                RECT f = WindowUtil.GetRestoredRect(h);
                IntPtr mon = WindowUtil.GetMonitorHandle(f);
                View v;
                if (Options.SameProgramOnly)
                {
                    v = SameProgramView(h, mon);
                    // A program with just one window is left as it is.
                    if (v == null)
                    {
                        if (!wins.Exists(delegate(IntPtr o) { return o != h && FindGroup(o) == null && SameProgramOn(o, h, mon); }))
                            continue;
                        v = NewGroup(Normalize(f));
                    }
                }
                else if (!perMonitor.TryGetValue(mon, out v))
                {
                    v = NewGroup(WorkAreaBounds(f));
                    perMonitor[mon] = v;
                }
                v.Group.Windows.Add(h);
                v.Group.PlacedIn[h] = v;
                KeepWithSameProgram(v.Group, h);
                ClaimPin(h);
                if (v.Active == IntPtr.Zero) v.Active = h;
                if (!touched.Contains(v)) touched.Add(v);
            }
            foreach (View v in touched)
            {
                SortPinnedFirst(v.Group);
                foreach (IntPtr h in v.Group.Windows) if (v.Group.PlacedIn[h] == v) Place(v, h, h == v.Active);
                RefreshViews(v.Group, v);
            }
            autoAdd = true;
            if (autoAddItem != null) autoAddItem.Checked = true;
            Log.Write("GroupAll: " + wins.Count + " windows, " + groups.Count + " groups");
        }

        static string ProgramOf(IntPtr h) { return WindowUtil.GetProcessName(WindowUtil.GetPid(h)); }

        static bool SameProgramOn(IntPtr a, IntPtr b, IntPtr monitor)
        {
            string p = ProgramOf(a);
            return p.Length > 0 && string.Equals(p, ProgramOf(b), StringComparison.OrdinalIgnoreCase) &&
                   WindowUtil.GetMonitorHandle(WindowUtil.GetRestoredRect(a)) == monitor;
        }

        /// <summary>The view on this monitor whose group already has a tab of h's program, or null.</summary>
        View SameProgramView(IntPtr h, IntPtr monitor)
        {
            string p = ProgramOf(h);
            if (p.Length == 0) return null;
            foreach (TabGroup g in groups)
                foreach (IntPtr w in g.Windows)
                    if (string.Equals(ProgramOf(w), p, StringComparison.OrdinalIgnoreCase) &&
                        WindowUtil.GetMonitorHandle(g.PlacedIn[w].Bounds) == monitor)
                        return g.PlacedIn[w];
            return null;
        }

        /// <summary>Automatic adding with "same program only": join that program's group, or start one
        /// together with its other loose window. A lone window is left alone.</summary>
        void AddWithSameProgram(IntPtr h, RECT rect)
        {
            IntPtr mon = WindowUtil.GetMonitorHandle(rect);
            View target = SameProgramView(h, mon);
            if (target == null)
            {
                List<IntPtr> loose = WindowUtil.EnumTabbable().FindAll(delegate(IntPtr o)
                {
                    return o != h && FindGroup(o) == null && !userDetached.Contains(o) && SameProgramOn(o, h, mon);
                });
                if (loose.Count == 0) return;
                target = NewGroup(Normalize(WindowUtil.GetRestoredRect(loose[0])));
                foreach (IntPtr o in loose) AddToGroup(target, o, false);
            }
            AddToGroup(target, h, Native.GetForegroundWindow() == h);
        }

        public void UngroupAll()
        {
            foreach (TabGroup g in groups.ToArray()) Ungroup(g);
            autoAdd = false;
            autoAddItem.Checked = false;
        }

        public void Ungroup(TabGroup g)
        {
            // Cascade the windows slightly so they don't stay hidden behind each other.
            int i = 0;
            foreach (IntPtr h in g.Windows.ToArray())
            {
                userDetached.Add(h);
                View v = g.PlacedIn[h];
                if (h == v.Active) continue;
                i++;
                int step = (int)(32 * v.Scale);
                RECT b = v.Bounds;
                int dx = step * (i % 8);
                var r = new RECT(b.Left + dx, b.Top + dx, b.Right + dx - step * 4, b.Bottom + dx - step * 4);
                if (r.Width < 300) r.Right = r.Left + 300;
                if (r.Height < 200) r.Bottom = r.Top + 200;
                if (!Native.IsIconic(h)) WindowUtil.SetFrame(h, r);
            }
            DisposeGroup(g);
        }

        // ================= split view =================

        public void ToggleSplit(TabGroup g)
        {
            if (!groups.Contains(g)) return;
            if (!g.IsSplit) SplitView(g.Views[0]);
            else while (g.Views.Count > 1) CloseView(g.Views[g.Views.Count - 1]);
        }

        /// <summary>Splits an unsplit group into n equally wide parts.</summary>
        void SplitInto(TabGroup g, int n)
        {
            if (g.IsSplit) return;
            RECT b = g.Views[0].Bounds;
            while (g.Views.Count < n)
            {
                int before = g.Views.Count;
                SplitView(g.Views[before - 1]);
                if (g.Views.Count == before) break; // too narrow
            }
            int count = g.Views.Count;
            for (int i = 0; i < count; i++)
            {
                g.Views[i].Bounds = new RECT(b.Left + b.Width * i / count, b.Top, b.Left + b.Width * (i + 1) / count, b.Bottom);
                SyncView(g.Views[i], true);
            }
        }

        /// <summary>Cuts a view in two side by side. Can be repeated: a group may have any number of
        /// views (e.g. one per FancyZones zone, also spread over several monitors).</summary>
        public void SplitView(View v)
        {
            if (!Alive(v)) return;
            TabGroup g = v.Group;
            RECT b = v.Bounds;
            if (b.Width / 2 < (int)(240 * v.Scale)) return; // too narrow to be useful
            int mid = b.Left + b.Width / 2;
            v.RestoreBounds = null;
            v.Bounds = new RECT(b.Left, b.Top, mid, b.Bottom);
            View nv = NewView(g, new RECT(mid, b.Top, b.Right, b.Bottom));
            g.Views.Remove(nv);
            g.Views.Insert(g.Views.IndexOf(v) + 1, nv);
            // The new part starts with the next tab that isn't shown anywhere yet,
            // or mirrors the same one if there is none.
            IntPtr second = v.Active;
            int n = g.Windows.Count, start = g.Windows.IndexOf(v.Active);
            for (int k = 1; k <= n; k++)
            {
                IntPtr h = g.Windows[(start + k + n) % n];
                bool shown = false;
                foreach (View o in g.Views) if (o.Active == h) shown = true;
                if (!shown) { second = h; g.PlacedIn[h] = nv; break; }
            }
            nv.Active = second;
            SyncView(v, true);
            SyncView(nv, true);
            if (second != v.Active) WindowUtil.Activate(second);
            RefreshViews(g, nv);
            Log.Write("split: " + g.Views.Count + " views");
        }

        /// <summary>Removes one view of a split group. Its windows go to a neighbouring view; a view
        /// that lies exactly next to (or above/below) it grows into the freed space.</summary>
        public void CloseView(View v)
        {
            if (!Alive(v) || v.Group.Views.Count < 2) return;
            TabGroup g = v.Group;
            RECT a = v.Bounds;
            int sh = StripHeight(v.Scale);
            View heir = null;
            foreach (View o in g.Views)
            {
                if (o == v) continue;
                RECT c = o.Bounds;
                bool sameRow = Math.Abs(c.Top - a.Top) <= 2 && Math.Abs(c.Bottom - a.Bottom) <= 2 &&
                               (Math.Abs(c.Right - a.Left) <= 2 || Math.Abs(c.Left - a.Right) <= 2);
                bool sameColumn = Math.Abs(c.Left - a.Left) <= 2 && Math.Abs(c.Right - a.Right) <= 2 &&
                                  (Math.Abs(c.Bottom - (a.Top - sh)) <= 2 || Math.Abs(a.Bottom - (c.Top - sh)) <= 2);
                if (!sameRow && !sameColumn) continue;
                heir = o;
                o.Bounds = new RECT(Math.Min(a.Left, c.Left), Math.Min(a.Top, c.Top), Math.Max(a.Right, c.Right), Math.Max(a.Bottom, c.Bottom));
                o.RestoreBounds = null;
                break;
            }
            int idx = g.Views.IndexOf(v);
            if (heir == null) heir = g.Views[idx > 0 ? idx - 1 : 1]; // e.g. in another zone: keeps its place
            // If the focus was in the closed view, that window stays in front in the heir.
            IntPtr fg = Native.GetForegroundWindow();
            View fgView;
            bool keepFocus = g.PlacedIn.TryGetValue(fg, out fgView) && fgView == v;
            foreach (IntPtr h in g.Windows.ToArray()) if (g.PlacedIn[h] == v) g.PlacedIn[h] = heir;
            if (keepFocus) heir.Active = fg;
            else if (heir.Active == IntPtr.Zero) heir.Active = v.Active;
            bool wasLast = lastView == v;
            DisposeView(v);
            g.Views.Remove(v);
            if (wasLast) lastView = heir;
            SyncView(heir, true);
            RefreshViews(g, heir);
            Log.Write("closed view: " + g.Views.Count + " views left");
        }

        void ToggleSplitForeground()
        {
            TabGroup g = FindGroup(Native.GetForegroundWindow());
            if (g == null && Alive(lastView)) g = lastView.Group;
            if (g != null) ToggleSplit(g);
        }

        // ================= tab operations (used by strips / hotkeys) =================

        /// <summary>Shows window h in view v. If h was physically in the other view it moves here,
        /// and the other view keeps showing it as a live mirror.</summary>
        public void ActivateInView(View v, IntPtr h, bool foreground)
        {
            TabGroup g = v.Group;
            if (!Alive(v) || !g.PlacedIn.ContainsKey(h)) return;
            g.PlacedIn[h] = v;
            v.Active = h;
            lastView = v;
            Place(v, h, true);
            if (foreground) WindowUtil.Activate(h);
            RefreshViews(g, v);
        }

        public void Cycle(View v, int dir)
        {
            List<IntPtr> w = v.Group.Windows;
            if (w.Count < 2) return;
            int i = w.IndexOf(v.Active);
            i = (i + dir + w.Count) % w.Count;
            ActivateInView(v, w[i], true);
        }

        /// <summary>Moves tab h to the position of tab target. Pinned tabs keep their place.</summary>
        public void ReorderTo(TabGroup g, IntPtr h, IntPtr target)
        {
            if (h == target || pinned.ContainsKey(h) || pinned.ContainsKey(target)) return;
            int from = g.Windows.IndexOf(h), to = g.Windows.IndexOf(target);
            if (from < 0 || to < 0) return;
            g.Windows.RemoveAt(from);
            g.Windows.Insert(to, h);
            foreach (View v in g.Views) v.Strip.Invalidate();
        }

        /// <summary>Moves pinned tab 'from' to the position of pinned tab 'to' and remembers the order.</summary>
        public void ReorderPins(PinRule from, PinRule to)
        {
            int a = pins.IndexOf(from), b = pins.IndexOf(to);
            if (a < 0 || b < 0 || a == b) return;
            pins.RemoveAt(a);
            pins.Insert(b, from);
            PinStore.Save(pins);
            foreach (TabGroup g in groups) foreach (View v in g.Views) v.Strip.Invalidate();
        }

        /// <summary>Closes a tab's window like its own close button (the program still asks about unsaved
        /// work). Pinned tabs are protected.</summary>
        public void CloseTab(IntPtr h)
        {
            if (pinned.ContainsKey(h)) { PinnedRefusal(); return; }
            WindowUtil.Close(h);
        }

        public void Detach(View v, IntPtr h, POINT? drop)
        {
            if (pinned.ContainsKey(h)) { PinnedRefusal(); return; }
            float s = v.Scale;
            RemoveFromGroup(v.Group, h);
            userDetached.Add(h);
            RECT f = WindowUtil.GetRestoredRect(h);
            int w = f.Width, ht = f.Height;
            RECT r;
            if (drop.HasValue)
            {
                int x = drop.Value.X - Math.Min(w / 2, (int)(120 * s)), y = drop.Value.Y - (int)(12 * s);
                r = new RECT(x, y, x + w, y + ht);
            }
            else
            {
                int d = (int)(40 * s);
                r = new RECT(f.Left + d, f.Top + d, f.Left + d + Math.Max(300, w - 2 * d), f.Top + d + Math.Max(200, ht - 2 * d));
            }
            if (Native.IsIconic(h)) Native.ShowWindowAsync(h, Native.SW_RESTORE);
            WindowUtil.SetFrame(h, r);
            WindowUtil.Activate(h);
        }

        /// <summary>Drop of a tab or window onto a view's strip.</summary>
        public void MoveToView(IntPtr h, View target)
        {
            TabGroup from = FindGroup(h);
            if (from == target.Group) { ActivateInView(target, h, true); return; }
            if (from != null) RemoveFromGroup(from, h);
            AddToGroup(target, h, true);
        }

        public void ToggleMaximize(View v) { ToggleMaximize(v, v.Bounds); }

        /// <summary>
        /// Lets one view fill the work area below its strip, or puts it back. In split view that is
        /// just this part: the other parts stay where they are, behind it.
        /// </summary>
        void ToggleMaximize(View v, RECT onMonitor)
        {
            RECT work = WorkAreaBounds(onMonitor);
            bool filled = v.Bounds.NearlyEquals(work, 2);
            if (filled && v.RestoreBounds.HasValue)
                v.Bounds = v.RestoreBounds.Value;
            else
            {
                if (!filled) v.RestoreBounds = v.Bounds;
                v.Bounds = work;
            }
            SyncView(v, true);
        }

        // ================= hotkeys =================

        void ToggleForeground()
        {
            IntPtr fg = Native.GetForegroundWindow();
            TabGroup g = FindGroup(fg);
            if (g != null) { Detach(g.PlacedIn[fg], fg, null); return; }
            if (!WindowUtil.IsTabbable(fg)) return;
            userDetached.Remove(fg);
            if (Alive(lastView)) AddToGroup(lastView, fg, true);
            else
            {
                RECT f = WindowUtil.GetFrame(fg);
                View nv = NewGroup(Native.IsZoomed(fg) ? WorkAreaBounds(f) : Normalize(f));
                AddToGroup(nv, fg, true);
            }
        }

        void CycleForeground(int dir)
        {
            IntPtr fg = Native.GetForegroundWindow();
            TabGroup g = FindGroup(fg);
            View v = g != null ? g.PlacedIn[fg] : lastView;
            if (Alive(v)) Cycle(v, dir);
        }

        // ================= group / view internals =================

        View NewGroup(RECT bounds)
        {
            var g = new TabGroup();
            groups.Add(g);
            View v = NewView(g, bounds);
            lastView = v;
            return v;
        }

        View NewView(TabGroup g, RECT bounds)
        {
            var v = new View { Group = g, Bounds = bounds, Scale = WindowUtil.GetScale(bounds) };
            v.Strip = new TabStrip(this, v);
            v.Mirror = new MirrorForm(delegate { if (Alive(v) && v.Active != IntPtr.Zero) ActivateInView(v, v.Active, true); });
            v.SyncTimer = new Timer { Interval = 250 };
            v.SyncTimer.Tick += delegate
            {
                if (v.Dragging) return;
                v.SyncTimer.Stop();
                SyncView(v, false);
            };
            g.Views.Add(v);
            return v;
        }

        void DisposeView(View v)
        {
            if (lastView == v) lastView = null;
            if (highlighted == v) highlighted = null;
            v.SyncTimer.Stop();
            v.SyncTimer.Dispose();
            v.Strip.HideStrip();
            v.Strip.Dispose();
            v.Mirror.HideMirror();
            v.Mirror.Dispose();
        }

        void DisposeGroup(TabGroup g)
        {
            groups.Remove(g);
            foreach (View v in g.Views) DisposeView(v);
            g.Views.Clear();
            g.Windows.Clear();
            g.PlacedIn.Clear();
        }

        void AddToGroup(View v, IntPtr h, bool activate)
        {
            TabGroup g = v.Group;
            if (g.PlacedIn.ContainsKey(h)) { if (activate) ActivateInView(v, h, true); return; }
            TabGroup other = FindGroup(h);
            if (other != null) RemoveFromGroup(other, h);
            pendingNew.Remove(h);
            addedTick[h] = Environment.TickCount;
            g.Windows.Add(h);
            g.PlacedIn[h] = v;
            ClaimPin(h);
            SortPinnedFirst(g);
            KeepWithSameProgram(g, h);
            Log.Write("add window -> group of " + g.Windows.Count + (pinned.ContainsKey(h) ? " (pinned)" : "") +
                      " [" + WindowUtil.GetClass(h) + " | " + WindowUtil.GetTitle(h) + " | style=" +
                      Native.GetWindowLong(h, Native.GWL_STYLE).ToString("X") + "]");
            if (activate || v.Active == IntPtr.Zero) ActivateInView(v, h, activate);
            else { Place(v, h, false); RefreshViews(g, null); }
        }

        void RemoveFromGroup(TabGroup g, IntPtr h)
        {
            int idx = g.Windows.IndexOf(h);
            if (idx < 0) return;
            Log.Write("remove window from group: " + WindowUtil.GetTitle(h));
            View physical = g.PlacedIn[h];
            g.Windows.RemoveAt(idx);
            g.PlacedIn.Remove(h);
            addedTick.Remove(h);
            Bitmap b;
            if (icons.TryGetValue(h, out b)) { if (b != null) b.Dispose(); icons.Remove(h); }
            pinned.Remove(h); // the pin rule stays: the tab remains as a closed "ghost" tab
            if (g.Windows.Count == 0)
            {
                // Keep the group alive while it still has closed pinned tabs to show.
                if (pins.Count > 0 && groups[0] == g)
                {
                    foreach (View v in g.Views) v.Active = IntPtr.Zero;
                    RefreshViews(g, null);
                }
                else DisposeGroup(g);
                return;
            }
            // First the view where h physically was, then the ones that mirrored it.
            var order = new List<View>();
            if (physical.Active == h) order.Add(physical);
            foreach (View v in g.Views) if (v.Active == h && !order.Contains(v)) order.Add(v);
            foreach (View v in order)
            {
                v.Active = PickReplacement(v, idx);
                if (v.Active != IntPtr.Zero && g.PlacedIn[v.Active] == v && !Native.IsIconic(v.Active)) Place(v, v.Active, true);
            }
            RefreshViews(g, null);
        }

        /// <summary>Chooses a new active tab for view v after its tab disappeared.</summary>
        IntPtr PickReplacement(View v, int removedIndex)
        {
            TabGroup g = v.Group;
            IntPtr fg = Native.GetForegroundWindow();
            if (g.PlacedIn.ContainsKey(fg) && g.PlacedIn[fg] == v && !IsActiveElsewhere(v, fg)) return fg;
            int n = g.Windows.Count;
            // 1) a window parked in this view, nearest to the removed tab
            for (int k = 0; k < n; k++)
            {
                IntPtr h = g.Windows[(Math.Min(removedIndex, n - 1) + k) % n];
                if (g.PlacedIn[h] == v && !IsActiveElsewhere(v, h)) return h;
            }
            // 2) a window parked elsewhere that isn't shown there: move it here
            foreach (IntPtr h in g.Windows)
                if (!IsActiveElsewhere(v, h)) { g.PlacedIn[h] = v; return h; }
            // 3) nothing free: mirror whatever the other view shows
            return g.Windows[0];
        }

        /// <summary>Puts a window on its view's rectangle (restoring it from max/min where needed).</summary>
        void Place(View v, IntPtr h, bool isActive)
        {
            if (h == fsWindow) return; // full screen: leave it alone
            bool needsFixup = false;
            if (Native.IsIconic(h))
            {
                if (!isActive) return;
                Native.ShowWindowAsync(h, Native.SW_RESTORE);
                needsFixup = true;
            }
            else if (Native.IsZoomed(h))
            {
                zoomHandled.Add(h); // the zoomed events this restore causes are ours, not a new click
                Native.ShowWindowAsync(h, isActive ? Native.SW_RESTORE : Native.SW_SHOWNOACTIVATE);
                needsFixup = true;
            }
            WindowUtil.SetFrame(h, v.Bounds);
            if (needsFixup)
            {
                // The restore is asynchronous and changes the invisible-border margins; correct once it settled.
                Later(250, delegate
                {
                    View p;
                    if (v.Group.PlacedIn.TryGetValue(h, out p) && p == v && !Native.IsZoomed(h) && !Native.IsIconic(h))
                    {
                        WindowUtil.SetFrame(h, v.Bounds);
                        RefreshViews(v.Group, null);
                    }
                });
            }
        }

        void SyncView(View v, bool includeActive)
        {
            if (!Alive(v)) return;
            RECT nb = Normalize(v.Bounds);
            if (!nb.NearlyEquals(v.Bounds, 0)) { v.Bounds = nb; includeActive = true; }
            v.Scale = WindowUtil.GetScale(v.Bounds);
            foreach (IntPtr h in v.Group.Windows)
            {
                if (v.Group.PlacedIn[h] != v) continue;
                if (h == v.Active && !includeActive) continue;
                Place(v, h, h == v.Active);
            }
            RefreshViews(v.Group, null);
        }

        public void RefreshAll()
        {
            foreach (TabGroup g in groups.ToArray()) RefreshViews(g, null);
        }

        /// <summary>Repositions strips and mirrors of all views of a group; raises the given view.</summary>
        void RefreshViews(TabGroup g, View raise)
        {
            if (!groups.Contains(g)) return;
            foreach (View v in g.Views)
            {
                UpdateStrip(v, v == raise);
                UpdateMirror(v, v == raise);
                v.Strip.Invalidate();
            }
        }

        int StripHeight(float scale) { return (int)Math.Round(34 * scale); }

        void UpdateStrip(View v, bool raise)
        {
            IntPtr a = v.Active;
            bool onlyGhosts = a == IntPtr.Zero && v.Group.Windows.Count == 0 && GetTabItems(v.Group).Count > 0;
            bool hide = FullscreenOnMonitorOf(v.Bounds) ||
                        (!onlyGhosts && (a == IntPtr.Zero || !Native.IsWindow(a) || WindowUtil.IsCloaked(a)));
            if (!hide && !onlyGhosts && !IsMirrored(v)) hide = Native.IsIconic(a) || !Native.IsWindowVisible(a);
            // While a window is being dragged the bar shows again, so it can be dropped on it.
            if (!hide && !onlyGhosts && Options.HideSingleTab && !v.Group.IsSplit && movingWindow == IntPtr.Zero)
                hide = GetTabItems(v.Group).Count == 1;
            if (hide)
            {
                if (v.StripVisible) { v.Strip.HideStrip(); v.StripVisible = false; }
                return;
            }
            int h = StripHeight(v.Scale);
            RECT b = v.Bounds;
            v.StripRect = new RECT(b.Left, b.Top - h, b.Right, b.Top);
            v.Strip.PlaceAt(v.StripRect, raise || !v.StripVisible);
            v.StripVisible = true;
        }

        void UpdateMirror(View v, bool raise)
        {
            if (IsMirrored(v) && v.StripVisible && !Native.IsIconic(v.Active))
            {
                v.Mirror.ShowMirror(v.Active, v.Bounds, raise);
                // Windows doesn't let a background process lift its own window above another app's
                // window, but it may push the other app's windows down: put this half's real windows
                // directly below the mirror.
                foreach (IntPtr h in v.Group.Windows)
                    if (v.Group.PlacedIn[h] == v)
                        Native.SetWindowPos(h, v.Mirror.Handle, 0, 0, 0, 0,
                            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_ASYNCWINDOWPOS);
            }
            else
                v.Mirror.HideMirror();
        }

        /// <summary>Makes sure there is room for the strip above the rectangle, within the work area.</summary>
        RECT Normalize(RECT r)
        {
            RECT work = WindowUtil.GetMonitor(r).rcWork;
            int h = StripHeight(WindowUtil.GetScale(r));
            if (r.Top < work.Top + h) { int dy = work.Top + h - r.Top; r.Top += dy; r.Bottom += dy; }
            if (r.Bottom > work.Bottom) r.Bottom = work.Bottom;
            if (r.Height < 120) r.Top = Math.Max(work.Top + h, r.Bottom - 120);
            return r;
        }

        RECT WorkAreaBounds(RECT anyRectOnMonitor)
        {
            RECT work = WindowUtil.GetMonitor(anyRectOnMonitor).rcWork;
            int h = StripHeight(WindowUtil.GetScale(anyRectOnMonitor));
            return new RECT(work.Left, work.Top + h, work.Right, work.Bottom);
        }

        // ================= new windows =================

        void ProcessPending()
        {
            if (pendingNew.Count == 0) return;
            DateTime now = DateTime.Now;
            foreach (IntPtr h in new List<IntPtr>(pendingNew.Keys))
            {
                // Pinned apps (e.g. Outlook) can take a while before their title is final: wait longer.
                double maxAge = pins.Count > 0 ? 15 : 5;
                if ((now - pendingNew[h]).TotalSeconds > maxAge || !Native.IsWindow(h)) { pendingNew.Remove(h); continue; }
                if (FindGroup(h) != null || userDetached.Contains(h)) { pendingNew.Remove(h); continue; }
                if (!WindowUtil.IsTabbable(h)) continue;
                PinRule rule = UnclaimedRuleFor(h);
                if (rule == null && !autoAdd) continue; // its title may still change into a pinned one
                pendingNew.Remove(h);
                RECT nr = WindowUtil.GetRestoredRect(h);
                if (rule == null && Options.SameProgramOnly) { AddWithSameProgram(h, nr); continue; }
                View target = rule != null && Alive(reopenTarget) ? reopenTarget : null;
                if (target == null && rule != null && groups.Count > 0) target = groups[0].Views[0];
                if (target == null) target = ViewForMonitor(nr);
                if (target == null && Alive(lastView)) target = lastView;
                if (target == null) target = NewGroup(WorkAreaBounds(nr));
                if (rule != null) reopenTarget = null;
                AddToGroup(target, h, rule != null || Native.GetForegroundWindow() == h);
            }
        }

        View ViewForMonitor(RECT r)
        {
            IntPtr m = WindowUtil.GetMonitorHandle(r);
            if (Alive(lastView) && WindowUtil.GetMonitorHandle(lastView.Bounds) == m) return lastView;
            foreach (TabGroup g in groups)
                foreach (View v in g.Views)
                    if (WindowUtil.GetMonitorHandle(v.Bounds) == m) return v;
            return null;
        }

        // ================= WinEvent handling =================

        void OnWinEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (hwnd == IntPtr.Zero || idObject != 0 || idChild != 0) return;
            try { HandleEvent(evt, hwnd); }
            catch (Exception ex) { Log.Write("event error: " + ex); }
        }

        /// <summary>Windows that were zoomed and are being restored by us; see the LOCATIONCHANGE case.</summary>
        readonly HashSet<IntPtr> zoomHandled = new HashSet<IntPtr>();

        /// <summary>The window in front, the one before it, and when that last changed.</summary>
        IntPtr lastFg, prevFg;
        int fgChangedTick;

        /// <summary>Removes a tab whose window closed or hid itself. If the user was in that window,
        /// the replacement tab gets the focus, so Windows doesn't jump to some other program.</summary>
        void RemoveVanished(TabGroup g, IntPtr h)
        {
            View v = g.PlacedIn[h];
            bool shown = v.Active == h;
            // Windows may already have moved the focus on by the time we hear the window is gone.
            bool hadFocus = lastFg == h || (prevFg == h && unchecked(Environment.TickCount - fgChangedTick) < 500);
            RemoveFromGroup(g, h);
            if (!shown || !hadFocus || !Alive(v) || v.Active == IntPtr.Zero) return;
            IntPtr fg = Native.GetForegroundWindow();
            // Leave the focus alone if it is already in this group, or on a window that just opened.
            if (g.PlacedIn.ContainsKey(fg) || pendingNew.ContainsKey(fg)) return;
            ActivateInView(v, v.Active, true);
        }

        void HandleEvent(uint evt, IntPtr hwnd)
        {
            TabGroup g = FindGroup(hwnd);
            View v = g != null ? g.PlacedIn[hwnd] : null;
            switch (evt)
            {
                case Native.EVENT_SYSTEM_FOREGROUND:
                    if (hwnd != lastFg) { prevFg = lastFg; lastFg = hwnd; fgChangedTick = Environment.TickCount; }
                    UpdateFullscreen(hwnd, true);
                    if (v == null) break;
                    lastView = v;
                    if (v.Active != hwnd)
                    {
                        // Activated from the taskbar / Alt+Tab: it becomes the active tab of its view.
                        v.Active = hwnd;
                        if (!Native.IsIconic(hwnd)) Place(v, hwnd, true);
                    }
                    RefreshViews(g, v);
                    break;

                case Native.EVENT_SYSTEM_MOVESIZESTART:
                    movingWindow = hwnd;
                    if (Options.HideSingleTab) RefreshAll();
                    Log.Write("move start: " + WindowUtil.GetTitle(hwnd) + " resizeCursor=" + FancyZones.CursorIsResizing() +
                              " shift=" + ((Native.GetAsyncKeyState(0x10) & 0x8000) != 0));
                    if (v != null)
                    {
                        v.Dragging = true;
                        v.Resizing = FancyZones.CursorIsResizing();
                        v.LastZoneTick = 0; // a new drag may snap into the same zone again
                        RECT s = WindowUtil.GetFrame(hwnd);
                        v.DragWidth = s.Width; v.DragHeight = s.Height;
                    }
                    break;

                case Native.EVENT_SYSTEM_MOVESIZEEND:
                {
                    movingWindow = IntPtr.Zero;
                    SetHighlight(null);
                    if (Options.HideSingleTab) Later(100, delegate { RefreshAll(); });
                    POINT c;
                    Native.GetCursorPos(out c);
                    View target = ViewAtStrip(c);
                    if (v != null)
                    {
                        v.Dragging = false;
                        if (target != null && target != v) { MoveToView(hwnd, target); break; }
                        if (hwnd == v.Active)
                        {
                            RECT e = WindowUtil.GetFrame(hwnd);
                            // FancyZones normally snaps just after this event (handled under LOCATIONCHANGE).
                            // If it was quicker than us, the window already has the zone's size here.
                            bool snapped = !v.Resizing && !Native.IsZoomed(hwnd) && FancyZones.IsStamped(hwnd) &&
                                           (e.Width != v.DragWidth || e.Height != v.DragHeight);
                            if (!snapped || !FitToZone(v, hwnd, e)) { v.Bounds = e; SyncView(v, false); }
                        }
                    }
                    else if (target != null && WindowUtil.IsTabbable(hwnd))
                    {
                        userDetached.Remove(hwnd);
                        AddToGroup(target, hwnd, true);
                    }
                    break;
                }

                case Native.EVENT_SYSTEM_MINIMIZESTART:
                    if (v != null && hwnd == v.Active) { v.Strip.HideStrip(); v.StripVisible = false; }
                    if (g != null) { TabGroup gg = g; Later(400, delegate { RefreshViews(gg, null); }); }
                    break;

                case Native.EVENT_SYSTEM_MINIMIZEEND:
                    if (v != null) ActivateInView(v, hwnd, false);
                    break;

                case Native.EVENT_OBJECT_DESTROY:
                    if (g != null) RemoveVanished(g, hwnd);
                    if (pinned.Remove(hwnd)) foreach (TabGroup og in groups) RefreshViews(og, null);
                    labels.Remove(hwnd);
                    userDetached.Remove(hwnd);
                    pendingNew.Remove(hwnd);
                    zoomHandled.Remove(hwnd);
                    break;

                case Native.EVENT_OBJECT_HIDE:
                    if (g != null && !Native.IsWindowVisible(hwnd)) RemoveVanished(g, hwnd);
                    break;

                case Native.EVENT_OBJECT_SHOW:
                    if (g == null && (autoAdd || pins.Count > 0) && !userDetached.Contains(hwnd)) pendingNew[hwnd] = DateTime.Now;
                    break;

                case Native.EVENT_OBJECT_NAMECHANGE:
                    if (g == null) break;
                    // New windows start with a temporary title ("Nieuw tabblad", "Verkenner") and may have
                    // been added as a normal tab already; once the real title matches a closed pinned tab,
                    // it becomes that pinned tab.
                    if (!pinned.ContainsKey(hwnd) && UnclaimedRuleFor(hwnd) != null)
                    {
                        ClaimPin(hwnd);
                        SortPinnedFirst(g);
                        RefreshViews(g, null);
                    }
                    foreach (View o in g.Views) o.Strip.Invalidate();
                    break;

                case Native.EVENT_OBJECT_CLOAKED:
                case Native.EVENT_OBJECT_UNCLOAKED:
                    if (g != null) RefreshViews(g, null);
                    break;

                case Native.EVENT_OBJECT_LOCATIONCHANGE:
                    if (hwnd == fsWindow || (v != null && hwnd == v.Active)) UpdateFullscreen(hwnd, false);
                    if (hwnd == fsWindow) break;
                    if (movingWindow == hwnd)
                    {
                        POINT c;
                        Native.GetCursorPos(out c);
                        View t = ViewAtStrip(c);
                        SetHighlight(t != v ? t : null);
                    }
                    if (v == null || Native.IsIconic(hwnd)) break;
                    if (hwnd != v.Active)
                    {
                        // A hidden tab was moved by someone else (e.g. FancyZones after a layout or
                        // resolution change): put it back behind the active tab shortly.
                        RECT o = WindowUtil.GetFrame(hwnd);
                        if (!v.Dragging && movingWindow != hwnd && (o.Left != v.Bounds.Left || o.Top != v.Bounds.Top))
                        {
                            v.SyncTimer.Stop();
                            v.SyncTimer.Start();
                        }
                        break;
                    }
                    if (Native.IsZoomed(hwnd))
                    {
                        // The user maximized a tab: let its view fill the work area below the strip instead
                        // (in split view just this part). Maximizing again puts it back. Our restore of the
                        // real window is asynchronous, so further events can still report "zoomed" for the
                        // same click: only a click after the window was seen unzoomed toggles.
                        if (zoomHandled.Add(hwnd)) ToggleMaximize(v, WindowUtil.GetFrame(hwnd));
                        else Place(v, hwnd, true);
                        break;
                    }
                    zoomHandled.Remove(hwnd);
                    RECT f = WindowUtil.GetFrame(hwnd);
                    if (!f.NearlyEquals(v.Bounds, 0))
                    {
                        // Moved without a drag, and stamped by FancyZones: it was snapped into a zone
                        // (after a Shift-drag, with Win+arrow, or after a layout/resolution change).
                        // Same top-left as ours = our own move that the program rounded to its own size.
                        if (!v.Dragging && FancyZones.IsStamped(hwnd) && (f.Left != v.Bounds.Left || f.Top != v.Bounds.Top))
                        {
                            int added;
                            if (addedTick.TryGetValue(hwnd, out added) && unchecked(Environment.TickCount - added) < 2000)
                            {
                                // "Move new windows to their last zone": a new tab belongs with its group.
                                Place(v, hwnd, true);
                                break;
                            }
                            if (FitToZone(v, hwnd, f)) break;
                        }
                        v.Bounds = f;
                        UpdateStrip(v, false);
                        UpdateMirror(v, false);
                        v.SyncTimer.Stop();
                        v.SyncTimer.Start();
                    }
                    break;
            }
        }

        // ================= FancyZones =================

        readonly Dictionary<IntPtr, int> addedTick = new Dictionary<IntPtr, int>();

        /// <summary>
        /// FancyZones put the active window of v exactly on a zone. Our tab bar sits above the window,
        /// so it would stick out of the zone (over the neighbouring zone, or off the screen). Make the
        /// bar plus the window fill the zone together: the bar takes the top strip, the window the rest.
        /// Returns false when nothing was done and the caller should handle the move as usual.
        /// </summary>
        bool FitToZone(View v, IntPtr hwnd, RECT zone)
        {
            int now = Environment.TickCount;
            // The same zone again right after we fitted it: FancyZones' own move still arriving, or a
            // program that insists on its place. Leave it, so we never fight over a window.
            if (v.LastZoneTick != 0 && zone.NearlyEquals(v.LastZone, 1) && unchecked(now - v.LastZoneTick) < 1500) return true;
            int h = StripHeight(WindowUtil.GetScale(zone));
            if (zone.Height - h < 120) return false; // zone too low to share with a tab bar
            v.LastZone = zone;
            v.LastZoneTick = now == 0 ? 1 : now;
            v.RestoreBounds = null;
            v.Bounds = new RECT(zone.Left, zone.Top + h, zone.Right, zone.Bottom);
            v.SyncTimer.Stop();
            SyncView(v, true);
            Log.Write("FancyZones: fitted view into zone " + zone);
            return true;
        }

        void SetHighlight(View t)
        {
            if (highlighted == t) return;
            if (Alive(highlighted)) highlighted.Strip.DropHighlight = false;
            highlighted = t;
            if (t != null)
            {
                t.Strip.DropHighlight = true;
                t.Strip.PlaceAt(t.StripRect, true); // lift above the window being dragged
            }
        }

        static void Later(int ms, Action a)
        {
            var t = new Timer { Interval = Math.Max(1, ms) };
            t.Tick += delegate { t.Stop(); t.Dispose(); try { a(); } catch (Exception ex) { Log.Write("later: " + ex); } };
            t.Start();
        }
    }

    /// <summary>Hidden message-only window that receives global hotkeys.</summary>
    public class HotkeyWindow : NativeWindow, IDisposable
    {
        readonly Dictionary<int, Action> actions = new Dictionary<int, Action>();

        public HotkeyWindow() { CreateHandle(new CreateParams()); }

        public void Register(int id, uint mods, uint vk, Action a)
        {
            if (Native.RegisterHotKey(Handle, id, mods | Native.MOD_NOREPEAT, vk)) actions[id] = a;
            else Log.Write("hotkey " + id + " could not be registered (in use?)");
        }

        protected override void WndProc(ref Message m)
        {
            Action a;
            if (m.Msg == Native.WM_HOTKEY && actions.TryGetValue(m.WParam.ToInt32(), out a))
            {
                try { a(); } catch (Exception ex) { Log.Write("hotkey: " + ex); }
                return;
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            foreach (int id in actions.Keys) Native.UnregisterHotKey(Handle, id);
            DestroyHandle();
        }
    }
}
