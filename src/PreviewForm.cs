using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ProgramTabs
{
    /// <summary>
    /// A small preview of a tab's window, shown under the tab bar while the mouse rests on a tab.
    /// Uses a DWM thumbnail (like the mirror and the taskbar previews), so it also works for windows
    /// that sit behind the active tab and for minimized ones. Never takes the mouse or the focus.
    /// </summary>
    public class PreviewForm : Form
    {
        [StructLayout(LayoutKind.Sequential)]
        struct DWM_THUMBNAIL_PROPERTIES
        {
            public int dwFlags;
            public RECT rcDestination;
            public RECT rcSource;
            public byte opacity;
            public int fVisible;
            public int fSourceClientAreaOnly;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Sz { public int cx, cy; }

        const int DWM_TNP_RECTDESTINATION = 0x1, DWM_TNP_OPACITY = 0x4, DWM_TNP_VISIBLE = 0x8;
        const int WS_EX_TRANSPARENT = 0x20;
        static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);

        [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
        [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumb);
        [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES p);
        [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out Sz size);

        IntPtr thumb, source;
        string caption = "";
        float scale = 1f;
        bool shown;

        public PreviewForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            Text = "ProgramTabs preview";
            IntPtr unused = Handle;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | WS_EX_TRANSPARENT;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_MOUSEACTIVATE) { m.Result = new IntPtr(Native.MA_NOACTIVATE); return; }
            if (m.Msg == Native.WM_DPICHANGED) { m.Result = IntPtr.Zero; return; }
            base.WndProc(ref m);
        }

        /// <summary>Shows the preview of src with its top-left corner just under screen point 'below'.</summary>
        public void ShowFor(IntPtr src, Point below, float s, string title)
        {
            if (src != source)
            {
                Unregister();
                if (DwmRegisterThumbnail(Handle, src, out thumb) == 0) source = src;
                else { thumb = IntPtr.Zero; return; }
            }
            Sz size;
            if (DwmQueryThumbnailSourceSize(thumb, out size) != 0 || size.cx <= 0 || size.cy <= 0) { Hide2(); return; }

            scale = s;
            caption = title ?? "";
            int pad = (int)Math.Round(6 * s), cap = (int)Math.Round(22 * s);
            double k = Math.Min(Math.Min(360 * s / size.cx, 230 * s / size.cy), 1.0);
            int dw = Math.Max(1, (int)(size.cx * k)), dh = Math.Max(1, (int)(size.cy * k));
            int w = Math.Max(dw, (int)(160 * s)) + 2 * pad, h = dh + cap + 2 * pad;

            Rectangle wa = Screen.FromPoint(below).WorkingArea;
            int x = Math.Max(wa.Left, Math.Min(below.X, wa.Right - w));
            int y = Math.Min(below.Y + (int)(4 * s), wa.Bottom - h);

            var p = new DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = DWM_TNP_RECTDESTINATION | DWM_TNP_OPACITY | DWM_TNP_VISIBLE,
                rcDestination = new RECT(pad, pad + cap, pad + dw, pad + cap + dh),
                opacity = 255,
                fVisible = 1
            };
            DwmUpdateThumbnailProperties(thumb, ref p);
            Native.SetWindowPos(Handle, HWND_TOPMOST, x, y, w, h, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW | Native.SWP_NOOWNERZORDER);
            shown = true;
            Invalidate();
        }

        void Hide2()
        {
            if (shown) { Native.ShowWindow(Handle, Native.SW_HIDE); shown = false; }
        }

        public void HidePreview()
        {
            Hide2();
            Unregister();
        }

        void Unregister()
        {
            if (thumb != IntPtr.Zero) DwmUnregisterThumbnail(thumb);
            thumb = IntPtr.Zero;
            source = IntPtr.Zero;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme th = Theme.Current;
            Graphics g = e.Graphics;
            g.Clear(th.Background);
            using (var pen = new Pen(th.Accent, Math.Max(1f, scale)))
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            using (var font = new Font("Segoe UI", 12f * scale, GraphicsUnit.Pixel))
            {
                int pad = (int)Math.Round(6 * scale), cap = (int)Math.Round(22 * scale);
                TextRenderer.DrawText(g, caption, font, new Rectangle(pad, 0, Width - 2 * pad, cap + pad / 2), th.ActiveText,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis |
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }

        protected override void Dispose(bool disposing)
        {
            Unregister();
            base.Dispose(disposing);
        }
    }
}
