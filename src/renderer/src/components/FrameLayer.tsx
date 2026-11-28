import { useEffect, useRef, useState } from 'react'
import { cropStyle, type CropRect } from '../../../shared/crop'

/** No first frame within this time: the layer shows its poster (and keeps trying). */
const FRAME_PENDING_MS = 3000
/** Waits before reconnecting after an error (the endpoint is gone: deck closed). */
const FRAME_RETRY_MS = [500, 1000, 2000, 4000, 5000]

/** The slide's part of the captured window; null = the whole window. */
async function fetchCrop(deckId: string): Promise<CropRect | null> {
  try {
    return await window.api.slideshowCrop(deckId)
  } catch {
    return null
  }
}

/** Main knows the crop only once the session is open: ask again for a moment before giving up. */
const CROP_RETRIES = 8
const CROP_RETRY_MS = 250

export interface FrameLayerProps {
  /** The helper's MJPEG endpoint (`http://127.0.0.1:<port>/stream?t=...`). */
  url: string
  /** The deck id, for the crop lookup. */
  id: string
  /** Shown when the stream fails or has not started (the deck's snapshot, or the slide's PNG). */
  poster: string
  /** Hold the last frame (Freeze, HOLD): the last painted picture stays on screen. */
  paused: boolean
  /** A new value reconnects (page back from a crash, or an error). */
  generation?: number
  /** The layer can go on screen: its first frame arrived, or its poster after a failure. */
  onReady(): void
  onFrame?(): void
  onEnded?(): void
  /** The stream failed (true) or works again (false). */
  onFailed?(failed: boolean): void
  label?: string
}

/**
 * A slide show frame stream in a slide layer.
 *
 * The frames come from the helper's PrintWindow endpoint, so the picture has no mouse pointer
 * in it (Chromium's desktop capture always draws one on Windows). The endpoint is an MJPEG
 * `multipart/x-mixed-replace` body, which an `<img>` renders and repaints on every part, so
 * no frame parser, MessagePort or canvas loop is needed.
 *
 * Freeze and HOLD copy the picture the `<img>` is showing right now (a `drawImage` of the live
 * element: an MJPEG image always holds its latest decoded part) onto the still canvas, which
 * then covers the live one. The copy has to happen at that moment, not in `load`: an MJPEG
 * stream fires `load` only once, on its first part. The stream itself stays connected, so
 * resuming needs no work, and a part that arrives while held only repaints the hidden
 * `<img>` underneath. Everything visible is therefore derived from props, and no state is set
 * from an effect body.
 *
 * `load` (the first part) is the ready gate. A later failure only shows the last frame
 * (`error` after a part does not fire while the stream is alive), so the poster is used only
 * when nothing ever arrived.
 */
export function FrameLayer(props: FrameLayerProps): React.JSX.Element {
  const { url, id, poster, paused, generation = 0, label } = props
  const latest = useRef(props)
  useEffect(() => {
    latest.current = props
  })

  const [ready, setReady] = useState(false)
  const [failed, setFailed] = useState(false)
  /** A reconnect counter: a new value makes `src` differ, so the `<img>` reloads. */
  const [attempt, setAttempt] = useState(0)
  const [crop, setCrop] = useState<{ key: string; rect: CropRect | null } | null>(null)
  const imgRef = useRef<HTMLImageElement>(null)
  const stillRef = useRef<HTMLCanvasElement>(null)
  const retry = useRef<ReturnType<typeof setTimeout> | null>(null)
  const attempts = useRef(0)

  const cropKey = `desktop:${id}`
  const cropped = cropStyle(crop && crop.key === cropKey ? crop.rect : null)
  const mediaStyle: React.CSSProperties | undefined = cropped
    ? { ...cropped, objectFit: 'fill' }
    : undefined

  let src = url
  if (generation > 0) src += `${src.includes('?') ? '&' : '?'}g=${generation}`
  if (attempt > 0) src += `${src.includes('?') ? '&' : '?'}r=${attempt}`
  const showPoster = !ready || failed

  // A native window's crop is only known once its session is open; keep asking for a moment.
  useEffect(() => {
    let alive = true
    void (async () => {
      for (let i = 0; i <= CROP_RETRIES; i++) {
        const rect = await fetchCrop(id)
        if (!alive) return
        if (rect) {
          setCrop({ key: `desktop:${id}`, rect })
          return
        }
        await new Promise((r) => setTimeout(r, CROP_RETRY_MS))
      }
    })()
    return () => {
      alive = false
    }
  }, [id])

  // Nothing on screen within FRAME_PENDING_MS: show the poster and keep the stream running.
  useEffect(() => {
    if (ready) return
    const t = setTimeout(() => {
      setFailed(true)
      latest.current.onFailed?.(true)
      setReady(true)
      latest.current.onReady()
    }, FRAME_PENDING_MS)
    return () => clearTimeout(t)
  }, [ready])

  useEffect(() => {
    return () => {
      if (retry.current) clearTimeout(retry.current)
    }
  }, [])

  // Freeze and HOLD: copy the frame on screen right now and let the canvas cover the stream.
  // DOM only — the held picture is an attribute, not state, so nothing re-renders.
  useEffect(() => {
    const c = stillRef.current
    if (!c) return
    const img = imgRef.current
    if (!paused) {
      c.removeAttribute('data-shown')
      return
    }
    if (!img || !img.naturalWidth || !img.naturalHeight) return
    if (c.width !== img.naturalWidth) c.width = img.naturalWidth
    if (c.height !== img.naturalHeight) c.height = img.naturalHeight
    const ctx = c.getContext('2d')
    if (!ctx) return
    ctx.drawImage(img, 0, 0, c.width, c.height)
    c.setAttribute('data-shown', '')
  }, [paused])

  const reconnect = (): void => {
    if (retry.current) return
    const wait = FRAME_RETRY_MS[Math.min(attempts.current, FRAME_RETRY_MS.length - 1)]
    retry.current = setTimeout(() => {
      retry.current = null
      setFailed(false)
      attempts.current++
      setAttempt(attempts.current)
    }, wait)
  }

  return (
    <div
      className="stream-layer"
      data-source="desktop"
      data-paused={String(paused)}
      data-poster={showPoster ? 'true' : undefined}
      style={cropped ? { overflow: 'hidden' } : undefined}
      data-crop={cropped ? 'true' : undefined}
      {...(label ? { role: 'img', 'aria-label': label } : {})}
    >
      <img
        key={src}
        ref={imgRef}
        src={src}
        alt=""
        draggable={false}
        style={mediaStyle}
        onLoad={() => {
          attempts.current = 0
          setFailed(false)
          latest.current.onFailed?.(false)
          if (!ready) {
            setReady(true)
            latest.current.onReady()
          }
          // Every part after the first does not fire `load`; the ready gate only needs the first.
          latest.current.onFrame?.()
        }}
        onError={() => {
          latest.current.onEnded?.()
          setFailed(true)
          if (!ready) {
            setReady(true)
            latest.current.onReady()
          }
          latest.current.onFailed?.(true)
          reconnect()
        }}
      />
      {/* The held frame (Freeze, HOLD): covers the live stream while `data-shown` is set. */}
      <canvas ref={stillRef} className="stream-still" style={mediaStyle} />
      {showPoster && <img src={poster} alt="" draggable={false} />}
    </div>
  )
}
