using System;
using System.Text;

namespace PptBridge
{
    /// <summary>
    /// The MJPEG body of the frame endpoint: one `multipart/x-mixed-replace` part per frame.
    /// Pure (no sockets, no Win32) so it is unit tested; <see cref="FrameServer"/> only writes
    /// what this builds.
    /// </summary>
    public static class FrameBody
    {
        /// <summary>The boundary token; the content type and every part header must agree.</summary>
        public const string Boundary = "frame";

        public const string ContentType = "multipart/x-mixed-replace; boundary=" + Boundary;

        /// <summary>Answer for a client that asks before the first frame was captured.</summary>
        public const string NoFrameBody = "no frame yet";

        static readonly byte[] Trailer = { (byte)'\r', (byte)'\n' };

        /// <summary>
        /// `--boundary`, the part's own content type and its length, then the blank line that ends
        /// the header block. Content-Length lets a client split the stream without parsing JPEG markers.
        /// </summary>
        public static byte[] PartHeader(int length)
        {
            if (length < 0) throw new ArgumentOutOfRangeException("length");
            string s = "--" + Boundary + "\r\n"
                     + "Content-Type: image/jpeg\r\n"
                     + "Content-Length: " + length.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\r\n"
                     + "\r\n";
            return Encoding.ASCII.GetBytes(s);
        }

        /// <summary>The CRLF that closes a part.</summary>
        public static byte[] PartTrailer()
        {
            return (byte[])Trailer.Clone();
        }

        /// <summary>Header, payload and trailer in one buffer: one socket write per frame.</summary>
        public static byte[] Part(byte[] jpeg)
        {
            if (jpeg == null) jpeg = new byte[0];
            byte[] header = PartHeader(jpeg.Length);
            var part = new byte[header.Length + jpeg.Length + Trailer.Length];
            Buffer.BlockCopy(header, 0, part, 0, header.Length);
            Buffer.BlockCopy(jpeg, 0, part, header.Length, jpeg.Length);
            Buffer.BlockCopy(Trailer, 0, part, header.Length + jpeg.Length, Trailer.Length);
            return part;
        }

        /// <summary>True for a buffer that starts with the JPEG SOI marker (0xFFD8).</summary>
        public static bool IsJpeg(byte[] data)
        {
            return data != null && data.Length >= 2 && data[0] == 0xFF && data[1] == 0xD8;
        }
    }
}
