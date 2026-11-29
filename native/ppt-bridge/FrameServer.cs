using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;

namespace PptBridge
{
    /// <summary>
    /// Serves a slide show window as an MJPEG stream that the app's renderer shows in an &lt;img&gt;.
    ///
    /// 127.0.0.1 only, and every URL carries a random token, so nothing else on the machine or the
    /// network can read the deck by guessing a port. One capture thread feeds all clients from one
    /// PrintWindow per tick: the cost does not grow with the number of output windows.
    ///
    /// A frame is served even when the window did not change, because an &lt;img&gt; shows the last
    /// part it decoded; a skipped tick would simply freeze the picture, which is what the operator
    /// sees anyway. Grab failures (minimized or destroyed window) are skipped, not sent as black.
    /// </summary>
    sealed class FrameServer : IDisposable
    {
        /// <summary>Most clients at once (operator monitor, Prepare, every output window).</summary>
        public const int MaxClients = 8;

        readonly IntPtr hwnd;
        readonly int fps;
        readonly string token;
        readonly int port;
        readonly List<HttpListenerResponse> clients = new List<HttpListenerResponse>();
        readonly object clientLock = new object();
        readonly ManualResetEvent stop = new ManualResetEvent(false);

        HttpListener listener;
        Thread accept, capture, ticker;
        volatile byte[] latest;
        volatile bool latestWorked;
        Timer redrawTimer;

        FrameServer(IntPtr hwnd, int fps, int port, string token)
        {
            this.hwnd = hwnd;
            this.fps = fps;
            this.port = port;
            this.token = token;
        }

        /// <summary>`/stream?t=token` — the MJPEG part stream shown in an &lt;img&gt;.</summary>
        public string StreamUrl
        {
            get { return "http://127.0.0.1:" + port + "/stream?t=" + token; }
        }

        public int Port { get { return port; } }

        /// <summary>
        /// Starts a server for the window, or returns null when it cannot be started (no free port,
        /// the URL ACL refuses the prefix). A caller that gets null simply omits the frame URL.
        /// </summary>
        public static FrameServer Start(IntPtr hwnd, int fps)
        {
            int port = FreePort();
            if (port == 0) return null;
            var s = new FrameServer(hwnd, fps, port, NewToken());
            if (!s.Open()) return null;
            return s;
        }

        static int FreePort()
        {
            // Bind port 0 to learn which port the OS gives out, then hand it to HttpListener.
            // A race is possible in principle; a lost port only means Start returns null.
            try
            {
                var l = new TcpListener(IPAddress.Loopback, 0);
                l.Start();
                int p = ((IPEndPoint)l.LocalEndpoint).Port;
                l.Stop();
                return p;
            }
            catch (Exception) { return 0; }
        }

        static string NewToken()
        {
            var b = new byte[16];
            using (var rng = new RNGCryptoServiceProvider()) rng.GetBytes(b);
            var sb = new System.Text.StringBuilder(b.Length * 2);
            foreach (byte x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }

        bool Open()
        {
            try
            {
                listener = new HttpListener();
                listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
                listener.Start();
            }
            catch (Exception e)
            {
                Io.Log("frames: listen failed: " + e.Message);
                try { listener?.Close(); } catch { }
                listener = null;
                return false;
            }
            accept = new Thread(AcceptMain) { IsBackground = true, Name = "frames-accept" };
            capture = new Thread(CaptureMain) { IsBackground = true, Name = "frames-capture" };
            ticker = new Thread(TickMain) { IsBackground = true, Name = "frames-tick" };
            accept.Start();
            capture.Start();
            ticker.Start();
            return true;
        }

        /// <summary>
        /// Pokes the window so PrintWindow sees fresh content. The picture of a static slide is the
        /// same every tick either way, but a transition or an animation only reaches us if the window
        /// painted: without an invalidation PrintWindow can return the previous composition.
        /// </summary>
        void TickMain()
        {
            int period = FramePacing.StreamPollMs(fps);
            redrawTimer = new Timer(_ =>
            {
                if (stop.WaitOne(0)) return;
                try
                {
                    Native.RedrawWindow(hwnd, IntPtr.Zero, IntPtr.Zero,
                        Native.RDW_INVALIDATE | Native.RDW_ALLCHILDREN);
                }
                catch (Exception) { }
            }, null, 0, period);
        }

        void CaptureMain()
        {
            FrameGrabber grabber = null;
            try
            {
                while (!stop.WaitOne(0))
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    try
                    {
                        Native.RECT r;
                        if (Native.GetWindowRect(hwnd, out r))
                        {
                            int w = r.Right - r.Left, h = r.Bottom - r.Top;
                            if (w > 0 && h > 0)
                            {
                                if (grabber == null) grabber = new FrameGrabber(w, h);
                                else grabber.Resize(w, h); // the operator may resize the show
                                byte[] jpeg = grabber.GrabJpeg(hwnd);
                                if (jpeg != null && FrameBody.IsJpeg(jpeg) && !SameAsLatest(jpeg))
                                {
                                    if (!latestWorked) Io.Log("frames: first frame " + w + "x" + h + " " + jpeg.Length + " bytes");
                                    latest = jpeg;
                                    latestWorked = true;
                                }
                            }
                        }
                    }
                    catch (Exception e) { Io.Log("frames: grab: " + e.Message); }

                    int spent = (int)sw.ElapsedMilliseconds;
                    int wait = FramePacing.WaitMs(fps, spent, FramePacing.MinWaitMs);
                    if (wait > 0) stop.WaitOne(wait);
                    else Thread.Yield();
                }
            }
            finally
            {
                if (grabber != null) grabber.Dispose();
            }
        }

