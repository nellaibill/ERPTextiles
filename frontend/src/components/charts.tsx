import { useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { Tooltip } from 'antd'

/**
 * Small, dependency-free charts for the dashboard.
 * Colours: categorical slots 1–2 of the reference palette (validated for CVD separation on white; slot 2 is under 3:1
 * contrast, so every chart that uses it also offers a table view). Text always uses the ink tokens, never a series colour.
 */
export const viz = {
  series: ['#257de0', '#f47230'],
  ink: '#191919',
  ink2: '#666666',
  grid: '#e7e7e7',
  axis: '#c2c2c2',
  surface: '#ffffff',
  hover: '#f3f3f3',
  good: '#006c10',
  critical: '#dc3c3d',
}

const trim = (x: number) => x.toFixed(x >= 100 ? 0 : x >= 10 ? 1 : 2).replace(/\.0+$|(\.\d*?)0+$/, '$1')

/** ₹ with Indian units: ₹950, ₹12.5K, ₹2.81 L, ₹1.2 Cr. */
export function inrCompact(v: number) {
  const a = Math.abs(v)
  const s = v < 0 ? '−' : ''
  if (a >= 1e7) return `${s}₹${trim(a / 1e7)} Cr`
  if (a >= 1e5) return `${s}₹${trim(a / 1e5)} L`
  if (a >= 1e4) return `${s}₹${trim(a / 1e3)}K`
  return `${s}₹${Math.round(a).toLocaleString('en-IN')}`
}

/** Axis ticks: in full under 10,000, compact above (one style per axis). */
function tickFormatter(max: number) {
  if (max < 1e4) return (v: number) => v.toLocaleString('en-IN')
  return (v: number) => {
    const a = Math.abs(v)
    const s = v < 0 ? '−' : ''
    if (a === 0) return '0'
    if (max >= 1e7) return `${s}${trim(a / 1e7)}Cr`
    if (max >= 1e5) return `${s}${trim(a / 1e5)}L`
    return `${s}${trim(a / 1e3)}K`
  }
}

function niceTicks(min: number, max: number, count = 4) {
  const span = Math.max(max - min, 1)
  const raw = span / count
  const mag = 10 ** Math.floor(Math.log10(raw))
  const step = [1, 2, 2.5, 5, 10].map((m) => m * mag).find((s) => s >= raw) ?? 10 * mag
  const lo = Math.floor(min / step) * step
  const hi = Math.ceil(max / step) * step
  const ticks: number[] = []
  for (let v = lo; v <= hi + step / 2; v += step) ticks.push(Math.round(v * 100) / 100)
  return ticks
}

function useWidth<T extends HTMLElement>() {
  const ref = useRef<T>(null)
  const [width, setWidth] = useState(0)
  useEffect(() => {
    if (!ref.current) return
    const ro = new ResizeObserver(([e]) => setWidth(Math.floor(e.contentRect.width)))
    ro.observe(ref.current)
    return () => ro.disconnect()
  }, [])
  return [ref, width] as const
}

/** Bar outline with a 4px rounded data-end and a square base (up or down from the baseline). */
function barPath(x: number, y: number, w: number, h: number, roundTop: boolean, roundBottom: boolean) {
  const r = Math.min(4, w / 2, h)
  const [tl, bl] = [roundTop ? r : 0, roundBottom ? r : 0]
  return `M${x},${y + tl} a${tl},${tl} 0 0 1 ${tl},${-tl} h${w - 2 * tl} a${tl},${tl} 0 0 1 ${tl},${tl}
    v${h - tl - bl} a${bl},${bl} 0 0 1 ${-bl},${bl} h${-(w - 2 * bl)} a${bl},${bl} 0 0 1 ${-bl},${-bl} z`
}

export type Series = { name: string; color: string }
export type StackPoint = { key: string; label: string; longLabel?: string; values: number[] }

/** A legend that mirrors the mark (square swatch for bars). Names stay in the text ink. */
export function Legend({ series }: { series: Series[] }) {
  return (
    <div style={{ display: 'flex', gap: 16, fontSize: 12, color: viz.ink2 }}>
      {series.map((s) => (
        <span key={s.name} style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
          <span style={{ width: 10, height: 10, borderRadius: 2, background: s.color }} />
          {s.name}
        </span>
      ))}
    </div>
  )
}

/**
 * Stacked columns over time. Each column's whole slot is its hover target; arrow keys move between columns when the
 * chart has focus. The tooltip lists every series and the total for that day.
 */
export function StackedColumns({ points, series, height = 240, format, ariaLabel }: {
  points: StackPoint[]; series: Series[]; height?: number; format: (v: number) => string; ariaLabel: string
}) {
  const [ref, width] = useWidth<HTMLDivElement>()
  const [active, setActive] = useState<number | null>(null)
  const m = { top: 10, right: 8, bottom: 26, left: 48 }
  const plotW = Math.max(width - m.left - m.right, 10)
  const plotH = height - m.top - m.bottom

  const { ticks, y } = useMemo(() => {
    const pos = points.map((p) => p.values.reduce((s, v) => s + Math.max(v, 0), 0))
    const neg = points.map((p) => p.values.reduce((s, v) => s + Math.min(v, 0), 0))
    const t = niceTicks(Math.min(0, ...neg), Math.max(1, ...pos))
    const [lo, hi] = [t[0], t[t.length - 1]]
    return { ticks: t, y: (v: number) => m.top + plotH - ((v - lo) / (hi - lo)) * plotH }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [points, plotH])
  const tick = tickFormatter(Math.max(...ticks.map(Math.abs)))

  const slot = plotW / Math.max(points.length, 1)
  const barW = Math.max(2, Math.min(24, slot * 0.62))
  const every = Math.max(1, Math.ceil((points.length * 44) / plotW))
  const x0 = (i: number) => m.left + i * slot

  const columns = points.map((p, i) => {
    const cx = x0(i) + (slot - barW) / 2
    const segs: { d: string; color: string }[] = []
    for (const dir of [1, -1]) {
      const parts = p.values.map((v, s) => ({ v, s })).filter((q) => q.v * dir > 0)
      let acc = 0
      parts.forEach((q, j) => {
        const from = acc
        acc += q.v
        const [a, b] = [y(from), y(acc)]
        let top = Math.min(a, b)
        let h = Math.abs(a - b)
        // 2px surface gap between stacked segments, taken from the side of the segment nearer the baseline.
        if (j > 0 && h > 3) {
          h -= 2
          if (dir < 0) top += 2
        }
        const last = j === parts.length - 1
        if (h > 0) segs.push({ d: barPath(cx, top, barW, h, last && dir > 0, last && dir < 0), color: series[q.s].color })
      })
    }
    return segs
  })

  const a = active !== null ? points[active] : null
  const tipLeft = active !== null ? Math.min(Math.max(x0(active) + slot / 2, 90), Math.max(width - 90, 90)) : 0

  return (
    <div ref={ref} style={{ position: 'relative', width: '100%', height }}>
      {width > 0 && (
        <svg
          width={width} height={height} role="img" aria-label={ariaLabel} tabIndex={0} style={{ display: 'block', outline: 'none' }}
          onMouseLeave={() => setActive(null)}
          onBlur={() => setActive(null)}
          onFocus={() => setActive((v) => v ?? points.length - 1)}
          onKeyDown={(e) => {
            if (e.key === 'ArrowLeft') setActive((v) => Math.max(0, (v ?? points.length) - 1))
            if (e.key === 'ArrowRight') setActive((v) => Math.min(points.length - 1, (v ?? -1) + 1))
          }}
        >
          {ticks.map((t) => (
            <g key={t}>
              <line x1={m.left} x2={width - m.right} y1={y(t)} y2={y(t)} stroke={t === 0 ? viz.axis : viz.grid} strokeWidth={1} shapeRendering="crispEdges" />
              <text x={m.left - 6} y={y(t)} dy="0.32em" textAnchor="end" fontSize={11} fill={viz.ink2} style={{ fontVariantNumeric: 'tabular-nums' }}>{tick(t)}</text>
            </g>
          ))}
          {active !== null && <rect x={x0(active)} y={m.top} width={slot} height={plotH} fill={viz.hover} />}
          {columns.map((segs, i) => segs.map((s, j) => <path key={`${i}-${j}`} d={s.d} fill={s.color} />))}
          {points.map((p, i) => (i % every === (points.length - 1) % every) && (
            <text key={p.key} x={x0(i) + slot / 2} y={height - 8} textAnchor="middle" fontSize={11} fill={viz.ink2}>{p.label}</text>
          ))}
          {points.map((p, i) => (
            <rect key={p.key} x={x0(i)} y={m.top} width={slot} height={plotH} fill="transparent" onMouseMove={() => setActive(i)} />
          ))}
        </svg>
      )}
      {a && (
        <div className="viz-tip" style={{ left: tipLeft, top: 0 }}>
          <div className="viz-tip-title">{a.longLabel ?? a.label}</div>
          {series.map((s, i) => (
            <div key={s.name} className="viz-tip-row">
              <span className="viz-tip-key" style={{ background: s.color }} />
              <b>{format(a.values[i])}</b>
              <span>{s.name}</span>
            </div>
          ))}
          <div className="viz-tip-row viz-tip-total"><b>{format(a.values.reduce((x, v) => x + v, 0))}</b><span>Total</span></div>
        </div>
      )}
    </div>
  )
}

export type RankedRow = { key: string; name: string; value: number; note?: ReactNode }

/**
 * Ranked horizontal bars in one hue, largest first, each value printed at the bar's tip (so the values are readable
 * without hovering). The bar grows from a square base to a 4px rounded end.
 */
export function RankedBars({ rows, format, color = viz.series[0], onClick }: {
  rows: RankedRow[]; format: (v: number) => string; color?: string; onClick?: (r: RankedRow) => void
}) {
  const max = Math.max(...rows.map((r) => r.value), 1)
  return (
    <div className="viz-ranked">
      {rows.map((r) => (
        <Tooltip key={r.key} title={<><b>{format(r.value)}</b> · {r.name}{r.note && <div>{r.note}</div>}</>} placement="topLeft">
          <div className="viz-ranked-row" tabIndex={0} role="listitem" aria-label={`${r.name}: ${format(r.value)}`}
            onClick={onClick && (() => onClick(r))} style={onClick && { cursor: 'pointer' }}>
            <span className="viz-ranked-name">{r.name}</span>
            <span className="viz-ranked-track">
              <span className="viz-ranked-bar" style={{ width: `calc((100% - 78px) * ${Math.max(r.value, 0) / max})`, background: color }} />
              <span className="viz-ranked-value">{format(r.value)}</span>
            </span>
          </div>
        </Tooltip>
      ))}
    </div>
  )
}

/** Label, value, optional delta (signed, against a named period) and a note. */
export function StatTile({ label, value, delta, note }: {
  label: string; value: ReactNode; delta?: { text: string; up: boolean; good: boolean } | null; note?: ReactNode
}) {
  return (
    <div className="stat-tile">
      <div className="stat-label">{label}</div>
      <div className="stat-value">{value}</div>
      {delta && (
        <div className="stat-delta" style={{ color: delta.good ? viz.good : viz.critical }}>
          {delta.up ? '▲' : '▼'} {delta.text}
        </div>
      )}
      {note && <div className="stat-note">{note}</div>}
    </div>
  )
}

/** Signed change between two amounts, as "12% vs yesterday"; null when there is nothing to compare with. */
export function change(now: number, before: number, period: string) {
  if (!before) return null
  const pct = ((now - before) / Math.abs(before)) * 100
  return { text: `${Math.abs(pct).toFixed(pct > -10 && pct < 10 ? 1 : 0)}% vs ${period}`, up: pct >= 0, good: pct >= 0 }
}
