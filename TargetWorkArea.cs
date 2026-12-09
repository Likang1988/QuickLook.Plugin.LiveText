using System;
using System.Runtime.InteropServices;
using System.Windows;

namespace QuickLook.Plugin.ImageViewer
{
    /// <summary>
    /// 取"预览窗口将要出现的显示器"的可用工作区（DIP）。
    /// QuickLook 在光标所在屏幕打开预览，而 SystemParameters.WorkArea 只反映主屏；
    /// 多显示器且主副屏分辨率不同时会导致窗口超出副屏。
    /// </summary>
    internal static class TargetWorkArea
    {
        private const uint MonitorDefaultToNearest = 2;
        private const int MdtEffectiveDpi = 0;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

        public static Size Get()
        {
            try
            {
                if (GetCursorPos(out var pt))
                {
                    var monitor = MonitorFromPoint(pt, MonitorDefaultToNearest);
                    if (monitor != IntPtr.Zero)
                    {
                        var info = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                        if (GetMonitorInfo(monitor, ref info))
                        {
                            uint dpiX = 96, dpiY = 96;
                            try
                            {
                                GetDpiForMonitor(monitor, MdtEffectiveDpi, out dpiX, out dpiY);
                            }
                            catch
                            {
                                dpiX = dpiY = 96;
                            }
                            if (dpiX == 0) dpiX = 96;
                            if (dpiY == 0) dpiY = 96;

                            var width = (info.rcWork.Right - info.rcWork.Left) * 96.0 / dpiX;
                            var height = (info.rcWork.Bottom - info.rcWork.Top) * 96.0 / dpiY;
                            if (width > 200 && height > 200) return new Size(width, height);
                        }
                    }
                }
            }
            catch
            {
                // 非交互或其他异常：退回主屏
            }
            var work = SystemParameters.WorkArea;
            return new Size(work.Width, work.Height);
        }
    }
}
