using System;
using System.Runtime.InteropServices;

namespace PptBridge
{
    /// <summary>Win32 calls used by the bridge.</summary>
    static class Native
    {
        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TOOLWINDOW = 0x80;
        public const int WS_EX_APPWINDOW = 0x40000;
        public const int WS_EX_NOACTIVATE = 0x08000000;
        public const int GWL_STYLE = -16;
        public const int WS_EX_WINDOWEDGE = 0x100, WS_EX_CLIENTEDGE = 0x200;
        // Caption, border, sizing frame, system menu buttons and scroll bars of a window-mode show.
        public const int WS_FRAME_BITS = 0x00C00000 | 0x00040000 | 0x00080000 | 0x00020000 | 0x00010000 | 0x00200000 | 0x00100000 | 0x00800000;
        public const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOZORDER = 0x0004,
            SWP_NOACTIVATE = 0x0010, SWP_FRAMECHANGED = 0x0020, SWP_NOREDRAW = 0x0008, SWP_ASYNCWINDOWPOS = 0x4000;
        public static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
        public const uint RDW_INVALIDATE = 0x0001, RDW_UPDATENOW = 0x0100, RDW_ALLCHILDREN = 0x0080;

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool RedrawWindow(IntPtr h, IntPtr update, IntPtr region, uint flags);

        public delegate bool EnumChildProc(IntPtr h, IntPtr lParam);
        [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, EnumChildProc cb, IntPtr lParam);

        /// <summary>
        /// Visible child windows of <paramref name="parent"/> as rects relative to the parent's window
        /// origin. A window-mode show draws scroll bars as such children (NUIScrollbar / NetUIHWND);
        /// the slide pane (MDIClient) is a child too, so callers must not assume "largest = slide".
        /// </summary>
        public static RectD[] ChildRects(IntPtr parent)
        {
            RECT origin;
            if (!GetWindowRect(parent, out origin)) return new RectD[0];
            var list = new System.Collections.Generic.List<RectD>();
            EnumChildWindows(parent, (h, _) =>
            {
                RECT r;
                if (!IsWindowVisible(h) || !GetWindowRect(h, out r)) return true;
                list.Add(new RectD(r.Left - origin.Left, r.Top - origin.Top,
                    r.Right - r.Left, r.Bottom - r.Top));
                return true;
            }, IntPtr.Zero);
            return list.ToArray();
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool DeleteFileW(string file);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] public static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] public static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsHungAppWindow(IntPtr h);
        public const uint WM_NULL = 0, SMTO_ABORTIFHUNG = 0x0002;
        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeoutMs, out IntPtr result);

        public delegate bool EnumProc(IntPtr h, IntPtr lParam);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassNameW(IntPtr h, System.Text.StringBuilder sb, int max);

        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowTextW(IntPtr h, System.Text.StringBuilder sb, int max);

        /// <summary>
        /// Visible top-level PPTFrameClass windows of the given processes, slide show windows first
        /// (the title of a window-mode show starts with "PowerPoint Slide Show"; an editing window is the same class).
        /// </summary>
        public static System.Collections.Generic.List<IntPtr> ShowWindows(System.Collections.Generic.ICollection<uint> pids)
        {
            var shows = new System.Collections.Generic.List<IntPtr>();
            var others = new System.Collections.Generic.List<IntPtr>();
            EnumWindows((h, _) =>
            {
                uint pid; GetWindowThreadProcessId(h, out pid);
                if (!pids.Contains(pid) || !IsWindowVisible(h)) return true;
                var sb = new System.Text.StringBuilder(64);
                GetClassNameW(h, sb, 64);
                if (sb.ToString() != "PPTFrameClass") return true;
                var t = new System.Text.StringBuilder(160);
                GetWindowTextW(h, t, 160);
                (t.ToString().IndexOf("Slide Show", StringComparison.OrdinalIgnoreCase) >= 0 ? shows : others).Add(h);
                return true;
            }, IntPtr.Zero);
            shows.AddRange(others);
            return shows;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr CreateEvent(IntPtr attrs, bool manualReset, bool initial, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern uint WaitForSingleObject(IntPtr handle, uint ms);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr handle);

        // ---- PrintWindow into a reusable DIB ----
        //
        // The window is captured by PowerPoint's own window procedure (WM_PRINT), so the pointer
        // Chromium draws into a desktop capture never appears: the picture is built from the
        // window's pixels, not by compositing the screen. Measured 24 ms/frame at 1920x1080.

        public const uint PW_RENDERFULLCONTENT = 2;

        [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth, biHeight;
            public ushort biPlanes, biBitCount;
            public uint biCompression, biSizeImage;
            public int biXPelsPerMeter, biYPelsPerMeter;
            public uint biClrUsed, biClrImportant;
        }

        /// <summary>BITMAPINFO for a 32bpp top-down DIB (the colour table is not used at 32bpp).</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFO
        {
            public BITMAPINFOHEADER h;
            public uint c1, c2, c3;
        }
    }
}
