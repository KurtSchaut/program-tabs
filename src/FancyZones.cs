using System;
using System.Runtime.InteropServices;

namespace ProgramTabs
{
    /// <summary>
    /// What we need to know about PowerToys FancyZones to live next to it.
    ///
    /// FancyZones works from outside, like we do: it listens to the same WinEvents. While the user
    /// drags a window (by default with Shift held) it shows the zones; after the drag ended it moves
    /// the window onto the zone rectangle (visible frame = zone) and "stamps" the window with a
    /// window property holding the zone numbers as a bitmask. Win+arrow (if enabled there) and a
    /// changed layout or resolution move stamped windows the same way, without any drag.
    ///
    /// The stamp is only removed when a next snap starts, not when the window is simply dragged
    /// away, so on its own it doesn't prove that the window is in a zone right now.
    /// </summary>
    public static class FancyZones
    {
        const string Zones64 = "FancyZones_zones", Zones128 = "FancyZones_zones_max128";

        /// <summary>True when FancyZones has put this window in a zone at some point.</summary>
        public static bool IsStamped(IntPtr h)
        {
            return Native.GetProp(h, Zones64) != IntPtr.Zero || Native.GetProp(h, Zones128) != IntPtr.Zero;
        }

        /// <summary>True while the mouse pointer is a resize arrow. FancyZones uses the same test to
        /// tell "resizing by an edge" (never snaps) from "moving" (may snap).</summary>
        public static bool CursorIsResizing()
        {
            var ci = new CURSORINFO();
            ci.cbSize = Marshal.SizeOf(typeof(CURSORINFO));
            if (!Native.GetCursorInfo(ref ci)) return false;
            for (int id = Native.IDC_SIZENWSE; id <= Native.IDC_SIZENS; id++)
                if (Native.LoadCursor(IntPtr.Zero, new IntPtr(id)) == ci.hCursor) return true;
            return false;
        }
    }
}
