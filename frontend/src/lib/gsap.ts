import { gsap } from 'gsap'
import { ScrollTrigger } from 'gsap/ScrollTrigger'

gsap.registerPlugin(ScrollTrigger)

export const prefersReducedMotion = () =>
  typeof window !== 'undefined' && window.matchMedia('(prefers-reduced-motion: reduce)').matches

/* one shared easing language: calm, no bounce */
export const EASE = 'power3.out'

export function refreshScroll() {
  ScrollTrigger.refresh()
}

export { gsap, ScrollTrigger }
