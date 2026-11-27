using System;

namespace PptBridge
{
    /// <summary>
    /// The frame header written before every raw BGRA frame on the frame pipe:
    /// [u32 magic "PCFR"][u32 width][u32 height][u32 stride][u32 length], little-endian, then the
    /// payload. Pure (no Win32) so it is unit tested.
    /// </summary>
    public static class FrameProtocol
    {
        public const uint Magic = 0x50434652; // "PCFR"
        public const int HeaderSize = 20;
        public const uint MaxLength = 64u * 1024 * 1024;

        public static void WriteHeader(byte[] dst, int offset, uint width, uint height, uint stride, uint length)
        {
            if (dst == null) throw new ArgumentNullException("dst");
            if (offset < 0 || offset + HeaderSize > dst.Length) throw new ArgumentOutOfRangeException("offset");
            WriteUInt(dst, offset, Magic);
            WriteUInt(dst, offset + 4, width);
            WriteUInt(dst, offset + 8, height);
            WriteUInt(dst, offset + 12, stride);
            WriteUInt(dst, offset + 16, length);
        }

        /// <summary>
        /// Reads and validates a header. False means "not a frame here" (bad magic, impossible sizes),
        /// so the reader resynchronises on the next magic instead of trusting the bytes.
        /// </summary>
        public static bool TryReadHeader(byte[] src, int offset, out uint width, out uint height, out uint stride, out uint length)
        {
            width = height = stride = length = 0;
            if (src == null || offset < 0 || offset + HeaderSize > src.Length) return false;
            if (ReadUInt(src, offset) != Magic) return false;

            uint w = ReadUInt(src, offset + 4);
            uint h = ReadUInt(src, offset + 8);
            uint s = ReadUInt(src, offset + 12);
            uint len = ReadUInt(src, offset + 16);

            if (w == 0 || h == 0) return false;
            if ((ulong)s < (ulong)w * 4) return false;
            if ((ulong)len != (ulong)s * h) return false;
            if (len > MaxLength) return false;

            width = w; height = h; stride = s; length = len;
            return true;
        }

        static void WriteUInt(byte[] b, int at, uint v)
        {
            b[at] = (byte)v;
            b[at + 1] = (byte)(v >> 8);
            b[at + 2] = (byte)(v >> 16);
            b[at + 3] = (byte)(v >> 24);
        }

        static uint ReadUInt(byte[] b, int at)
        {
            return (uint)(b[at] | (b[at + 1] << 8) | (b[at + 2] << 16) | (b[at + 3] << 24));
        }
    }
}