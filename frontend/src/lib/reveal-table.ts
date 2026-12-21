import { prefersReducedMotion } from './gsap'
import { scrollPageTo } from './smooth-scroll'

/** The gap kept between the sticky topbar and the table head it reveals. */
const TOPBAR_GAP = 8
/** How long to keep looking for the new rows before giving up, in ticks of 60ms. */
const MAX_TICKS = 25

/** The nearest table above the pager, found by walking up to the card that holds it. */
function tableAbove(anchor: HTMLElement | null): HTMLTableElement | null {
  let node: HTMLElement | null = anchor
  while (node && node !== document.body) {
    const table = node.querySelector('table')
    if (table) return table
    node = node.parentElement
  }
  return null
}

/**
 * Paging a table on a phone leaves the reader at the foot of the document: the
 * new rows start below the fold and the column headers are off screen, so the
 * only thing that visibly changes is the row text. This brings the table head
 * back under the sticky topbar once the new rows are on screen.
 *
 * Two things make the naive version fail, and both are handled here: the table
 * unmounts while the next page is fetched (so a scroll issued on click is lost,
 * and the table is looked up again on every tick), and the reader must be able
 * to take over at any moment (any wheel, touch or key stops the reveal).
 *
 * A page short enough to fit one screen is left alone: there is nothing to
 * scroll to, and moving the page would only make it jump.
 */
export function revealTableHead(anchor: HTMLElement | null) {
  if (typeof window === 'undefined') return
  if (!window.matchMedia('(max-width: 720px)').matches) return
  const first = tableAbove(anchor)
  if (!first) return

  const index = Array.from(document.querySelectorAll('table')).indexOf(first)
  const findTable = () => (document.querySelectorAll('table')[index] ?? null) as HTMLTableElement | null
  const topbarHeight = () => document.querySelector('.topbar')?.getBoundingClientRect().height ?? 56
  const reduced = prefersReducedMotion()

  let ticks = 0
  let timer = 0

  const stop = () => {
    if (timer) window.clearInterval(timer)
    timer = 0
    window.removeEventListener('wheel', stop)
    window.removeEventListener('touchstart', stop)
    window.removeEventListener('keydown', stop)
  }

  const tick = () => {
    ticks += 1
    if (ticks > MAX_TICKS) return stop()
    const table = findTable()
    if (!table || !table.querySelector('tbody tr')) return
    if (document.documentElement.scrollHeight < window.innerHeight + 120) return stop()
    const target = Math.max(0, table.getBoundingClientRect().top + window.scrollY - topbarHeight() - TOPBAR_GAP)
    if (Math.abs(window.scrollY - target) <= 16) {
      if (ticks > 3) stop()
      return
    }
    scrollPageTo(target, reduced)
  }

  window.addEventListener('wheel', stop, { passive: true })
  window.addEventListener('touchstart', stop, { passive: true })
  window.addEventListener('keydown', stop)
  timer = window.setInterval(tick, 60)
}
