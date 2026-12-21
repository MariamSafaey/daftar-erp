import Lenis from 'lenis'
import { useEffect } from 'react'
import { ScrollTrigger, gsap, prefersReducedMotion } from './gsap'

let lenis: Lenis | null = null
let tickerFn: ((time: number) => void) | null = null

/** Lenis runs off GSAP's ticker so the two never fight over the frame. */
export function startSmoothScroll() {
  if (lenis || prefersReducedMotion()) return lenis
  lenis = new Lenis({ duration: 1.05, wheelMultiplier: 1, touchMultiplier: 1.4 })
  lenis.on('scroll', ScrollTrigger.update)
  tickerFn = (time: number) => lenis?.raf(time * 1000)
  gsap.ticker.add(tickerFn)
  gsap.ticker.lagSmoothing(0)
  return lenis
}

export function stopSmoothScroll() {
  if (tickerFn) gsap.ticker.remove(tickerFn)
  lenis?.destroy()
  lenis = null
  tickerFn = null
}

export function scrollToTop() {
  if (lenis) lenis.scrollTo(0, { immediate: true })
  else window.scrollTo(0, 0)
}

export function useSmoothScroll() {
  useEffect(() => {
    startSmoothScroll()
    const onResize = () => ScrollTrigger.refresh()
    window.addEventListener('resize', onResize)
    return () => {
      window.removeEventListener('resize', onResize)
      stopSmoothScroll()
    }
  }, [])
}

/**
 * A programmatic page scroll that leaves the smooth-scroll instance in charge
 * when it is running, instead of fighting it with a second animation.
 */
export function scrollPageTo(y: number, immediate = false) {
  if (lenis) lenis.scrollTo(y, { immediate, duration: immediate ? 0 : 0.45 })
  else window.scrollTo({ top: y, behavior: immediate ? 'auto' : 'smooth' })
}
