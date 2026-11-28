import { useEffect, useState } from 'react'
import { FrameLayer } from './FrameLayer'
import { StreamLayer, type StreamLayerProps } from './StreamLayer'

/** Main knows the frame stream only once the session is open: ask again for a moment. */
const FRAMES_RETRIES = 5
const FRAMES_RETRY_MS = 250

/**
 * A slide layer for a native deck: the helper's PrintWindow frames when it serves them (no mouse
 * pointer in the picture), the desktop capture otherwise (macOS, or a helper that could not grab).
 *
 * The lookup runs before any capture starts: a desktop capture started "just in case" would
 * already draw the pointer into the first frames and the ready gate would reveal them.
 */
export function NativeLayer(props: StreamLayerProps): React.JSX.Element {
  const { source, id, poster } = props
  const [frames, setFrames] = useState<string | null | undefined>(undefined)

  useEffect(() => {
    if (source !== 'desktop') return
    let alive = true
    void (async () => {
      for (let i = 0; i <= FRAMES_RETRIES; i++) {
        try {
          const url = await window.api.slideshowFrames(id)
          if (!alive) return
          if (url) {
            setFrames(url)
            return
          }
        } catch {
          // A Prepare window refuses the call; the layer then captures the window itself.
        }
        await new Promise((r) => setTimeout(r, FRAMES_RETRY_MS))
      }
      if (alive) setFrames(null)
    })()
    return () => {
      alive = false
    }
  }, [source, id])

  if (source !== 'desktop') return <StreamLayer {...props} />
  if (frames === undefined) {
    // Brief, while the URL is looked up: the poster, never black.
    return (
      <div className="stream-layer" data-source={source} data-poster="true">
        <img src={poster} alt="" draggable={false} />
      </div>
    )
  }
  if (!frames) return <StreamLayer {...props} />
  return (
    <FrameLayer
      url={frames}
      id={id}
      poster={poster}
      paused={props.paused}
      generation={props.generation}
      onReady={props.onReady}
      onFrame={props.onFrame}
      onEnded={props.onEnded}
      onFailed={props.onFailed}
      label={props.label}
    />
  )
}
