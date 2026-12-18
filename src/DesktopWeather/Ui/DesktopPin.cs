using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using DesktopWeather.Core;

namespace DesktopWeather.Ui
{
    /// <summary>
    /// Keeps the widget on the desktop layer, the way Rainmeter's "On desktop" works:
    /// it stays below every normal window, is owned by the desktop (Program Manager) so
    /// Show Desktop (Win+D) leaves it visible, and never shows in the taskbar or Alt+Tab.
    /// </summary>
    public sealed class DesktopPin
    {
        const int GWL_EXSTYLE = -20, GWLP_HWNDPARENT = -8;
        const long WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000;
        const int WM_WINDOWPOSCHANGING = 0x46;
        const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10;
        static readonly IntPtr HWND_BOTTOM = new(1);

        [StructLayout(LayoutKind.Sequential)]
        struct WINDOWPOS { public IntPtr hwnd, hwndInsertAfter; public int x, y, cx, cy; public uint flags; }

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string name);
        static readonly int WM_TASKBARCREATED = RegisterWindowMessage("TaskbarCreated");

        readonly Window win;
        IntPtr hwnd;
        Placement mode = Placement.Desktop;

        public DesktopPin(Window w)
        {
            win = w;
            var helper = new WindowInteropHelper(w);
            hwnd = helper.EnsureHandle();
            HwndSource.FromHwnd(hwnd).AddHook(Hook);
            var ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr((ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW));
        }

        public void Apply(Placement p)
        {
            mode = p;
            var progman = FindWindow("Progman", null);
            switch (p)
            {
                case Placement.Desktop:
                    win.Topmost = false;
                    if (progman != IntPtr.Zero) SetWindowLongPtr(hwnd, GWLP_HWNDPARENT, progman);
                    SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                    break;
                case Placement.Normal:
                    SetWindowLongPtr(hwnd, GWLP_HWNDPARENT, IntPtr.Zero);
                    win.Topmost = false;
                    break;
                case Placement.OnTop:
                    SetWindowLongPtr(hwnd, GWLP_HWNDPARENT, IntPtr.Zero);
                    win.Topmost = true;
                    break;
            }
        }

        /// <summary>Called when Explorer restarts: re-own the window to the new desktop.</summary>
        public void Reapply() => Apply(mode);

        IntPtr Hook(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_WINDOWPOSCHANGING && mode == Placement.Desktop)
            {
                var wp = Marshal.PtrToStructure<WINDOWPOS>(lParam);
                if ((wp.flags & SWP_NOZORDER) == 0)
                {
                    wp.hwndInsertAfter = HWND_BOTTOM;
                    Marshal.StructureToPtr(wp, lParam, false);
                }
            }
            else if (msg == WM_TASKBARCREATED && WM_TASKBARCREATED != 0)
                win.Dispatcher.BeginInvoke(new Action(Reapply));
            return IntPtr.Zero;
        }
    }
}
