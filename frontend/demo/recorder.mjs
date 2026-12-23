import { spawn } from 'node:child_process'
import { existsSync, readdirSync } from 'node:fs'
import { join } from 'node:path'

/** Playwright's own cut-down ffmpeg (VP8/WebM only), already on the machine. */
export function findFfmpeg() {
  const root = join(process.env.LOCALAPPDATA ?? '', 'ms-playwright')
  for (const d of existsSync(root) ? readdirSync(root).filter((n) => n.startsWith('ffmpeg-')).sort().reverse() : []) {
    const exe = join(root, d, 'ffmpeg-win64.exe')
    if (existsSync(exe)) return exe
  }
  throw new Error('No ffmpeg found under ' + root)
}

/**
 * Records a page to WebM at a constant frame rate from the browser's screencast:
 * frames arrive only when something changes, so the latest one is repeated to keep time.
 */
export async function startRecording(page, file, { fps = 25, width = 1920, height = 1080, bitrate = '3M' } = {}) {
  const ff = spawn(findFfmpeg(), [
    '-loglevel', 'error', '-f', 'image2pipe', '-c:v', 'mjpeg', '-framerate', String(fps), '-i', 'pipe:0',
    '-an', '-c:v', 'libvpx', '-r', String(fps), '-qmin', '0', '-qmax', '40', '-crf', '6', '-b:v', bitrate,
    '-deadline', 'good', '-cpu-used', '4', '-auto-alt-ref', '0', '-threads', '4', '-y', file,
  ], { stdio: ['pipe', 'inherit', 'inherit'] })
  const cdp = await page.context().newCDPSession(page)
  let last = null
  cdp.on('Page.screencastFrame', async (f) => {
    last = Buffer.from(f.data, 'base64')
    try { await cdp.send('Page.screencastFrameAck', { sessionId: f.sessionId }) } catch { /* closing */ }
  })
  await cdp.send('Page.startScreencast', { format: 'jpeg', quality: 92, maxWidth: width, maxHeight: height, everyNthFrame: 1 })
  const t0 = performance.now()
  let written = 0
  const tick = () => {
    const due = Math.floor(((performance.now() - t0) / 1000) * fps)
    while (last && written < due) { ff.stdin.write(last); written++ }
  }
  const timer = setInterval(tick, 1000 / fps / 2)
  return {
    /** Seconds since recording started, for placing narration. */
    now: () => (performance.now() - t0) / 1000,
    async stop() {
      tick()
      clearInterval(timer)
      try { await cdp.send('Page.stopScreencast') } catch { /* page gone */ }
      ff.stdin.end()
      await new Promise((res, rej) => ff.on('close', (c) => (c === 0 ? res() : rej(new Error('ffmpeg exited ' + c)))))
      return written / fps
    },
  }
}
