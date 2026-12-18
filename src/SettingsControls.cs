using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ProgramTabs
{
    /// <summary>Colors, fonts and shapes of the settings window.</summary>
    static class Ui
    {
        public static bool Dark;
        public static Color Back, NavBack, NavSelected, CardBack, Field, Border, Text, Muted, Accent, Off;

        /// <summary>Picks the light or dark colors; call before the controls are made.</summary>
        public static void Apply(bool dark)
        {
            Dark = dark;
            Back = Pick(0x202225, 0xF6F7F8);
            NavBack = Pick(0x1A1B1E, 0xEEF1F3);
            NavSelected = Pick(0x35383D, 0xE0E5E9);
            CardBack = Pick(0x2A2C30, 0xFFFFFF);
            Field = Pick(0x35383D, 0xFFFFFF);
            Border = Pick(0x3A3D43, 0xE1E4E8);
            Text = Pick(0xF0F1F2, 0x1B1F23);
            Muted = Pick(0xA9AFB7, 0x5F6770);
            Accent = Pick(0x4C9AFF, 0x1F6FC4);
            Off = Pick(0x6A7078, 0xB4BAC1);
        }

        static Color Pick(int dark, int light) { return Color.FromArgb(unchecked((int)0xFF000000) | (Dark ? dark : light)); }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr w, IntPtr l);

        public static void DarkTitleBar(IntPtr hwnd)
        {
            int on = Dark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, 20, ref on, 4); // DWMWA_USE_IMMERSIVE_DARK_MODE
        }

        /// <summary>Gives a standard control Windows' dark look (scroll bars, borders) in dark mode.</summary>
        public static void Style(Control control, string darkTheme)
        {
            if (!Dark) return;
            control.HandleCreated += delegate { SetWindowTheme(control.Handle, darkTheme, null); };
        }

        /// <summary>Dark list, including its column headers, which Windows would leave white.</summary>
        public static void Style(ListView list)
        {
            list.BackColor = CardBack;
            list.ForeColor = Text;
            if (!Dark) return;
            list.HandleCreated += delegate
            {
                SetWindowTheme(list.Handle, "DarkMode_Explorer", null);
                IntPtr header = SendMessage(list.Handle, 0x101F, IntPtr.Zero, IntPtr.Zero); // LVM_GETHEADER
                SetWindowTheme(header, "DarkMode_ItemsView", null);
            };
            list.OwnerDraw = true;
            list.DrawItem += delegate(object s, DrawListViewItemEventArgs e) { e.DrawDefault = true; };
            list.DrawSubItem += delegate(object s, DrawListViewSubItemEventArgs e) { e.DrawDefault = true; };
            list.DrawColumnHeader += delegate(object s, DrawListViewColumnHeaderEventArgs e)
            {
                using (var back = new SolidBrush(CardBack)) e.Graphics.FillRectangle(back, e.Bounds);
                using (var pen = new Pen(Border))
                    e.Graphics.DrawLine(pen, e.Bounds.Right - 1, e.Bounds.Top + 4, e.Bounds.Right - 1, e.Bounds.Bottom - 4);
                var r = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 10), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, list.Font, r, Muted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };
        }

        public static readonly Font TitleFont = new Font("Segoe UI Semibold", 17f);
        public static readonly Font HeadFont = new Font("Segoe UI Semibold", 9.75f);
        public static readonly Font IconFont = new Font("Segoe MDL2 Assets", 11f);

        public static GraphicsPath Rounded(RectangleF r, float radius)
        {
            float d = radius * 2;
            var p = new GraphicsPath();
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRounded(Graphics g, Color color, RectangleF r, float radius)
        {
            using (GraphicsPath p = Rounded(r, radius))
            using (var b = new SolidBrush(color)) g.FillPath(b, p);
        }
    }

    /// <summary>The page list on the left: icon and name, with an accent mark on the chosen one.
    /// Click, or use the arrow keys.</summary>
    class NavBar : Control
    {
        readonly List<KeyValuePair<char, string>> items = new List<KeyValuePair<char, string>>();
        int selected, hover = -1;
        public event EventHandler SelectedChanged;

        public NavBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Ui.NavBack;
            TabStop = true;
        }

        public void Add(char glyph, string name) { items.Add(new KeyValuePair<char, string>(glyph, name)); }

        public int Selected
        {
            get { return selected; }
            set
            {
                if (value < 0 || value >= items.Count || value == selected) return;
                selected = value;
                Invalidate();
                if (SelectedChanged != null) SelectedChanged(this, EventArgs.Empty);
            }
        }

        float Unit(Graphics g) { return g.DpiX / 96f; }

        int IndexAt(int y)
        {
            using (Graphics g = CreateGraphics())
            {
                float u = Unit(g);
                int i = (int)Math.Floor((y - 16 * u) / (42 * u));
                return i >= 0 && i < items.Count ? i : -1;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            float u = Unit(g);
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i = 0; i < items.Count; i++)
            {
                var r = new RectangleF(10 * u, 16 * u + i * 42 * u, Width - 20 * u, 38 * u);
                if (i == selected || i == hover) Ui.FillRounded(g, i == selected ? Ui.NavSelected : Ui.Border, r, 6 * u);
                if (i == selected) Ui.FillRounded(g, Ui.Accent, new RectangleF(r.Left, r.Top + 9 * u, 3 * u, r.Height - 18 * u), 1.5f * u);
                var icon = new Rectangle((int)(r.Left + 10 * u), (int)r.Top, (int)(28 * u), (int)r.Height);
                var name = new Rectangle((int)(r.Left + 46 * u), (int)r.Top, (int)(r.Width - 50 * u), (int)r.Height);
                const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
                TextRenderer.DrawText(g, items[i].Key.ToString(), Ui.IconFont, icon, Ui.Accent, flags);
                TextRenderer.DrawText(g, items[i].Value, i == selected ? Ui.HeadFont : Font, name, Ui.Text, flags);
                if (i == selected && Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Round(r));
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            Selected = IndexAt(e.Y);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = IndexAt(e.Y);
            if (i != hover) { hover = i; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override bool IsInputKey(Keys key) { return key == Keys.Up || key == Keys.Down || base.IsInputKey(key); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Up) Selected = selected - 1;
            else if (e.KeyCode == Keys.Down) Selected = selected + 1;
        }
    }

    /// <summary>A white panel with a thin rounded border.</summary>
    class Card : Panel
    {
        /// <summary>Takes (a share of) the height left over on its page.</summary>
        public bool Fill;

        public Card()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Ui.CardBack;
            Margin = new Padding(0, 0, 0, 8);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            float u = g.DpiX / 96f;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var outside = new Region(new Rectangle(0, 0, Width, Height)))
            using (GraphicsPath p = Ui.Rounded(r, 7 * u))
            using (var back = new SolidBrush(Ui.Back))
            using (var pen = new Pen(Ui.Border))
            {
                outside.Exclude(p);
                g.FillRegion(back, outside);
                g.DrawPath(pen, p);
            }
        }
    }

    /// <summary>An on/off switch. It is a check box underneath, so keyboard and screen readers work.</summary>
    class Toggle : CheckBox
    {
        public Toggle()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            AutoSize = false;
            Cursor = Cursors.Hand;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Ui.CardBack);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float u = g.DpiX / 96f;
            var track = new RectangleF(1 * u, (Height - 22 * u) / 2, 42 * u, 22 * u);
            Ui.FillRounded(g, Checked ? Ui.Accent : Ui.Off, track, 11 * u);
            float x = Checked ? track.Right - 19 * u : track.Left + 3 * u;
            g.FillEllipse(Brushes.White, x, track.Top + 3 * u, 16 * u, 16 * u);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
        }
    }

    /// <summary>A page: its controls one below the other over the full width. Cards marked Fill share
    /// the height that is left; a page that doesn't fit scrolls.</summary>
    class Stack : Panel
    {
        public Stack()
        {
            Dock = DockStyle.Fill;
            AutoScroll = true;
            Padding = new Padding(24, 18, 24, 16);
            Ui.Style(this, "DarkMode_Explorer");
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int width = ClientSize.Width - Padding.Horizontal;
            if (width <= 0) return;

            int used = Padding.Vertical, fills = 0;
            foreach (Control c in Controls)
            {
                if (!Shown(c)) continue;
                var label = c as Label;
                if (label != null) label.MaximumSize = new Size(width, 0);
                var card = c as Card;
                if (card != null && card.Fill) { fills++; used += c.Margin.Vertical; }
                else used += (label != null ? label.PreferredHeight : c.Height) + c.Margin.Vertical;
            }
            int share = fills == 0 ? 0 : Math.Max(Height / 4, (ClientSize.Height - used) / fills);

            int y = Padding.Top + AutoScrollPosition.Y;
            foreach (Control c in Controls)
            {
                if (!Shown(c)) continue;
                var card = c as Card;
                y += c.Margin.Top;
                if (c is Label) c.Location = new Point(Padding.Left, y);
                else c.SetBounds(Padding.Left, y, width, card != null && card.Fill ? share : c.Height);
                y += c.Height + c.Margin.Bottom;
            }
            AutoScrollMinSize = new Size(0, y - AutoScrollPosition.Y + Padding.Bottom);
        }

        // Control.Visible is also false while the page itself is hidden; this is the control's own flag.
        static bool Shown(Control c)
        {
            return (bool)typeof(Control).GetMethod("GetState", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .Invoke(c, new object[] { 2 });
        }
    }
}
