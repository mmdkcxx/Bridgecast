# ppt-bridge

`ppt-bridge.exe` drives the real PowerPoint for the native slide show (spec
`docs/superpowers/specs/2026-10-27-native-slideshow-design.md`, section 2). C#, .NET Framework 4.8
(present on Windows 10/11), PowerPoint through late-bound COM (`dynamic`), no PIA needed.

**Status: run on Windows 11 with PowerPoint 16 and a real deck** for the window geometry, the scroll bar
crop and the frame endpoint: a playing deck's window has its frame and scroll bar stripped, its crop is
measured, and `PrintWindow` frames reach the app with no mouse pointer in them. The rest still has to be
checked on a Windows device (`sample-anim.pptx`: steps, After Previous, trigger, Morph, video, hidden
slide, Prev, kill `POWERPNT.EXE` while live) — in particular the audio capture path.

## Build

```bash
scripts/build-ppt-bridge.sh        # or: npm run build:bridge
# = dotnet build native/ppt-bridge/PptBridge.csproj -c Release
# output: native/ppt-bridge/bin/Release/net48/ppt-bridge.exe (+ .exe.config)

# the frame/crop geometry has no Win32 in it and is unit tested on any OS:
dotnet test native/ppt-bridge/Geometry.Tests/Geometry.Tests.csproj
```

Works on Linux/macOS/Windows with the .NET SDK (reference assemblies come from the NuGet package
`Microsoft.NETFramework.ReferenceAssemblies`). `electron-builder.yml` ships the output as
`resources/ppt-bridge/` (Windows build); in dev the app starts it from the path above.

## Protocol

One JSON object per line on stdin (requests) and stdout (replies, events), UTF-8. stderr is
diagnostics only. Parser: `src/main/slideshow/bridge-protocol.ts`; engine:
`src/main/slideshow/powerpoint-engine.ts`.

| Request | Arguments | Reply (besides `id`, `ok`) |
| --- | --- | --- |
| `open` | `deckId`, `file`, `width`, `height` (px), `dpi` (96), `x`, `y` (px), `behind` (true), `frameFps` (optional, default 15; 0 = uncapped, the grab is the limiter, ~36 fps at 1080p) | `windowId` (HWND, decimal), `slides`, `audio` (`pipe`/`fallback`/`device`), `audioPipe`, `crop` (optional `[x,y,w,h]`, fractions of the window; only when an edge has to be cut), `frames` (optional URL, see below) |
| `next` / `prev` | `deckId` | none; position is reported as an event |
| `goto` | `deckId`, `index` (0-based) | none |
| `close` | `deckId` | none |
| `edit` | `file` (`edit.<ext>`) | none; opens a normal editable window |
| `setVolume` | `volume` 0..1 | `applied` (`session`/`ignored`/`none`) |
| `ping` | none | `busy` |

Failures: `{"id":N,"ok":false,"code":"...","message":"..."}` (codes: `noapp`, `notfound`, `password`,
`open`, `nosession`, `range`, `ended`, `args`, `unknown`, `error`).

Events (no `id`):

- `{"event":"position","deckId","index","step","clicks"}`: `index` is 0-based (`View.CurrentShowPosition - 1`),
  `step` = `View.GetClickIndex()`, `clicks` = `View.GetClickCount()`. Emitted when it changes after a
  command and by a poll every 50 ms (After Previous, triggers, auto-advance; late-bound COM cannot hook
  `SlideShowNextSlide`/`SlideShowNextClick`, so the position is polled and verified after every command).
- `{"event":"error","deckId","message"}`: the show of that deck closed or broke.
- `{"event":"app","pid","owned"}`: the PowerPoint process the bridge uses; `owned` is true only when the
  bridge launched it (no `POWERPNT.EXE` existed before). Sent once, after creating/attaching the COM object.
- `{"event":"exited"}`: PowerPoint died (RPC disconnected). The bridge exits right after.

Closing stdin is the shutdown signal: shows are closed, audio is stopped, PowerPoint is quit only if the
bridge launched it and no other presentation is open. The bridge force-exits 8 s after stdin closed.

### Hang detection

The reader thread answers `ping` itself, without COM (`PingPolicy.cs`). It does **not** answer when:

