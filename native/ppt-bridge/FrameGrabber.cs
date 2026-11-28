using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace PptBridge
{
    /// <summary>
    /// Turns a slide show window into JPEG frames with PrintWindow.
    ///
    /// Why not a desktop capture: Chromium's Windows desktop capture composites the mouse pointer
    /// into the picture. PrintWindow asks the window to paint itself into our bitmap, so the pointer
    /// (which is never part of the window) cannot be in the frame. Measured on a 1920x1080 window:
    /// ~24 ms per grab into a raw DIB, ~2.3 ms of PowerPoint CPU.
    ///
    /// Not thread safe: the owner calls it from one capture thread.
    /// </summary>
    sealed class FrameGrabber : IDisposable
    {
        IntPtr screen, mem, dib, bits;
        int width, height, stride;

        /// <summary>Quality of the JPEG encoder, 1..100.</summary>
        public int Quality = 80;

        public FrameGrabber(int width, int height)
        {
            Resize(width, height);
        }

        public int Width { get { return width; } }
        public int Height { get { return height; } }

        /// <summary>Re-allocates the DIB when the window's size changed; anything else keeps it.</summary>
        public void Resize(int w, int h)
        {
            if (w <= 0 || h <= 0) throw new ArgumentOutOfRangeException("w");
            if (w == width && h == height && dib != IntPtr.Zero) return;
            Free();
            width = w;
            height = h;
            stride = w * 4;

            var bmi = new Native.BITMAPINFO();
            bmi.h.biSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.BITMAPINFOHEADER));
            bmi.h.biWidth = w;
            bmi.h.biHeight = -h; // top-down: the first row in memory is the top of the picture
            bmi.h.biPlanes = 1;
            bmi.h.biBitCount = 32;
            bmi.h.biCompression = 0; // BI_RGB: BGRA in memory, alpha unused

            screen = Native.GetDC(IntPtr.Zero);
            mem = Native.CreateCompatibleDC(screen);
            dib = Native.CreateDIBSection(mem, ref bmi, 0, out bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero) throw new InvalidOperationException("CreateDIBSection failed");
            Native.SelectObject(mem, dib);
        }

        /// <summary>
        /// Grabs one frame as JPEG. Null when PrintWindow refused (a minimized or destroyed window,
        /// or a window whose drawing is GPU-only) — the caller skips this tick rather than sending
        /// a black frame.
        /// </summary>
        public byte[] GrabJpeg(IntPtr hwnd)
        {
            if (dib == IntPtr.Zero) return null;
            if (!Native.PrintWindow(hwnd, mem, Native.PW_RENDERFULLCONTENT)) return null;
            return Encode();
        }

        byte[] Encode()
        {
            // Wrap the DIB bits without copying: Bitmap does not own this memory.
            using (var bmp = new Bitmap(width, height, stride, PixelFormat.Format32bppRgb, bits))
            using (var ms = new MemoryStream(64 * 1024))
            {
                ImageCodecInfo codec = JpegCodec();
                if (codec == null) return null;
                using (var ps = new EncoderParameters(1))
                {
                    ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)Quality);
                    bmp.Save(ms, codec, ps);
                }
                return ms.ToArray();
            }
        }

        static ImageCodecInfo jpeg;

        static ImageCodecInfo JpegCodec()
        {
            if (jpeg != null) return jpeg;
            foreach (var c in ImageCodecInfo.GetImageEncoders())
                if (c.MimeType == "image/jpeg") { jpeg = c; break; }
            return jpeg;
        }

        public void Dispose()
        {
            Free();
        }

        void Free()
        {
            if (dib != IntPtr.Zero) { Native.DeleteObject(dib); dib = IntPtr.Zero; }
            if (mem != IntPtr.Zero) { Native.DeleteDC(mem); mem = IntPtr.Zero; }
            if (screen != IntPtr.Zero) { Native.ReleaseDC(IntPtr.Zero, screen); screen = IntPtr.Zero; }
            bits = IntPtr.Zero;
            width = height = stride = 0;
        }
    }
}
