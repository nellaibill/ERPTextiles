// Presentation layer for the demo recording: captions, chapter cards, a visible mouse pointer and human-speed input.
// Everything here is drawn inside the page (it never touches the app), so it shows up in the screen recording.

/** Injected into every page load: draws the overlay and keeps the caption and pointer across navigations. */
function overlay() {
  if (window.__demo) return
  const css = `
    #demo-cap { position: fixed; left: 50%; bottom: 22px; transform: translateX(-50%); max-width: 78%; z-index: 2147483646; pointer-events: none;
      background: rgba(15, 23, 42, .90); color: #fff; font: 500 19px/1.45 'Segoe UI', system-ui, sans-serif; padding: 12px 22px 13px; border-radius: 12px;
      box-shadow: 0 8px 28px rgba(0,0,0,.28); transition: opacity .25s; text-align: center; }
    #demo-cap.top { bottom: auto; top: 70px; }
    #demo-cap .tag { display: block; font: 700 11.5px/1.4 'Segoe UI', sans-serif; letter-spacing: .12em; text-transform: uppercase; color: #a5b4fc; margin-bottom: 3px; }
    #demo-cap:empty, #demo-cap.hidden { opacity: 0; }
    #demo-card { position: fixed; inset: 0; z-index: 2147483647; pointer-events: none; display: flex; flex-direction: column; justify-content: center;
      align-items: center; color: #fff; font-family: 'Segoe UI', system-ui, sans-serif; background: radial-gradient(circle at 30% 20%, #4338ca 0%, #1e1b4b 55%, #0f0c29 100%);
      opacity: 0; transition: opacity .45s; text-align: center; }
    #demo-card.on { opacity: 1; }
    #demo-card .no { font: 700 18px/1 'Segoe UI'; letter-spacing: .3em; color: #a5b4fc; margin-bottom: 18px; text-transform: uppercase; }
    #demo-card .t { font: 700 54px/1.15 'Segoe UI'; max-width: 80%; }
    #demo-card .s { font: 400 23px/1.5 'Segoe UI'; color: #c7d2fe; margin-top: 18px; max-width: 70%; }
    #demo-card ul { list-style: none; padding: 0; margin: 26px 0 0; columns: 2; column-gap: 70px; text-align: left; font: 400 19px/1.9 'Segoe UI'; color: #e0e7ff; }
    #demo-card li b { color: #a5b4fc; display: inline-block; width: 34px; }
    #demo-ptr { position: fixed; z-index: 2147483647; pointer-events: none; width: 26px; height: 26px; margin: -3px 0 0 -3px; left: -100px; top: -100px;
      background: no-repeat center/contain url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24'%3E%3Cpath d='M4 2l15 11.5-6.6.9 3.9 7.3-2.6 1.3-3.8-7.4L4 20z' fill='%23111' stroke='%23fff' stroke-width='1.6' stroke-linejoin='round'/%3E%3C/svg%3E");
      filter: drop-shadow(0 2px 3px rgba(0,0,0,.35)); }
    .demo-ripple { position: fixed; z-index: 2147483646; pointer-events: none; width: 44px; height: 44px; margin: -22px 0 0 -22px; border-radius: 50%;
      border: 3px solid #6366f1; background: rgba(99, 102, 241, .18); animation: demo-ripple .55s ease-out forwards; }
    @keyframes demo-ripple { from { transform: scale(.35); opacity: 1 } to { transform: scale(1.5); opacity: 0 } }
    #demo-print { position: fixed; right: 26px; top: 70px; z-index: 2147483646; pointer-events: none; width: 470px; font-family: 'Segoe UI', sans-serif;
      opacity: 0; transform: translateY(-12px); transition: opacity .35s, transform .35s; }
    #demo-print.on { opacity: 1; transform: none; }
    #demo-print .hd { background: #1e1b4b; color: #fff; font: 600 14px/1 'Segoe UI'; padding: 11px 14px; border-radius: 10px 10px 0 0; }
    #demo-print .paper { background: #fff; border: 1px solid #c7d2fe; border-top: 0; border-radius: 0 0 10px 10px; padding: 14px; overflow: hidden;
      box-shadow: 0 14px 40px rgba(15, 23, 42, .35); max-height: 78vh; }
    #demo-print .inner { transform-origin: top left; width: max-content; }
    #demo-print .label-roll { display: block !important; }
    #demo-print .label-sheet { display: grid !important; width: 190mm; }
    #demo-print .label-roll .label { margin: 0 0 8px; outline: 1px dashed #94a3b8; }
    #demo-card.on ~ #demo-ptr { opacity: 0; }
    .demo-ring { position: fixed; z-index: 2147483645; pointer-events: none; border: 3px solid #f59e0b; border-radius: 8px; box-shadow: 0 0 0 4px rgba(245,158,11,.25);
      transition: opacity .3s; }
  `
  const state = JSON.parse(sessionStorage.getItem('__demo') ?? '{}')
  const save = () => sessionStorage.setItem('__demo', JSON.stringify(state))
  const el = (id, tag = 'div') => document.getElementById(id) ?? Object.assign(document.body.appendChild(document.createElement(tag)), { id })
  function mount() {
    if (!document.getElementById('demo-style')) Object.assign(document.head.appendChild(document.createElement('style')), { id: 'demo-style', textContent: css })
    const cap = el('demo-cap'); el('demo-card'); const ptr = el('demo-ptr')
    render(cap)
    if (state.x !== undefined) Object.assign(ptr.style, { left: state.x + 'px', top: state.y + 'px' })
  }
  function render(cap = document.getElementById('demo-cap')) {
    if (!cap) return
    cap.className = state.top ? 'top' : ''
    cap.innerHTML = state.text ? `${state.tag ? `<span class="tag">${state.tag}</span>` : ''}${state.text}` : ''
  }
  addEventListener('mousemove', (e) => {
    state.x = e.clientX; state.y = e.clientY
    const p = document.getElementById('demo-ptr'); if (p) Object.assign(p.style, { left: e.clientX + 'px', top: e.clientY + 'px' })
  }, true)
  addEventListener('mousedown', (e) => {
    const r = document.body.appendChild(document.createElement('div')); r.className = 'demo-ripple'
    Object.assign(r.style, { left: e.clientX + 'px', top: e.clientY + 'px' }); setTimeout(() => r.remove(), 600)
  }, true)
  addEventListener('beforeunload', save)
  if (document.readyState === 'loading') addEventListener('DOMContentLoaded', mount); else mount()
  // The app re-renders the body; put the overlay back if it disappears.
  setInterval(() => { if (document.body && !document.getElementById('demo-cap')) mount() }, 300)

  // Printing: show what goes to the printer for a few seconds (a recording cannot show the print dialog).
  window.print = () => {
    // Receipts and documents print from <PrintPortal> (.print-root); barcode labels from a hidden .print-area.
    const roots = document.querySelectorAll('body > .print-root')
    const areas = document.querySelectorAll('.print-area')
    const html = roots.length ? roots[roots.length - 1].innerHTML : areas.length ? areas[areas.length - 1].outerHTML.replace('print-area', 'demo-area') : ''
    if (!html) return
    const panel = document.getElementById('demo-print') ?? Object.assign(document.body.appendChild(document.createElement('div')), { id: 'demo-print' })
    panel.innerHTML = `<div class="hd">\u{1F5A8}\u{FE0F}  ${window.__demoPrintTitle || 'Printing\u2026'}</div><div class="paper"><div class="inner">${html}</div></div>`
    const inner = panel.querySelector('.inner'), paper = panel.querySelector('.paper')
    const scale = Math.min(2, 440 / Math.max(1, inner.scrollWidth))
    inner.style.transform = `scale(${scale})`
    paper.style.height = Math.min(inner.scrollHeight * scale + 28, innerHeight * 0.78) + 'px'
    panel.classList.add('on')
    clearTimeout(window.__demoPrintTimer)
    window.__demoPrintTimer = setTimeout(() => panel.classList.remove('on'), window.__demoPrintMs ?? 7000)
  }

  window.__demo = {
    caption(text, tag, top) { Object.assign(state, { text, tag, top }); save(); render() },
    card(html) { const c = document.getElementById('demo-card'); c.innerHTML = html; c.classList.add('on') },
    hideCard() { document.getElementById('demo-card').classList.remove('on') },
    ring(x, y, w, h, ms) {
      const r = document.body.appendChild(document.createElement('div')); r.className = 'demo-ring'
      Object.assign(r.style, { left: x - 5 + 'px', top: y - 5 + 'px', width: w + 10 + 'px', height: h + 10 + 'px' })
      setTimeout(() => { r.style.opacity = '0'; setTimeout(() => r.remove(), 350) }, ms)
    },
  }
}

