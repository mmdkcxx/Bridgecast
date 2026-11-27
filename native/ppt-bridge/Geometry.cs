using System;

namespace PptBridge
{
    /// <summary>A rectangle in pixels, window-relative. Immutable in practice: Normalize returns a copy.</summary>
    public struct RectD : IEquatable<RectD>
    {
        public readonly double X, Y, W, H;

        public RectD(double x, double y, double w, double h)
        {
            X = x; Y = y; W = w; H = h;
        }

        /// <summary>The same rectangle with a positive width and height; the offset is kept.</summary>
        public RectD Normalize()
        {
            return new RectD(X, Y, Math.Abs(W), Math.Abs(H));
        }

        public bool Equals(RectD o) { return X.Equals(o.X) && Y.Equals(o.Y) && W.Equals(o.W) && H.Equals(o.H); }
        public override bool Equals(object o) { return o is RectD && Equals((RectD)o); }
        public override int GetHashCode()
        {
            unchecked { return (((X.GetHashCode() * 397) ^ Y.GetHashCode()) * 397 ^ W.GetHashCode()) * 397 ^ H.GetHashCode(); }
        }
        public override string ToString() { return "(" + X + "," + Y + " " + W + "x" + H + ")"; }
    }

    /// <summary>Pure geometry of the slide inside a captured window. No Win32 here, so it is unit tested.</summary>
    public static class Geometry
    {
        /// <summary>
        /// The part of <paramref name="window"/> that holds <paramref name="slide"/>, window-relative.
        /// Null when there is nothing worth cropping (the slide already fills the window within
        /// <paramref name="tolerancePx"/>), when a symmetric ring of at least <paramref name="ringPx"/>
        /// is present (a real frame or letterbox, not a scroll bar), or when the input is unusable.
        /// </summary>
        public static RectD? ContentFor(RectD window, RectD slide, double tolerancePx, double ringPx = 0)
        {
            window = window.Normalize();
            slide = slide.Normalize();
            if (!Finite(window) || !Finite(slide)) return null;
            if (window.W <= 0 || window.H <= 0 || slide.W <= 0 || slide.H <= 0) return null;

            double x0 = Math.Max(slide.X, window.X);
            double y0 = Math.Max(slide.Y, window.Y);
            double x1 = Math.Min(slide.X + slide.W, window.X + window.W);
            double y1 = Math.Min(slide.Y + slide.H, window.Y + window.H);
            var content = new RectD(x0 - window.X, y0 - window.Y, x1 - x0, y1 - y0);
            if (content.W <= 0 || content.H <= 0) return null;

            double left = content.X;
            double top = content.Y;
            double right = window.W - (content.X + content.W);
            double bottom = window.H - (content.Y + content.H);
            if (left <= tolerancePx && top <= tolerancePx && right <= tolerancePx && bottom <= tolerancePx)
                return null;

            double ring = Math.Min(Math.Min(left, top), Math.Min(right, bottom));
            if (ringPx > 0 && ring >= ringPx &&
                Math.Abs(left - ring) <= 2 * tolerancePx && Math.Abs(top - ring) <= 2 * tolerancePx &&
                Math.Abs(right - ring) <= 2 * tolerancePx && Math.Abs(bottom - ring) <= 2 * tolerancePx)
                return null;

            return content;
        }

        /// <summary>True when the window style carries any of the frame bits that must stay stripped.</summary>
        public static bool NeedsReframe(int style, int frameBits)
        {
            return (style & frameBits) != 0;
        }

        /// <summary>
        /// The window minus the ink of the scroll-bar child windows PowerPoint draws over its edges.
        /// A bar counts only when it hugs one edge and spans most of that edge (a thumbnail arrow or a
        /// corner widget does not); the slide itself is never cut. Null when no bar is found.
        /// </summary>
        public static RectD? CutScrollBarInk(RectD window, RectD[] bars)
        {
            if (bars == null || bars.Length == 0) return null;
            window = window.Normalize();
            if (window.W <= 0 || window.H <= 0) return null;

            double left = 0, top = 0, right = window.W, bottom = window.H;
            bool cut = false;
            const double Edge = 2;      // a bar starts within this many pixels of the edge
            const double MinSpan = 0.6; // and covers this much of it
            const double MinThick = 6;  // a 1-2 px shadow is not a scroll bar
            const double MaxThick = 40; // a slide pane is far thicker than a scroll bar across its edge

            foreach (var b in bars)
            {
                if (!Finite(b) || b.W <= 0 || b.H <= 0) continue;
                double x0 = b.X, y0 = b.Y, x1 = b.X + b.W, y1 = b.Y + b.H;
                // Only ink that lies on this window's edges counts.
                if (x1 <= 0 || y1 <= 0 || x0 >= window.W || y0 >= window.H) continue;

                bool vertical = b.H >= MinSpan * window.H && b.W >= MinThick;
                bool horizontal = b.W >= MinSpan * window.W && b.H >= MinThick;
                // A bar that is both (a full-height edge widget) belongs to the edge it is thinner on.
                if (vertical && horizontal) horizontal = b.W > b.H;
                // The slide pane itself can reach the edges too (it is the thing underneath); a bar
                // hugs an edge and is thin across it, so never let a pane-sized rect cut anything.
                if (vertical && !horizontal && b.W > MaxThick) continue;
                if (horizontal && b.H > MaxThick) continue;

                if (vertical && !horizontal && x0 <= Edge) { left = Math.Max(left, x1); cut = true; }
                else if (vertical && !horizontal && x1 >= window.W - Edge) { right = Math.Min(right, x0); cut = true; }
                else if (horizontal && y0 <= Edge) { top = Math.Max(top, y1); cut = true; }
                else if (horizontal && y1 >= window.H - Edge) { bottom = Math.Min(bottom, y0); cut = true; }
            }

            if (!cut) return null;
            var content = new RectD(left, top, right - left, bottom - top);
            if (content.W <= 0 || content.H <= 0) return null;
            return content;
        }

        static bool Finite(RectD r)
        {
            return IsFinite(r.X) && IsFinite(r.Y) && IsFinite(r.W) && IsFinite(r.H);
        }

        static bool IsFinite(double n)
        {
            return !double.IsNaN(n) && !double.IsInfinity(n);
        }
    }
}