- a short command or the position poll has been stuck in COM for more than 1 s;
- `open`/`edit` has run for more than 20 s (a slow `Presentations.Open` is fine, a forever one is not);
- a PowerPoint window known to the bridge (main window, show windows) is hung:
  `IsHungAppWindow` or `SendMessageTimeout(WM_NULL, SMTO_ABORTIFHUNG, 500 ms)` fails.

The app's heartbeat (3 s) then falls back to still images, also when the next deck is being preloaded.
When the app has to stop a helper that does not end after closing stdin (5 s) it kills **only the helper
process**. A PowerPoint that the bridge launched and that hangs is **never killed automatically**: PowerPoint
is one instance per user, so the operator may have opened their own file in it after the bridge started
(`owned` is fixed at launch), and a hung PowerPoint cannot report which presentations it holds. A kill could
destroy unsaved work. After such a hang the operator closes that PowerPoint themselves; the show keeps
running as still images meanwhile. The `app` event (pid, owned) is informational only.

## What `open` does

1. Deletes the `Zone.Identifier` stream of the file (no Protected View).
2. `Presentations.Open(path, ReadOnly: true, Untitled: false, WithWindow: false)`; `DisplayAlerts = ppAlertsNone`
   only around Open / Run / Close, the previous value is always restored (try/finally).
3. `ShowType = ppShowTypeWindow` (= 2; 1 is the full-screen Speaker show), read back and the open fails if it
   is not 2, `ShowPresenterView = false`, `LoopUntilStopped = false`,
   `AdvanceMode = ppSlideShowUseSlideTimings`, `View.PointerType = ppSlideShowPointerAlwaysHidden`.
4. Window size = Canvas in points (a window that cannot be sized fails the open) (`px * 72 / dpi`). The tool-window style (no taskbar, no Alt+Tab, no
   activation) is set, the window goes to the bottom of the Z order (`behind`; the spike decides whether
   it should be off screen instead via `x`/`y`), and the focus goes back to the previous foreground window.
5. Next on the last click of the last shown slide is a no-op (it would end the show).

## Frame and scroll bar

`ApplyFrame` strips `WS_CAPTION | WS_SYSMENU | WS_HSCROLL | WS_VSCROLL | WS_THICKFRAME |
WS_MINIMIZEBOX | WS_MAXIMIZEBOX | WS_BORDER | WS_DLGFRAME` and sets the client area to exactly the
Canvas. A window-mode show may put the frame back (after `Run`, on a resize, on a slide change), so
once a second `EnforceFrames` reads the style and re-applies the frame only when one of those bits
came back; it never moves the window otherwise.

The same tick re-measures the show (`MeasureSlide`): a window-mode show draws the slide in its largest
visible child window, and a scroll bar PowerPoint draws inside the client area (or a letterbox)
shrinks that child. The child's rect relative to the window is the crop; the reply reports it as
`crop` only when it differs by more than 1 px, and the symmetric-ring guard keeps a letterbox that is
part of the slide area from being cut. The app applies it exactly like the macOS title-bar crop
(`slideshow:crop` + `cropStyle`), so a full-frame window never gets a crop. A failed measurement
means "no crop", never the last one.

## Frames for the app (no mouse pointer)

The app cannot capture the show window itself: Chromium's Windows desktop capture composites the mouse
pointer into the picture whenever the pointer is inside the captured window, and a slide show window
cannot be parked off screen the way the web deck's window is (PowerPoint has to draw it). So the bridge
captures **its own** window and serves the frames, and the renderer shows them instead of a desktop
capture. `PrintWindow(hwnd, hdc, PW_RENDERFULLCONTENT)` asks the window to paint itself into our DIB; the
pointer is never part of a window's painting, so it cannot appear in the frame. Measured on a 1920x1080
window: 41.5 fps into a raw DIB, ~2.3 ms of PowerPoint CPU per grab.

`open` replies `frames` with `http://127.0.0.1:<port>/stream?t=<token>` when the endpoint started, and
omits the key when it did not. A missing `frames` is normal, never an error: the app keeps its desktop
capture (and its pointer). macOS has no such endpoint and keeps `getDisplayMedia`.

- **Loopback only, token on every URL.** The listener binds `127.0.0.1`, never `+` or `*`, and each URL
  carries a random 16-byte token compared in constant time. Another program on the machine cannot read
  the deck by guessing the port.
