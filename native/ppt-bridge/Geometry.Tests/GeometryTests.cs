using PptBridge;
using Xunit;

public class GeometryTests
{
    static readonly RectD Window = new RectD(0, 0, 1920, 1080);

    [Fact] public void NoScrollbar_ReturnsNull() =>
        Assert.Null(Geometry.ContentFor(Window, new RectD(0, 0, 1920, 1080), 1));

    [Fact] public void VerticalScrollbar_CropsRightEdge() =>
        Assert.Equal(new RectD(0, 0, 1903, 1080), Geometry.ContentFor(Window, new RectD(0, 0, 1903, 1080), 1));

    [Fact] public void VerticalScrollbarTop_CropsTopEdge() =>
        Assert.Equal(new RectD(0, 17, 1920, 1063), Geometry.ContentFor(Window, new RectD(0, 17, 1920, 1063), 1));

    [Fact] public void BothScrollbars_CropsBothEdges() =>
        Assert.Equal(new RectD(0, 0, 1903, 1063), Geometry.ContentFor(Window, new RectD(0, 0, 1903, 1063), 1));

    [Fact] public void LetterboxedSlide_CropsVertically() =>
        Assert.Equal(
            new RectD(0, 22.5, 1920, 1035),
            Geometry.ContentFor(Window, new RectD(0, 22.5, 1920, 1035), 1));

    [Fact] public void SubPixelDifference_ReturnsNull() =>
        Assert.Null(Geometry.ContentFor(Window, new RectD(0, 0, 1919.5, 1080), 1));

    [Fact] public void ColorsRing_IsIgnored() =>
        Assert.Null(Geometry.ContentFor(Window, Window, 1, ringPx: 8));

    [Fact] public void NaN_ReturnsNull() =>
        Assert.Null(Geometry.ContentFor(new RectD(0, 0, double.NaN, 1080), Window, 1));

    [Fact] public void ZeroSize_ReturnsNull() =>
        Assert.Null(Geometry.ContentFor(Window, new RectD(0, 0, 0, 1080), 1));

    [Fact] public void SlideOutsideWindow_ClampsToWindow() =>
        Assert.Null(Geometry.ContentFor(Window, new RectD(0, 0, 2200, 1080), 1));

    // A measured slide (left, top, width+height) inside the client rect: the scroll bar case.
    [Fact] public void SlideInsideClient_OffsetByClientOrigin() =>
        Assert.Equal(
            new RectD(0, 0, 1903, 1080),
            Geometry.ContentFor(Window, new RectD(0, 0, 1903, 1080), 1));

    [Fact] public void SlideInsideClient_LetterboxBelowFrame() =>
        Assert.Equal(
            new RectD(0, 12, 1920, 1068),
            Geometry.ContentFor(Window, new RectD(0, 12, 1920, 1068), 1));

    [Fact] public void ViewChild_MatchesWindow_ReturnsNull() =>
        Assert.Null(Geometry.ContentFor(Window, Window, 1));

    [Fact] public void ViewChild_FullHeightButNarrower_IsNotARing() =>
        Assert.Equal(
            new RectD(0, 0, 1903, 1080),
            Geometry.ContentFor(Window, new RectD(0, 0, 1903, 1080), 1, ringPx: 8));

    // Bottom-only ink: a horizontal scroll bar at the bottom, not a symmetric ring.
    [Fact] public void BottomOnlyCrop_IsKept() =>
        Assert.Equal(
            new RectD(0, 0, 1920, 1063),
            Geometry.ContentFor(Window, new RectD(0, 0, 1920, 1063), 1, ringPx: 8));

    // PowerPoint draws the scroll bar as a child window (NUIScrollbar / NetUIHWND) over the edge of
    // the slide area. Its ink is what has to be cut; the slide itself is untouched.
    [Fact] public void ScrollBarInk_RightEdge_IsCut() =>
        Assert.Equal(
            new RectD(0, 0, 1903, 1080),
            Geometry.CutScrollBarInk(Window, new[] { new RectD(1903, 0, 17, 1080) }));

    [Fact] public void ScrollBarInk_TopEdge_IsCut() =>
        Assert.Equal(
            new RectD(0, 17, 1920, 1063),
            Geometry.CutScrollBarInk(Window, new[] { new RectD(0, 0, 1920, 17) }));

    [Fact] public void ScrollBarInk_BottomEdge_IsCut() =>
        Assert.Equal(
            new RectD(0, 0, 1920, 1063),
            Geometry.CutScrollBarInk(Window, new[] { new RectD(0, 1063, 1920, 17) }));

    [Fact] public void ScrollBarInk_BothEdges_AreCut() =>
        Assert.Equal(
            new RectD(0, 0, 1903, 1063),
            Geometry.CutScrollBarInk(Window, new[] { new RectD(1903, 0, 17, 1080), new RectD(0, 1063, 1920, 17) }));

    // A short bar at the edge (a thumbnail arrow, a corner widget) is not a scroll bar.
    [Fact] public void ScrollBarInk_CornerOnly_IsIgnored() =>
        Assert.Null(Geometry.CutScrollBarInk(Window, new[] { new RectD(1903, 0, 17, 20) }));

    [Fact] public void ScrollBarInk_NoBars_ReturnsNull() =>
        Assert.Null(Geometry.CutScrollBarInk(Window, new RectD[0]));

    [Fact] public void ScrollBarInk_TinyInk_IsIgnored() =>
        Assert.Null(Geometry.CutScrollBarInk(Window, new[] { new RectD(1915, 0, 5, 1080) }));

    [Fact] public void ScrollBarInk_OutsideTheWindow_IsIgnored() =>
        Assert.Null(Geometry.CutScrollBarInk(Window, new[] { new RectD(2500, 0, 17, 1080) }));

    // Exactly the children of a live PowerPoint window-mode show (slide pane + bar + its overlay).
    [Fact] public void ScrollBarInk_RealShowChildren_IsCut() =>
        Assert.Equal(
            new RectD(0, 0, 1903, 1080),
            Geometry.CutScrollBarInk(Window, new[]
            {
                new RectD(0, 0, 1920, 1080),      // MDIClient: the slide pane
                new RectD(-8, -31, 1936, 1119),   // mdiClass: larger than the window
                new RectD(1903, 0, 17, 1080),     // NetUIHWND
                new RectD(1903, 0, 17, 1080)      // NUIScrollbar
            }));

    // Mirrors Native.WS_FRAME_BITS: WS_CAPTION, WS_SYSMENU, WS_THICKFRAME, WS_VSCROLL|
    // WS_MINIMIZEBOX (same value), WS_HSCROLL, WS_MAXIMIZEBOX (same value), WS_BORDER|WS_DLGFRAME.
    const int FrameBits = 0x00C00000 | 0x00040000 | 0x00080000 | 0x00020000 | 0x00010000 | 0x00100000 | 0x00800000;

    [Theory]
    [InlineData(0x00100000)] // WS_VSCROLL | WS_HSCROLL
    [InlineData(0x00040000)] // WS_SYSMENU
    [InlineData(0x00080000)] // WS_THICKFRAME
    [InlineData(0x00800000)] // WS_BORDER | WS_DLGFRAME
    public void NeedsReframe_DetectsFrameBits(int bit) =>
        Assert.True(Geometry.NeedsReframe(bit, FrameBits));

    [Fact] public void NeedsReframe_DetectsCaptionBit() =>
        Assert.True(Geometry.NeedsReframe(0x00C00000, FrameBits));

    [Fact] public void NeedsReframe_CleanStyle() =>
        Assert.False(Geometry.NeedsReframe(0x10000000, FrameBits));
}