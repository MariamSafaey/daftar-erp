import { useEffect, useRef } from 'react'
import { EASE, gsap, prefersReducedMotion } from '../../lib/gsap'

type Props = {
  text: string
  className?: string
  as?: 'h1' | 'h2' | 'h3' | 'p' | 'span' | 'div'
  delay?: number
  stagger?: number
  trigger?: 'mount' | 'scroll'
}

/** Word-by-word blur reveal. Splits on spaces only, so Arabic shaping survives. */
export default function BlurText({ text, className, as: Tag = 'span', delay = 0, stagger = 0.055, trigger = 'mount' }: Props) {
  const ref = useRef<HTMLElement>(null)

  useEffect(() => {
    const el = ref.current
    if (!el) return
    const words = el.querySelectorAll('[data-bw]')
    if (prefersReducedMotion()) {
      gsap.set(words, { opacity: 1, filter: 'none', yPercent: 0 })
      return
    }
    const tween = gsap.fromTo(
      words,
      { opacity: 0, filter: 'blur(14px)', yPercent: 26 },
      {
        opacity: 1,
        filter: 'blur(0px)',
        yPercent: 0,
        duration: 0.95,
        ease: EASE,
        stagger,
        delay,
        onComplete: () => gsap.set(words, { clearProps: 'filter,willChange' }),
        ...(trigger === 'scroll' ? { scrollTrigger: { trigger: el, start: 'top 92%', once: true } } : {}),
      },
    )
    return () => {
      tween.scrollTrigger?.kill()
      tween.kill()
    }
  }, [text, delay, stagger, trigger])

  return (
    <Tag ref={ref as never} className={className}>
      {text.split(' ').map((word, i) => (
        <span key={`${word}-${i}`}>
          <span data-bw style={{ display: 'inline-block', willChange: 'filter, transform, opacity' }}>
            {word}
          </span>
          {i < text.split(' ').length - 1 ? ' ' : null}
        </span>
      ))}
    </Tag>
  )
}
