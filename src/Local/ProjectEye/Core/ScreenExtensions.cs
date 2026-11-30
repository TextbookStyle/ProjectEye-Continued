using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace ProjectEye.Core
{
    public static class ScreenExtensions
    {
        public struct Dpi
        {
            public uint x { get; set; }
            public uint y { get; set; }
        }

        public static Dpi GetDpi(this System.Windows.Forms.Screen screen, DpiType dpiType)
        {
            var bounds = screen.Bounds;
            var monitor = MonitorFromPoint(new Point(bounds.Left + 1, bounds.Top + 1), 2);
            try
            {
                if (GetDpiForMonitor(monitor, dpiType, out uint x, out uint y) == 0 && x != 0 && y != 0)
                {
                    return new Dpi { x = x, y = y };
                }
            }
            catch (DllNotFoundException)
            {
                // GetDpiForMonitor is unavailable on Windows 7.
            }
            catch (EntryPointNotFoundException)
            {
            }

            using (var desktop = Graphics.FromHwnd(IntPtr.Zero))
            {
                return new Dpi { x = (uint)Math.Round(desktop.DpiX), y = (uint)Math.Round(desktop.DpiY) };
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(Point point, uint flags);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr monitor, DpiType dpiType, out uint dpiX, out uint dpiY);
    }

    public enum DpiType
    {
        Effective = 0,
        Angular = 1,
        Raw = 2
    }
}
