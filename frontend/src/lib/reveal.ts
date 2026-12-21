import { useEffect } from 'react'
import { EASE, ScrollTrigger, gsap, prefersReducedMotion } from './gsap'

/**
 * Soft entrance for every section of the current page, on scroll.
 * Animates only the page's top-level blocks, so it never disturbs layout.
 */
export function useSectionReveal(key: string) {
  useEffect(() => {
    if (prefersReducedMotion()) return
    const tweens: gsap.core.Tween[] = []
    const run = () => {
      const page = document.querySelector('.main > *')
      if (!page) return
      const blocks = Array.from(page.children) as HTMLElement[]
      blocks.forEach((el) => {
        if (el.dataset.revealed === '1') return
        el.dataset.revealed = '1'
        tweens.push(
          gsap.fromTo(
            el,
            { opacity: 0, y: 16 },
            {
              opacity: 1,
              y: 0,
              duration: 0.6,
              ease: EASE,
              scrollTrigger: { trigger: el, start: 'top 97%', once: true },
            },
          ),
        )
      })
      ScrollTrigger.refresh()
    }
    const id = window.setTimeout(run, 260)
    const id2 = window.setTimeout(run, 900)
    return () => {
      window.clearTimeout(id)
      window.clearTimeout(id2)
      tweens.forEach((t) => {
        t.scrollTrigger?.kill()
        t.kill()
      })
    }
  }, [key])
}
