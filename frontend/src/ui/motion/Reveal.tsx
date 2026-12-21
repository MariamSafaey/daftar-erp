import { useEffect, useRef } from 'react'
import { EASE, gsap, prefersReducedMotion } from '../../lib/gsap'

type Props = {
  children: React.ReactNode
  className?: string
  /** stagger the element's direct children instead of the wrapper itself */
  stagger?: number
  delay?: number
  y?: number
  style?: React.CSSProperties
}

/** Soft entrance on scroll. One-shot, small distance, no bounce. */
export default function Reveal({ children, className, stagger, delay = 0, y = 14, style }: Props) {
  const ref = useRef<HTMLDivElement>(null)

  useEffect(() => {
    const el = ref.current
    if (!el) return
    const targets = stagger ? Array.from(el.children) : [el]
    if (prefersReducedMotion()) {
      gsap.set(targets, { opacity: 1, y: 0, clearProps: 'transform' })
      return
    }
    const tween = gsap.fromTo(
      targets,
      { opacity: 0, y },
      {
        opacity: 1,
        y: 0,
        duration: 0.62,
        ease: EASE,
        delay,
        stagger: stagger ?? 0,
        scrollTrigger: { trigger: el, start: 'top 94%', once: true },
      },
    )
    return () => {
      tween.scrollTrigger?.kill()
      tween.kill()
    }
  }, [stagger, delay, y])

  return (
    <div ref={ref} className={className} style={style}>
      {children}
    </div>
  )
}
