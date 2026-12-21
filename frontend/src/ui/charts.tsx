import { useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { useI18n } from '../lib/i18n'
import { money } from '../lib/format'

/* Charts drawn by hand with SVG and CSS: no chart library, no canvas, no
   third-party bundle. Every chart is fed by the same query as the table next to
   it, and every value is readable without a hover - either printed beside the
   shape or on tap, which is what the phone needs. */

/** Measures the box so the SVG can use real pixels instead of a stretched viewBox. */
function useWidth<T extends HTMLElement>() {
  const ref = useRef<T | null>(null)
  const [width, setWidth] = useState(0)

  useEffect(() => {
    const el = ref.current
    if (!el) return
    const ro = new ResizeObserver(([entry]) => setWidth(entry.contentRect.width))
    ro.observe(el)
    setWidth(el.getBoundingClientRect().width)
    return () => ro.disconnect()
  }, [])

  return [ref, width] as const
}

const nf = (n: number) => new Intl.NumberFormat('en-US', { maximumFractionDigits: 0 }).format(n)

/* ------------------------------------------------------------- trend line */
export type TrendPoint = { label: string; value: number; hint?: string }

export function TrendChart({
  points,
  height = 190,
  unit,
  ariaLabel,
}: {
  points: TrendPoint[]
  height?: number
  unit?: string
  ariaLabel: string
}) {
  const { lang } = useI18n()
  const [ref, width] = useWidth<HTMLDivElement>()
  const [active, setActive] = useState<number | null>(null)

  const padX = 10
  const padTop = 12
  const padBottom = 26
  const max = Math.max(1, ...points.map((p) => p.value))
  const step = points.length > 1 ? (width - padX * 2) / (points.length - 1) : 0
  const innerH = height - padTop - padBottom

  // RTL: the first day sits on the right, the newest on the left, matching the
  // direction the rest of the page reads.
  const xOf = (i: number) => (lang === 'ar' ? width - padX - i * step : padX + i * step)
  const yOf = (v: number) => padTop + innerH - (v / max) * innerH

  const line = useMemo(() => {
    if (!points.length || !width) return ''
    return points.map((p, i) => `${i === 0 ? 'M' : 'L'}${xOf(i).toFixed(1)},${yOf(p.value).toFixed(1)}`).join(' ')
  }, [points, width, max, lang])

  const area = useMemo(() => {
    if (!line) return ''
    const base = padTop + innerH
    return `${line} L${xOf(points.length - 1).toFixed(1)},${base} L${xOf(0).toFixed(1)},${base} Z`
  }, [line, points.length, width, lang])

  const pick = (clientX: number, target: Element) => {
    const rect = target.getBoundingClientRect()
    const x = clientX - rect.left
    let best = 0
    let bestDist = Infinity
    for (let i = 0; i < points.length; i++) {
      const d = Math.abs(xOf(i) - x)
      if (d < bestDist) {
        bestDist = d
        best = i
      }
    }
    setActive(best)
  }

  const shown = active !== null ? points[active] : null
  const ticks = [0, 0.5, 1].map((f) => Math.round(max * f))

  return (
    <div className="chart" ref={ref}>
      <div className="chart__head">
        <span className="chart__max">
          {nf(max)} {unit}
        </span>
        {shown ? (
          <span className="chart__readout">
            <span className="chart__readout-label">{shown.label}</span>
            <span className="chart__readout-value num">
              {nf(shown.value)} {unit}
            </span>
          </span>
        ) : (
          <span className="chart__hint">{lang === 'ar' ? 'اضغط على نقطة لقراءة الرقم' : 'Tap a point to read it'}</span>
        )}
      </div>

      <svg
        width={width || 0}
        height={height}
        role="img"
        aria-label={ariaLabel}
        onMouseLeave={() => setActive(null)}
        onMouseMove={(e) => pick(e.clientX, e.currentTarget)}
        onTouchStart={(e) => {
          const t = e.touches[0]
          if (t) pick(t.clientX, e.currentTarget)
        }}
        style={{ touchAction: 'pan-y' }}
      >
        {ticks.map((v, i) => (
          <line
            key={i}
            x1={0}
            x2={width}
            y1={yOf(v)}
            y2={yOf(v)}
            className={i === 0 ? 'chart__baseline' : 'chart__grid'}
          />
        ))}
        {area ? <path d={area} className="chart__area" /> : null}
        {line ? <path d={line} className="chart__line" /> : null}
        {points.map((p, i) => (
          <circle
            key={`${p.label}-${i}`}
            cx={xOf(i)}
            cy={yOf(p.value)}
            r={active === i ? 4.5 : 2.4}
            className={active === i ? 'chart__dot chart__dot--active' : 'chart__dot'}
          />
        ))}
      </svg>

      <div className="chart__axis">
        <span>{points[0]?.label ?? ''}</span>
        <span>{points[Math.floor(points.length / 2)]?.label ?? ''}</span>
        <span>{points[points.length - 1]?.label ?? ''}</span>
      </div>
    </div>
  )
}

/* ------------------------------------------------------------ paired bars */
export type PairRow = { label: string; a: number; b: number }

export function PairedBars({
  rows,
  labelA,
  labelB,
  unit,
  format,
}: {
  rows: PairRow[]
  labelA: string
  labelB: string
  unit?: string
  /** Values are money by default; pass num for counts and quantities. */
  format?: (n: number) => string
}) {
  const { lang } = useI18n()
  const fmt = format ?? ((n: number) => money(n, lang))
  const max = Math.max(1, ...rows.flatMap((r) => [r.a, r.b]))

  return (
    <div className="pbars">
      <div className="pbars__legend">
        <span>
          <i className="pbars__swatch pbars__swatch--a" />
          {labelA}
        </span>
        <span>
          <i className="pbars__swatch pbars__swatch--b" />
          {labelB}
        </span>
      </div>
      {rows.map((r, i) => (
        <div className="pbars__row" key={`${r.label}-${i}`}>
          <div className="pbars__label">{r.label}</div>
          <div className="pbars__track">
            <div className="pbars__fill pbars__fill--a" style={{ width: `${Math.max(1.5, (r.a / max) * 100)}%` }} />
            <div className="pbars__fill pbars__fill--b" style={{ width: `${Math.max(1.5, (r.b / max) * 100)}%` }} />
          </div>
          <div className="pbars__values num">
            <span className="t-strong">
              <i className="pbars__dot pbars__dot--a" />
              {fmt(r.a)}
            </span>
            <span className="muted">
              <i className="pbars__dot pbars__dot--b" />
              {fmt(r.b)}
            </span>
          </div>
        </div>
      ))}
      {unit ? <div className="pbars__unit muted">{unit}</div> : null}
    </div>
  )
}

/* ----------------------------------------------------------------- donut */
export type SliceTone =
  | 'lime'
  | 'forest'
  | 'steel'
  | 'coral'
  | 'sand'
  | 'pending'
  | 'approved'
  | 'rejected'
  | 'draft'
  | 'confirmed'
  | 'paid'
  | 'shipped'
  | 'completed'
  | 'cancelled'

export type Slice = { label: string; value: number; tone?: SliceTone }

/* Order statuses in the ring use the same six hues as their pills, so a legend
   swatch and a pill in the table name the same colour. Shipped and Completed used
   to share forest here, which made two slices read as one. */
const SLICE_COLORS: Record<string, string> = {
  lime: 'var(--lime-500)',
  forest: 'var(--forest-700)',
  steel: 'var(--steel-500, #6b7f8f)',
  coral: 'var(--coral-600)',
  sand: 'var(--sand-500, #c9b98a)',
  pending: 'var(--amber-600)',
  approved: 'var(--teal-600)',
  rejected: 'var(--coral-600)',
  draft: 'var(--st-draft-slice)',
  confirmed: 'var(--st-confirmed-slice)',
  paid: 'var(--st-paid-slice)',
  shipped: 'var(--st-shipped-slice)',
  completed: 'var(--st-completed-slice)',
  cancelled: 'var(--st-cancelled-slice)',
}

/* The legend dot names its slice with the darker member of the same hue, so it
   still reads at 9px where a mid-tone would wash out. */
const DOT_COLORS: Record<string, string> = {
  draft: 'var(--st-draft-ink)',
  confirmed: 'var(--st-confirmed-ink)',
  paid: 'var(--st-paid-ink)',
  shipped: 'var(--st-shipped-ink)',
  completed: 'var(--st-completed-ink)',
  cancelled: 'var(--st-cancelled-ink)',
  pending: 'var(--amber-600)',
  approved: 'var(--teal-600)',
  rejected: 'var(--coral-600)',
}

export function Donut({
  slices,
  centerLabel,
  centerValue,
  size = 148,
}: {
  slices: Slice[]
  centerLabel: string
  centerValue: string
  size?: number
}) {
  const [active, setActive] = useState<number | null>(null)
  const total = slices.reduce((s, x) => s + x.value, 0)
  const r = size / 2 - 12
  const c = 2 * Math.PI * r
  let offset = 0

  const shown = active !== null ? slices[active] : null

  return (
    <div className="donut">
      <svg width={size} height={size} viewBox={`0 0 ${size} ${size}`} role="img" aria-label={centerLabel}>
        <g transform={`translate(${size / 2} ${size / 2}) rotate(-90)`}>
          <circle r={r} className="donut__track" strokeWidth={16} fill="none" />
          {total > 0
            ? slices.map((s, i) => {
                const len = (s.value / total) * c
                const dash = `${Math.max(0, len - 1.5)} ${c - Math.max(0, len - 1.5)}`
                const el = (
                  <circle
                    key={s.label}
                    r={r}
                    stroke={SLICE_COLORS[s.tone ?? 'forest']}
                    strokeWidth={active === i ? 19 : 16}
                    fill="none"
                    strokeDasharray={dash}
                    strokeDashoffset={-offset}
                    onMouseEnter={() => setActive(i)}
                    onMouseLeave={() => setActive(null)}
                    onClick={() => setActive(active === i ? null : i)}
                    style={{ cursor: 'pointer', transition: 'stroke-width 140ms' }}
                  />
                )
                offset += len
                return el
              })
            : null}
        </g>
        <text x={size / 2} y={size / 2 - 2} textAnchor="middle" className="donut__value">
          {shown ? nf(shown.value) : centerValue}
        </text>
        <text x={size / 2} y={size / 2 + 15} textAnchor="middle" className="donut__label">
          {shown ? shown.label : centerLabel}
        </text>
      </svg>
      <ul className="legend">
        {slices.map((s, i) => (
          <li
            key={s.label}
            className={active === i ? 'legend__item legend__item--active' : 'legend__item'}
            onMouseEnter={() => setActive(i)}
            onMouseLeave={() => setActive(null)}
            onClick={() => setActive(active === i ? null : i)}
          >
            <i className="legend__dot" style={{ background: DOT_COLORS[s.tone ?? 'forest'] ?? SLICE_COLORS[s.tone ?? 'forest'] }} />
            <span className="legend__label">{s.label}</span>
            <span className="legend__value num">{nf(s.value)}</span>
            <span className="legend__pct num muted">{total ? Math.round((s.value / total) * 100) : 0}%</span>
          </li>
        ))}
      </ul>
    </div>
  )
}

/* ------------------------------------------------------------- h-bars */
export type BarRow = { label: string; value: number; hint?: string; sub?: ReactNode }

export function HBars({
  rows,
  format,
  max: forcedMax,
  tone = 'brass',
}: {
  rows: BarRow[]
  format?: (n: number) => string
  max?: number
  tone?: 'brass' | 'forest'
}) {
  const { lang } = useI18n()
  const max = forcedMax ?? Math.max(1, ...rows.map((r) => r.value))
  const fmt = format ?? ((n: number) => money(n, lang))

  return (
    <div className="bars">
      {rows.map((r, i) => (
        <div className="bar-row" key={`${r.label}-${i}`}>
          <div className="bar-row__label" title={r.label}>
            {r.label}
          </div>
          <div className="bar-row__track">
            <div
              className={`bar-row__fill${tone === 'brass' ? ' bar-row__fill--brass' : ''}`}
              style={{ width: `${Math.max(3, (r.value / max) * 100)}%` }}
            />
          </div>
          <div className="bar-row__value num">
            {fmt(r.value)}
            {r.hint ? <span className="bar-row__hint">{r.hint}</span> : null}
          </div>
        </div>
      ))}
    </div>
  )
}

/* ------------------------------------------------------- date helpers */
/** Local calendar date, because the API's day boundaries are Cairo-local. */
export const isoDay = (d: Date) =>
  `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`

/** Every day in [from, to] as YYYY-MM-DD, oldest first. */
export function daysBetween(from: string, to: string) {
  const out: string[] = []
  const start = new Date(`${from}T00:00:00`)
  const end = new Date(`${to}T00:00:00`)
  for (let d = new Date(start); d <= end; d.setDate(d.getDate() + 1)) out.push(isoDay(d))
  return out
}
