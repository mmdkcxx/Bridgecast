using System;
using System.Text;
using Xunit;

namespace PptBridge.Tests
{
    public class FrameBodyTests
    {
        static byte[] Ascii(string s) { return Encoding.ASCII.GetBytes(s); }

        [Fact]
        public void Header_names_the_boundary_and_the_length_so_a_client_can_split_parts()
        {
            byte[] header = FrameBody.PartHeader(1234);
            string text = Encoding.ASCII.GetString(header);

            // The blank line after the headers is what terminates the header block.
            Assert.Equal("--frame\r\nContent-Type: image/jpeg\r\nContent-Length: 1234\r\n\r\n", text);
        }

        [Fact]
        public void ContentType_announces_a_multipart_stream_with_the_same_boundary()
        {
            Assert.Equal("multipart/x-mixed-replace; boundary=frame", FrameBody.ContentType);
            // The header must use the boundary the content type promises.
            Assert.StartsWith("--frame\r\n", Encoding.ASCII.GetString(FrameBody.PartHeader(1)));
        }

        [Fact]
        public void Trailer_is_the_crlf_that_closes_the_part()
        {
            Assert.Equal("\r\n", Encoding.ASCII.GetString(FrameBody.PartTrailer()));
        }

        [Fact]
        public void Part_writes_header_payload_and_trailer_as_one_buffer()
        {
            byte[] jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00 };
            byte[] part = FrameBody.Part(jpeg);

            byte[] header = FrameBody.PartHeader(jpeg.Length);
            Assert.Equal(header.Length + jpeg.Length + 2, part.Length);
            for (int i = 0; i < header.Length; i++) Assert.Equal(header[i], part[i]);
            for (int i = 0; i < jpeg.Length; i++) Assert.Equal(jpeg[i], part[header.Length + i]);
            Assert.Equal((byte)'\r', part[part.Length - 2]);
            Assert.Equal((byte)'\n', part[part.Length - 1]);
        }

        [Fact]
        public void Part_of_an_empty_payload_is_still_a_well_formed_part()
        {
            byte[] part = FrameBody.Part(new byte[0]);
            Assert.Equal(FrameBody.PartHeader(0).Length + 2, part.Length);
        }

        [Fact]
        public void IsJpeg_accepts_a_soi_prefixed_buffer()
        {
            Assert.True(FrameBody.IsJpeg(new byte[] { 0xFF, 0xD8, 0xFF, 0x00 }));
        }

        [Theory]
        [InlineData(new byte[0])]
        [InlineData(new byte[] { 0xFF })]
        [InlineData(new byte[] { 0xFF, 0xD9 })]
        [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47 })]
        public void IsJpeg_rejects_anything_that_is_not_a_jpeg(byte[] data)
        {
            Assert.False(FrameBody.IsJpeg(data));
        }

        [Fact]
        public void IsJpeg_rejects_null()
        {
            Assert.False(FrameBody.IsJpeg(null));
        }

        [Fact]
        public void NoBody_says_so_with_a_status_and_never_a_part()
        {
            // A client that asks before the first frame must get an answer, not a hung socket.
            Assert.Equal("no frame yet", FrameBody.NoFrameBody);
        }
    }
}
