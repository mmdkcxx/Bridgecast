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