const esc = (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c])

/**
 * The director: everything the demo script does on screen goes through here, so it looks like a person at the keyboard.
 * fast = true skips the waiting (for checking the script quickly); the steps are the same.
 */
export async function director(context, page, { fast = false } = {}) {
  await context.addInitScript(overlay)
  let tag = ''
  let planned = 0                               // what the waits add up to at real speed (to estimate the video length in fast mode)
  const wait = (ms) => { planned += ms; return page.waitForTimeout(fast ? Math.min(ms, 60) : ms) }
  /** Time to read a caption comfortably: about 3 words a second, at least 3 seconds. */
  const readTime = (text) => Math.max(3000, Math.round(String(text).replace(/<[^>]+>/g, '').split(/\s+/).length * 330) + 900)

  const d = {
    page, wait, fast,
    planned: () => planned,
    /** Shows a caption under the screen and waits long enough to read it. */
    async say(text, { ms, top = false } = {}) {
      await page.evaluate(([t, g, tp]) => window.__demo?.caption(t, g, tp), [text, tag, top])
      await wait(ms ?? readTime(text))
    },
    /** Shows a caption and carries on at once (for captions that run while something happens). */
    async note(text, { top = false } = {}) {
      await page.evaluate(([t, g, tp]) => window.__demo?.caption(t, g, tp), [text, tag, top])
    },
    async clear() { await page.evaluate(() => window.__demo?.caption('', '', false)) },
    /** A full-screen chapter card. */
    async chapter(no, title, subtitle) {
      tag = `${no} · ${title}`
      await d.clear()
      await page.evaluate((h) => window.__demo?.card(h), `<div class="no">Chapter ${no}</div><div class="t">${esc(title)}</div>${subtitle ? `<div class="s">${esc(subtitle)}</div>` : ''}`)
      await wait(4200)
      await page.evaluate(() => window.__demo?.hideCard())
      await wait(600)
    },
    async card(html, ms) {
      await page.evaluate((h) => window.__demo?.card(h), html)
      await wait(ms)
    },
    async hideCard() { await page.evaluate(() => window.__demo?.hideCard()); await wait(600) },
    /** The heading of the next print preview, and how long it stays. */
    async printAs(title, ms = 7000) { await page.evaluate(([t, m]) => { window.__demoPrintTitle = t; window.__demoPrintMs = m }, [title, fast ? 100 : ms]) },

    /** Glides the pointer to a point. */
    async glide(x, y) {
      const from = await page.evaluate(() => { const s = JSON.parse(sessionStorage.getItem('__demo') ?? '{}'); return [s.x ?? 700, s.y ?? 400] })
      const steps = fast ? 1 : Math.max(8, Math.min(28, Math.round(Math.hypot(x - from[0], y - from[1]) / 28)))
      planned += Math.max(8, Math.min(28, Math.round(Math.hypot(x - from[0], y - from[1]) / 28))) * 18
      await page.mouse.move(x, y, { steps })
    },
    /** Points at something on screen with a highlight ring, without clicking. */
    async point(locator, ms = 1800) {
      await locator.scrollIntoViewIfNeeded()
      const b = await locator.boundingBox()
      if (!b) return
      await d.glide(b.x + Math.min(b.width / 2, 60), b.y + b.height / 2)
      await page.evaluate(([x, y, w, h, t]) => window.__demo?.ring(x, y, w, h, t), [b.x, b.y, b.width, b.height, fast ? 50 : Math.max(ms, 4200)])
      await wait(ms)
    },
    async click(locator, { pause = 450 } = {}) {
      await locator.scrollIntoViewIfNeeded()
      const b = await locator.boundingBox()
      if (b) await d.glide(b.x + b.width / 2, b.y + b.height / 2)
      await wait(180)
      await locator.click()
      await wait(pause)
    },
    async hover(locator) {
      await locator.scrollIntoViewIfNeeded()
      const b = await locator.boundingBox()
      if (b) await d.glide(b.x + b.width / 2, b.y + b.height / 2)
      await locator.hover()
      await wait(500)
    },
    /** Types into a box like a person (clears it first). */
    async type(locator, text, { delay = 55, clear = true } = {}) {
      await d.click(locator, { pause: 150 })
      if (clear) await page.keyboard.press('Control+A')      // typing replaces the selection
      planned += String(text).length * delay
      await locator.pressSequentially(String(text), { delay: fast ? 0 : delay })
      await wait(250)
    },
    /** Scans a barcode: scanners type fast and press Enter. */
    async scan(locator, code) {
      await d.type(locator, code, { delay: 18 })
      await page.keyboard.press('Enter')
      await wait(700)
    },
    async key(k, pause = 500) { await page.keyboard.press(k); await wait(pause) },
    /** Picks from a searchable dropdown (antd Select) by typing part of the option. */
    async choose(select, search, option = search) {
      await d.click(select, { pause: 250 })
      if (search) await page.keyboard.type(search, { delay: fast ? 0 : 60 })
      await wait(500)
      const opt = page.locator('.ant-select-dropdown:visible .ant-select-item-option', { hasText: option }).first()
      await d.click(opt, { pause: 400 })
    },
    /** Opens a menu entry in the side bar, as a person would. */
    async menu(group, item) {
      const side = page.locator('.ant-layout-sider')
      const open = side.locator('.ant-menu-submenu-title[aria-expanded="true"]')
      for (let i = (await open.count()) - 1; i >= 0; i--) {
        const t = open.nth(i)
        if ((await t.innerText()).trim() !== group) await d.click(t, { pause: 250 })
      }
      const g = side.getByRole('menuitem', { name: new RegExp(`(^|\\s)${group}$`) }).first()   // "Sales", not "Sales counter"
      if (item) {
        const leaf = side.getByRole('menuitem', { name: item, exact: true })
        if (!(await leaf.isVisible())) await d.click(g, { pause: 400 })
        await d.click(leaf, { pause: 900 })
      } else await d.click(g, { pause: 900 })
      await page.waitForLoadState('networkidle').catch(() => {})
    },
    /** Scrolls the page smoothly by a number of pixels. */
    async scroll(dy, ms = 900) {
      await page.evaluate(([y, t]) => {
        const el = document.querySelector('.ant-layout-content') ?? document.scrollingElement
        const target = [el, document.scrollingElement].find((e) => e && e.scrollHeight > e.clientHeight) ?? document.scrollingElement
        target.scrollBy({ top: y, behavior: t > 100 ? 'smooth' : 'auto' })
      }, [dy, fast ? 0 : ms])
      await wait(ms)
    },
    async top() { await d.scroll(-100000, 700) },
  }
  return d
}
