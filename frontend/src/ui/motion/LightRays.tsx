import { useEffect, useRef } from 'react'

type Props = {
  className?: string
  /** rgb hex, e.g. our lime */
  color?: string
  /** where the shafts come from, as a fraction of the box */
  origin?: { x: number; y: number }
  rays?: number
  speed?: number
  opacity?: number
  /** how far the fan opens, in degrees, either side of straight down */
  spread?: number
  followMouse?: boolean
  maxDevicePixelRatio?: number
}

const prefersReduced = () =>
  typeof window !== 'undefined' && window.matchMedia('(prefers-reduced-motion: reduce)').matches

const rgba = (hex: string, a: number) => {
  const h = hex.replace('#', '')
  const n = parseInt(h.length === 3 ? h.split('').map((c) => c + c).join('') : h, 16)
  return `rgba(${(n >> 16) & 255}, ${(n >> 8) & 255}, ${n & 255}, ${a})`
}

/**
 * Volumetric light shafts, drawn on a 2D canvas.
 * Same read as React Bits' Light Rays (top-down shafts, pointer parallax) at a
 * fraction of the cost, so the sign-in page stays at frame rate.
 */
export default function LightRays({
  className = '',
  color = '#C7F26B',
  origin = { x: 0.5, y: -0.12 },
  rays = 13,
  speed = 0.5,
  opacity = 0.9,
  spread = 46,
  followMouse = true,
  maxDevicePixelRatio = 2,
}: Props) {
  const wrapRef = useRef<HTMLDivElement>(null)
  const canvasRef = useRef<HTMLCanvasElement>(null)

  useEffect(() => {
    const wrap = wrapRef.current
    const canvas = canvasRef.current
    const ctx = canvas?.getContext('2d')
    if (!wrap || !canvas || !ctx) return

    const reduce = prefersReduced()
    const dpr = Math.min(window.devicePixelRatio || 1, maxDevicePixelRatio)
    let w = 0
    let h = 0
    let raf = 0
    let visible = true
    let t = 0
    let last = performance.now()
    const aim = { x: 0, y: 0 }
    const target = { x: 0, y: 0 }

    const seed = Array.from({ length: rays }, (_, i) => ({
      angle: (i / (rays - 1) - 0.5) * 2 * spread,
      width: 0.05 + Math.random() * 0.13,
      len: 0.85 + Math.random() * 0.55,
      phase: Math.random() * Math.PI * 2,
      strength: 0.45 + Math.random() * 0.55,
    }))

    const resize = () => {
      const r = wrap.getBoundingClientRect()
      w = Math.max(1, Math.round(r.width))
      h = Math.max(1, Math.round(r.height))
      canvas.width = Math.round(w * dpr)
      canvas.height = Math.round(h * dpr)
      canvas.style.width = `${w}px`
      canvas.style.height = `${h}px`
      ctx.setTransform(dpr, 0, 0, dpr, 0, 0)
    }

    const draw = (now: number) => {
      const dt = Math.min(64, now - last)
      last = now
      t += (dt / 1000) * (reduce ? 0 : speed)
      aim.x += (target.x - aim.x) * 0.06
      aim.y += (target.y - aim.y) * 0.06

      const ox = (origin.x + aim.x * 0.05) * w
      const oy = (origin.y + aim.y * 0.03) * h

      ctx.clearRect(0, 0, w, h)
      ctx.globalCompositeOperation = 'lighter'

      // bloom at the source
      const bloom = ctx.createRadialGradient(ox, oy, 0, ox, oy, Math.max(w, h) * 0.5)
      bloom.addColorStop(0, rgba(color, 0.16 * opacity))
      bloom.addColorStop(0.45, rgba(color, 0.04 * opacity))
      bloom.addColorStop(1, rgba(color, 0))
      ctx.fillStyle = bloom
      ctx.fillRect(0, 0, w, h)

      for (const r of seed) {
        const drift = Math.sin(t * 0.55 + r.phase) * 2.6
        const a = ((r.angle + drift) * Math.PI) / 180
        const reach = Math.hypot(w, h) * r.len
        const ex = ox + Math.sin(a) * reach
        const ey = oy + Math.cos(a) * reach
        const halfW = w * r.width * 0.5
        const shimmer = 0.72 + 0.28 * Math.sin(t * 0.9 + r.phase)
        const strength = r.strength * shimmer * opacity

        // perpendicular offset for the far edge width
        const px = Math.cos(a) * halfW
        const py = -Math.sin(a) * halfW

        const grad = ctx.createLinearGradient(ox, oy, ex, ey)
        grad.addColorStop(0, rgba(color, 0.13 * strength))
        grad.addColorStop(0.35, rgba(color, 0.07 * strength))
        grad.addColorStop(1, rgba(color, 0))

        ctx.beginPath()
        ctx.moveTo(ox - px * 0.18, oy - py * 0.18)
        ctx.lineTo(ox + px * 0.18, oy + py * 0.18)
        ctx.lineTo(ex + px, ey + py)
        ctx.lineTo(ex - px, ey - py)
        ctx.closePath()
        ctx.fillStyle = grad
        ctx.fill()
      }

      ctx.globalCompositeOperation = 'source-over'
    }

    const loop = (now: number) => {
      if (!visible) return
      draw(now)
      raf = requestAnimationFrame(loop)
    }

    const wake = () => {
      cancelAnimationFrame(raf)
      last = performance.now()
      if (reduce) {
        draw(performance.now())
        return
      }
      if (visible) raf = requestAnimationFrame(loop)
    }

    const onPointer = (e: PointerEvent) => {
      if (!followMouse || reduce) return
      const r = wrap.getBoundingClientRect()
      target.x = (e.clientX - r.left) / r.width - 0.5
      target.y = (e.clientY - r.top) / r.height - 0.5
    }

    const onVisibility = () => {
      visible = !document.hidden
      if (visible) wake()
      else cancelAnimationFrame(raf)
    }

    resize()
    wake()

    const ro = new ResizeObserver(() => {
      resize()
      wake()
    })
    ro.observe(wrap)
    const io = new IntersectionObserver((entries) => {
      visible = entries.some((e) => e.isIntersecting) && !document.hidden
      if (visible) wake()
      else cancelAnimationFrame(raf)
    })
    io.observe(wrap)
    window.addEventListener('pointermove', onPointer, { passive: true })
    document.addEventListener('visibilitychange', onVisibility)

    return () => {
      cancelAnimationFrame(raf)
      ro.disconnect()
      io.disconnect()
      window.removeEventListener('pointermove', onPointer)
      document.removeEventListener('visibilitychange', onVisibility)
    }
  }, [color, origin, rays, speed, opacity, spread, followMouse, maxDevicePixelRatio])

  return (
    <div ref={wrapRef} className={`light-rays${className ? ` ${className}` : ''}`} aria-hidden>
      <canvas ref={canvasRef} className="light-rays__canvas" />
    </div>
  )
}
