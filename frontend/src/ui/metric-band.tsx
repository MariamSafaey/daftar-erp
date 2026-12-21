import { type ReactNode, useEffect, useRef, useState } from 'react'
import { num } from '../lib/format'

/** One number on the band. The accent cell is the band's anchor and sits last. */
export type MetricCell = {
  label: string
  value: number
  unit?: string
  foot?: ReactNode
  icon?: ReactNode
  accent?: boolean
}

/** Counts from the previous figure to the new one; reduced motion goes straight there. */
function useCountUp(target: number, duration = 0.9) {
  const [shown, setShown] = useState(target)
  const from = useRef(0)
  useEffect(() => {
    if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
      from.current = target
      setShown(target)
      return
    }
    if (from.current === target) return
    const startValue = from.current
    const startedAt = performance.now()
    let frame = 0
    const tick = (now: number) => {
      const t = Math.min(1, (now - startedAt) / (duration * 1000))
      const eased = 1 - Math.pow(1 - t, 3)
      setShown(startValue + (target - startValue) * eased)
      if (t < 1) {
        frame = requestAnimationFrame(tick)
      } else {
        from.current = target
      }
    }
    frame = requestAnimationFrame(tick)
    return () => cancelAnimationFrame(frame)
  }, [target, duration])
  return shown
}

function Cell({ cell }: { cell: MetricCell }) {
  const shown = useCountUp(cell.value)
  return (
    <div className={`mband__cell${cell.accent ? ' mband__cell--accent' : ''}`}>
      {cell.icon ? <span className="mband__icon">{cell.icon}</span> : null}
      <div className="mband__label">{cell.label}</div>
      <div className="mband__value num">
        {num(Math.round(shown))}
        {cell.unit ? <span className="mband__unit">{cell.unit}</span> : null}
      </div>
      {cell.foot ? <div className="mband__foot">{cell.foot}</div> : null}
    </div>
  )
}

/**
 * The dashboard and reports numbers as one surface split by hairlines, instead
 * of a row of separate cards. Reads as a single strip on desktop and stacks into
 * one column on a phone, where each cell keeps its hairline as a top rule.
 */
export function MetricBand({ cells }: { cells: MetricCell[] }) {
  return (
    <div className="mband">
      {cells.map((c, i) => (
        <Cell key={`${c.label}-${i}`} cell={c} />
      ))}
    </div>
  )
}
