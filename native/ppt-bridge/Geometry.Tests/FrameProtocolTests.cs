using PptBridge;
using Xunit;

public class FrameProtocolTests
{
    static byte[] Header(uint w, uint h, uint stride, uint len)
    {
        var buf = new byte[FrameProtocol.HeaderSize];
        FrameProtocol.WriteHeader(buf, 0, w, h, stride, len);
        return buf;
    }

    [Fact]
    public void WriteHeader_PutsLittleEndianFieldsAtTheRightOffsets()
    {
        var buf = Header(1920, 1080, 7680, 8294400);
        Assert.Equal(FrameProtocol.Magic, System.BitConverter.ToUInt32(buf, 0));
        Assert.Equal(1920u, System.BitConverter.ToUInt32(buf, 4));
        Assert.Equal(1080u, System.BitConverter.ToUInt32(buf, 8));
        Assert.Equal(7680u, System.BitConverter.ToUInt32(buf, 12));
        Assert.Equal(8294400u, System.BitConverter.ToUInt32(buf, 16));
    }

    [Fact]
    public void TryReadHeader_RoundTrips()
    {
        var buf = Header(1920, 1080, 7680, 8294400);
        uint w, h, stride, len;
        Assert.True(FrameProtocol.TryReadHeader(buf, 0, out w, out h, out stride, out len));
        Assert.Equal(1920u, w);
        Assert.Equal(1080u, h);
        Assert.Equal(7680u, stride);
        Assert.Equal(8294400u, len);
    }

    [Fact]
    public void TryReadHeader_ReadsAtAnOffset()
    {
        var buf = new byte[FrameProtocol.HeaderSize + 7];
        FrameProtocol.WriteHeader(buf, 7, 1280, 720, 5120, 3686400);
        uint w, h, stride, len;
        Assert.True(FrameProtocol.TryReadHeader(buf, 7, out w, out h, out stride, out len));
        Assert.Equal(1280u, w);
        Assert.Equal(720u, h);
    }

    [Fact]
    public void TryReadHeader_RejectsWrongMagic()
    {
        var buf = Header(1920, 1080, 7680, 8294400);
        buf[0] = 0;
        uint w, h, stride, len;
        Assert.False(FrameProtocol.TryReadHeader(buf, 0, out w, out h, out stride, out len));
    }

    [Fact]
    public void TryReadHeader_RejectsLengthThatDoesNotMatchTheStride()
    {
        var buf = Header(1920, 1080, 7680, 8294400 - 1);
        uint w, h, stride, len;
        Assert.False(FrameProtocol.TryReadHeader(buf, 0, out w, out h, out stride, out len));
    }

    [Fact]
    public void TryReadHeader_RejectsAStrideNarrowerThanTheRow()
    {
        var buf = Header(1920, 1080, 1920 * 4 - 1, (uint)((1920 * 4 - 1) * 1080));
        uint w, h, stride, len;
        Assert.False(FrameProtocol.TryReadHeader(buf, 0, out w, out h, out stride, out len));
    }

    [Fact]
    public void TryReadHeader_RejectsZeroWidthOrHeight()
    {
        uint w, h, stride, len;
        Assert.False(FrameProtocol.TryReadHeader(Header(0, 1080, 7680, 8294400), 0, out w, out h, out stride, out len));
        Assert.False(FrameProtocol.TryReadHeader(Header(1920, 0, 7680, 0), 0, out w, out h, out stride, out len));
    }

    [Fact]
    public void TryReadHeader_RejectsAnOversizedLength()
    {
        uint huge = 65u * 1024 * 1024;
        var buf = Header(1, 1, huge, huge);
        uint w, h, stride, len;
        Assert.False(FrameProtocol.TryReadHeader(buf, 0, out w, out h, out stride, out len));
    }

    [Fact]
    public void TryReadHeader_RejectsABufferTooShortForAHeader()
    {
        uint w, h, stride, len;
        Assert.False(FrameProtocol.TryReadHeader(new byte[FrameProtocol.HeaderSize - 1], 0, out w, out h, out stride, out len));
    }
}