- **One grab per tick, all clients get the same bytes.** The capture thread (`FrameServer.cs`) runs at
  `frameFps` and publishes the latest JPEG; connected clients are fed from that one buffer, so the cost
  does not grow with the number of output windows (capped at 8 clients).
- **`/stream`** is `multipart/x-mixed-replace; boundary=frame`, one part per change. An `<img>` renders
  this body and repaints on each part, so the renderer needs no frame parser, no `MessagePort` and no
  canvas loop. `load` fires once, on the first part; that is the ready gate.
- **`/frame.jpg`** is the latest frame as `image/jpeg`, so a reconnect can paint at once.
- **Only changes are sent.** An unchanged slide produces a near-identical JPEG; the fingerprint check
  in `SameAsLatest` drops it, so a static slide costs almost no bandwidth and no decode work.
- **A static slide is not a stall.** The capture thread also pokes the window with `RedrawWindow`
  each tick, because `PrintWindow` can otherwise return the previous composition and miss a transition
  or an animation frame.
- **Skipped, never black.** A failed grab (a minimized or destroyed window) skips the tick; the client
  keeps showing the last frame it decoded.
- **Frames are uncropped on purpose.** The endpoint serves the whole window; cutting the scroll bar
  band and the letterbox stays the renderer's job (`crop`, above), one code path for both helpers.
- **No `System.Drawing.Bitmap` round trip in the capture loop.** `FrameGrabber` keeps a reusable top-down
  32bpp `CreateDIBSection` and only re-creates it when the window's size changes (the operator can
  resize the show while it is live).

`frames:grab`/`frames:start` failures are logged to stderr and never fail the `open`.

## PowerPoint ownership

PowerPoint is one process. The bridge sets `ownsApp` only if no `POWERPNT.EXE` existed before it created
the COM object. The bridge never kills a PowerPoint process. A foreign PowerPoint is used and left running;
its own presentations are never closed, its alerts setting, volume and mute state are not changed, and its
sound is neither captured nor changed (`open` replies `audio:"device"`, `setVolume` fails with
`foreignapp`; the app shows "PowerPoint sound plays on this PC's default device only.").

## Audio

`Audio.cs` is isolated; any failure there only means `audio: "fallback"` in the `open` reply.

- Main path: WASAPI process loopback. `ActivateAudioInterfaceAsync` on `VAD\Process_Loopback` with
  `AUDIOCLIENT_ACTIVATION_PARAMS` (`PROCESS_LOOPBACK`, `INCLUDE_TARGET_PROCESS_TREE`, PowerPoint pid) in a
  `VT_BLOB` PROPVARIANT, `IAudioClient.Initialize` with `LOOPBACK | EVENTCALLBACK | AUTOCONVERTPCM` and an
  explicit 48 kHz stereo float format, `IAudioCaptureClient` packets. Needs Windows 10 2004 or later.
- The PCM (interleaved float32 little-endian, 48 kHz, 2 channels, raw, no header) goes to the named pipe
  `\\.\pipe\pptshare-audio-<bridge pid>` (reported as `audioPipe`). While no reader is connected, frames
  are dropped. Task 6 connects the reader.
- Only for a PowerPoint the bridge launched. With the capture running, the local sound is muted only when
  `PPT_BRIDGE_LOCAL_MUTE=1` (off by default until Windows shows that muting the session does not silence the
  loopback capture); `setVolume` is ignored while capturing (the level is applied in the output window).
- Fallback (`audio:"fallback"`, bridge-launched PowerPoint): `setVolume` sets the master volume of the
  PowerPoint audio sessions (`IAudioSessionManager2`, `ISimpleAudioVolume`).
- Whenever the level or mute is changed, the original level and mute state are remembered and written to
  `%LOCALAPPDATA%\Bridgecast\audio-restore.json`. They are put back before the shows are closed on a clean
  shutdown. `ppt-bridge.exe --restore-audio` (one-shot, no COM for PowerPoint itself) restores them for any
  session of the same application that exists; the app runs it at engine start and after an abnormal helper
  exit (crash, hang kill). It can only restore a session that exists; otherwise the entry stays in the file
  (deleted after restore or after 7 days).