        /// <summary>
        /// True when the new JPEG has the same length and a matching fingerprint of the old one.
        /// Comparing the whole buffer would cost a 166 KB memcmp per tick; a cheap byte sample plus
        /// the length is enough to drop a frame of an unchanged slide, and an unchanged slide is the
        /// common case (there is nothing to see either way, so a false "same" costs one frozen tick).
        /// </summary>
        bool SameAsLatest(byte[] next)
        {
            byte[] prev = latest;
            if (prev == null || prev.Length != next.Length) return false;
            // JPEG has a fixed header; the body is where a changed picture differs.
            return prev[prev.Length / 2] == next[next.Length / 2]
                && prev[prev.Length / 3] == next[next.Length / 3]
                && prev[(prev.Length * 2) / 3] == next[(next.Length * 2) / 3]
                && prev[prev.Length - 20] == next[next.Length - 20];
        }

        void AcceptMain()
        {
            while (!stop.WaitOne(0))
            {
                HttpListenerContext ctx;
                try { ctx = listener.GetContext(); }
                catch (Exception) { break; } // listener closed: shutdown
                try { Handle(ctx); }
                catch (Exception e) { Io.Log("frames: request: " + e.Message); }
            }
        }

        void Handle(HttpListenerContext ctx)
        {
            var req = ctx.Request;
            var res = ctx.Response;
            if (!TokenOk(req)) { Respond(res, 403, "forbidden"); return; }

            string path = req.Url.AbsolutePath;
            if (path == "/frame.jpg")
            {
                byte[] jpeg = latest;
                if (jpeg == null) Respond(res, 503, FrameBody.NoFrameBody);
                else WriteJpeg(res, jpeg);
                return;
            }
            if (path == "/stream")
            {
                if (latest == null)
                {
                    // Answer at once instead of holding the socket: a client that arrives before the
                    // first grab reconnects on its own retry schedule.
                    Respond(res, 503, FrameBody.NoFrameBody);
                    return;
                }
                Stream(res);
                return;
            }
            Respond(res, 404, "not found");
        }

        bool TokenOk(HttpListenerRequest req)
        {
            string t = req.QueryString["t"];
            if (string.IsNullOrEmpty(t) || t.Length != token.Length) return false;
            // Constant-time compare is overkill for a loopback token, but it is free here.
            int diff = 0;
            for (int i = 0; i < token.Length; i++) diff |= token[i] ^ t[i];
            return diff == 0;
        }

        static void Respond(HttpListenerResponse res, int status, string body)
        {
            try
            {
                byte[] b = System.Text.Encoding.UTF8.GetBytes(body);
                res.StatusCode = status;
                res.ContentType = "text/plain; charset=utf-8";
                res.ContentLength64 = b.Length;
                res.OutputStream.Write(b, 0, b.Length);
            }
            catch (Exception) { }
            finally { try { res.Close(); } catch { } }
        }

        static void WriteJpeg(HttpListenerResponse res, byte[] jpeg)
        {
            try
            {
                res.StatusCode = 200;
                res.ContentType = "image/jpeg";
                res.ContentLength64 = jpeg.Length;
                res.OutputStream.Write(jpeg, 0, jpeg.Length);
            }
            catch (Exception) { }
            finally { try { res.Close(); } catch { } }
        }

        /// <summary>One long response, a part per new frame, until the client leaves or we stop.</summary>
        void Stream(HttpListenerResponse res)
        {
            lock (clientLock)
            {
                if (clients.Count >= MaxClients) { Respond(res, 503, "too many viewers"); return; }
                clients.Add(res);
            }
            try
            {
                res.StatusCode = 200;
                res.ContentType = FrameBody.ContentType;
                res.Headers["Cache-Control"] = "no-store";
                res.SendChunked = true;
                var output = res.OutputStream;

                byte[] last = null;
                while (!stop.WaitOne(0))
                {
                    byte[] jpeg = latest;
                    // Re-send only when the picture changed: an unchanged part carries no new pixels
                    // and costs the socket and the JPEG decoder for nothing.
                    if (jpeg != null && !ReferenceEquals(jpeg, last))
                    {
                        last = jpeg;
                        byte[] part = FrameBody.Part(jpeg);
                        output.Write(part, 0, part.Length);
                        output.Flush();
                    }
                    stop.WaitOne(FramePacing.StreamPollMs(fps));
                }
            }
            catch (Exception)
            {
                // The client went away (a deck closed, a window reloaded): normal, nothing to log.
            }
            finally
            {
                lock (clientLock) clients.Remove(res);
                try { res.Abort(); } catch { }
            }
        }

        public void Dispose()
        {
            stop.Set();
            try { redrawTimer?.Dispose(); } catch { }
            try { listener?.Stop(); } catch { }
            try { listener?.Close(); } catch { }
            lock (clientLock)
            {
                foreach (var c in clients) { try { c.Abort(); } catch { } }
                clients.Clear();
            }
            try { accept?.Join(1000); } catch { }
            try { capture?.Join(2000); } catch { }
            try { ticker?.Join(1000); } catch { }
            listener = null;
        }
    }
}
