import { useLayoutEffect, useRef } from 'react'
import { gsap, prefersReducedMotion } from '../../lib/gsap'

type Props = {
  value: number
  format?: (n: number) => string
  duration?: number
  className?: string
  /** start when the number scrolls into view (default) or as soon as it mounts */
  on?: 'scroll' | 'mount'
}

/** Numbers count themselves up once, quietly. */
export default function CountUp({ value, format, duration = 1.1, className, on = 'scroll' }: Props) {
  const ref = useRef<HTMLSpanElement>(null)
  const fmt = useRef(format ?? ((n: number) => Math.round(n).toLocaleString('en-US')))
  fmt.current = format ?? ((n: number) => Math.round(n).toLocaleString('en-US'))

  useLayoutEffect(() => {
    const el = ref.current
    if (!el) return
    if (prefersReducedMotion()) {
      el.textContent = fmt.current(value)
      return
    }
    const box = { v: 0 }
    const tween = gsap.to(box, {
      v: value,
      duration,
      ease: 'power2.out',
      onUpdate: () => {
        el.textContent = fmt.current(box.v)
      },
      ...(on === 'scroll' ? { scrollTrigger: { trigger: el, start: 'top 96%', once: true } } : {}),
    })
    return () => {
      tween.scrollTrigger?.kill()
      tween.kill()
    }
  }, [value, duration, on])

  return (
    <span ref={ref} className={className}>
      {fmt.current(value)}
    </span>
  )
}
