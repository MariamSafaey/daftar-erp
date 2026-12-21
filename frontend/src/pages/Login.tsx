import { useRef, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { motion, useMotionValue, useReducedMotion, useSpring, useTransform } from 'motion/react'
import { ArrowLeft, ArrowRight, KeyRound } from 'lucide-react'
import { ApiError, api } from '../lib/api'
import { useAuth } from '../lib/auth'
import { useI18n } from '../lib/i18n'
import { Field, Input } from '../ui/primitives'
import BlurText from '../ui/motion/BlurText'
import LightRays from '../ui/motion/LightRays'
import StarBorder from '../ui/motion/StarBorder'

type Mode = 'signin' | 'forgot' | 'reset'

/* A ledger line that draws itself, holds, then clears. The head dot rides the end of the stroke. */
const ledger = 'M0,64 C34,64 44,34 74,34 C104,34 112,58 140,58 C168,58 176,22 206,22 C236,22 244,50 272,50 C300,50 308,30 338,30'

function LedgerLine() {
  const reduce = useReducedMotion()
  return (
    <svg className="sign__chart" viewBox="0 0 340 96" fill="none" preserveAspectRatio="none" aria-hidden>
      <defs>
        <linearGradient id="ledger-stroke" x1="0" y1="0" x2="1" y2="0">
          <stop offset="0%" stopColor="#C7F26B" stopOpacity="0" />
          <stop offset="12%" stopColor="#C7F26B" stopOpacity="0.55" />
          <stop offset="100%" stopColor="#C7F26B" stopOpacity="0.95" />
        </linearGradient>
        <filter id="ledger-glow" x="-20%" y="-60%" width="140%" height="220%">
          <feGaussianBlur stdDeviation="3.5" result="b" />
          <feMerge>
            <feMergeNode in="b" />
            <feMergeNode in="SourceGraphic" />
          </feMerge>
        </filter>
      </defs>
      <motion.path
        d={ledger}
        stroke="#C7F26B"
        strokeWidth="5"
        strokeLinecap="round"
        opacity="0.14"
        vectorEffect="non-scaling-stroke"
        initial={{ pathLength: 0 }}
        animate={reduce ? { pathLength: 1 } : { pathLength: [0, 1, 1, 1, 0] }}
        transition={reduce ? { duration: 0 } : { duration: 9, times: [0, 0.24, 0.86, 0.94, 1], repeat: Infinity, ease: 'easeInOut' }}
      />
      <motion.path
        d={ledger}
        stroke="#C7F26B"
        strokeWidth="2"
        strokeLinecap="round"
        vectorEffect="non-scaling-stroke"
        initial={{ pathLength: 0 }}
        animate={reduce ? { pathLength: 1 } : { pathLength: [0, 1, 1, 1, 0], opacity: [1, 1, 1, 1, 0] }}
        transition={reduce ? { duration: 0 } : { duration: 9, times: [0, 0.24, 0.86, 0.94, 1], repeat: Infinity, ease: 'easeInOut' }}
      />
      <motion.circle
        r="3"
        fill="#C7F26B"
        initial={{ opacity: 0 }}
        animate={
          reduce
            ? { cx: 338, cy: 30, opacity: 1 }
            : {
                cx: [0, 74, 140, 206, 272, 338, 338],
                cy: [64, 34, 58, 22, 50, 30, 30],
                opacity: [1, 1, 1, 1, 1, 1, 0],
              }
        }
        transition={{ duration: 9, times: [0, 0.045, 0.09, 0.135, 0.18, 0.225, 0.24], repeat: Infinity, ease: 'easeInOut' }}
      />
    </svg>
  )
}

function Seal() {
  const reduce = useReducedMotion()
  return (
    <motion.svg
      className="sign__seal"
      viewBox="0 0 100 100"
      aria-hidden
      animate={reduce ? {} : { rotate: 360 }}
      transition={{ duration: 90, repeat: Infinity, ease: 'linear' }}
    >
      <circle cx="50" cy="50" r="46" fill="none" stroke="rgba(255,255,255,0.14)" strokeWidth="0.8" strokeDasharray="1 5" />
      <circle cx="50" cy="50" r="36" fill="none" stroke="rgba(199,242,107,0.28)" strokeWidth="0.8" />
      {Array.from({ length: 12 }).map((_, i) => {
        const a = (i / 12) * Math.PI * 2
        return (
          <line
            key={i}
            x1={50 + Math.cos(a) * 40}
            y1={50 + Math.sin(a) * 40}
            x2={50 + Math.cos(a) * 44}
            y2={50 + Math.sin(a) * 44}
            stroke="rgba(255,255,255,0.22)"
            strokeWidth="0.9"
          />
        )
      })}
    </motion.svg>
  )
}

export default function Login() {
  const { t, lang, setLang, isRTL } = useI18n()
  const { login } = useAuth()
  const navigate = useNavigate()

  const [mode, setMode] = useState<Mode>('signin')
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [token, setToken] = useState('')
  const [newPassword, setNewPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const reduce = useReducedMotion()

  /* pointer parallax, capped so it reads as depth rather than a gimmick */
  const panelRef = useRef<HTMLDivElement>(null)
  const mx = useMotionValue(0)
  const my = useMotionValue(0)
  const px = useSpring(mx, { stiffness: 60, damping: 20 })
  const py = useSpring(my, { stiffness: 60, damping: 20 })
  const layer1X = useTransform(px, (v) => v * 10)
  const layer1Y = useTransform(py, (v) => v * 8)

  const onPointer = (e: React.PointerEvent) => {
    const el = panelRef.current
    if (!el || reduce) return
    const r = el.getBoundingClientRect()
    mx.set(((e.clientX - r.left) / r.width - 0.5) * 2)
    my.set(((e.clientY - r.top) / r.height - 0.5) * 2)
  }

  const submit = async (e: React.FormEvent) => {
    e.preventDefault()
    setError(null)
    setNotice(null)
    setBusy(true)
    try {
      if (mode === 'signin') {
        await login(email.trim(), password)
        navigate('/', { replace: true })
        return
      }
      if (mode === 'forgot') {
        const res = await api.post<{ accepted: boolean; resetToken: string | null }>('/auth/forgot-password', {
          email: email.trim(),
        })
        if (res.resetToken) {
          setToken(res.resetToken)
          setMode('reset')
          setNotice(t('auth.forgot.devnote'))
        } else {
          setNotice(lang === 'ar' ? 'لو الحساب موجود، الرمز اتبعت.' : 'If the account exists, a token was issued.')
        }
        return
      }
      await api.post('/auth/reset-password', { token: token.trim(), newPassword })
      setMode('signin')
      setPassword('')
      setNotice(t('auth.forgot.done'))
    } catch (err) {
      if (err instanceof ApiError) {
        if (err.status === 401) setError(t('auth.error.credentials'))
        else if (err.status === 423) setError(t('auth.error.locked'))
        else if (err.status === 429)
          setError(lang === 'ar' ? 'محاولات كثيرة. انتظري دقيقة.' : 'Too many attempts. Wait a minute.')
        else setError(err.message)
      } else {
        setError(String(err))
      }
    } finally {
      setBusy(false)
    }
  }

  const fillDemo = () => {
    setEmail('demo@erp.local')
    setPassword('Admin123!')
  }

  const Back = isRTL ? ArrowRight : ArrowLeft
  const stagger = { hidden: {}, show: { transition: { staggerChildren: 0.06, delayChildren: 0.1 } } }
  const rise = {
    hidden: { opacity: 0, y: 16 },
    show: { opacity: 1, y: 0, transition: { duration: 0.42, ease: [0.23, 1, 0.32, 1] as const } },
  }

  return (
    <div className="sign">
      <div className="sign__panel" ref={panelRef} onPointerMove={onPointer}>
        <LightRays
          color="#C7F26B"
          origin={{ x: 0.42, y: -0.1 }}
          rays={13}
          speed={0.45}
          spread={44}
          opacity={0.95}
          followMouse
        />        <div className="sign__rules" aria-hidden />
        <motion.div className="sign__glow" style={{ x: layer1X, y: layer1Y }} aria-hidden />
        <div className="sign__figures" aria-hidden>
          {['1,240', '98', '12,500', '430', '7,860', '215', '33,400', '64'].map((n, i) => (
            <span key={i}>{n}</span>
          ))}
        </div>

        <motion.div
          className="sign__chart-wrap"
          style={{ x: layer1X, y: layer1Y }}
          initial={{ opacity: 0 }}
          animate={{ opacity: 1 }}
          transition={{ duration: 0.5, delay: 0.25 }}
        >
          <LedgerLine />
        </motion.div>

        <Seal />

        <motion.div className="sign__brand" initial={{ opacity: 0, y: -10 }} animate={{ opacity: 1, y: 0 }} transition={{ duration: 0.45, ease: [0.23, 1, 0.32, 1] }}>
          <span className="brand__mark">
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7">
              <path d="M5 4.5h10.5A2.5 2.5 0 0 1 18 7v13H7.5A2.5 2.5 0 0 1 5 17.5V4.5Z" />
              <path d="M8.5 9h6M8.5 12.5h6M8.5 16h3.5" strokeWidth="1.4" />
            </svg>
          </span>
          <div>
            <div className="brand__name">{t('app.name')}</div>
            <div className="brand__meta">DAFTAR · ERP</div>
          </div>
        </motion.div>

        <motion.div className="sign__statement" variants={stagger} initial="hidden" animate="show">
          <motion.div className="sign__live" variants={rise}>
            <span className="sign__live-dot" />
            {lang === 'ar' ? 'السجل شغّال الآن' : 'LEDGER LIVE'}
          </motion.div>
          <BlurText as="h1" text={t('auth.statement.1')} delay={0.12} stagger={0.045} />
          <BlurText as="h1" className="sign__statement-accent" text={t('auth.statement.2')} delay={0.4} stagger={0.045} />
          <motion.div className="sign__rule" variants={rise} />
          <motion.p variants={rise}>{t('auth.statement.body')}</motion.p>
        </motion.div>

        <motion.div className="sign__foot" initial={{ opacity: 0 }} animate={{ opacity: 1 }} transition={{ delay: 0.55, duration: 0.5 }}>
          <span>v1.0</span>
          <span className="sign__foot-sep" />
          <span>CAIRO · ALEXANDRIA</span>
        </motion.div>
      </div>

      <div className="sign__form-side">
        <div className="sign__form-top">
          <div className="langtoggle">
            <button aria-pressed={lang === 'ar'} onClick={() => setLang('ar')}>
              ع
            </button>
            <button aria-pressed={lang === 'en'} onClick={() => setLang('en')}>
              EN
            </button>
          </div>
        </div>

        <motion.form
          className="sign__form"
          onSubmit={submit}
          variants={stagger}
          initial="hidden"
          animate="show"
        >
          <motion.h2 variants={rise}>
            {mode === 'signin' ? t('auth.signin.title') : mode === 'forgot' ? t('auth.forgot.title') : t('auth.forgot.apply')}
          </motion.h2>
          <motion.p variants={rise}>
            {mode === 'signin' ? t('auth.signin.sub') : mode === 'forgot' ? t('auth.forgot.sub') : t('auth.forgot.devnote')}
          </motion.p>

          <motion.div className="sign__fields" variants={rise}>
            {mode !== 'reset' ? (
              <>
                <Field label={t('auth.email')}>
                  <Input
                    type="email"
                    autoComplete="username"
                    value={email}
                    onChange={(e) => setEmail(e.target.value)}
                    placeholder="you@company.com"
                    required
                    dir="ltr"
                  />
                </Field>
                {mode === 'signin' ? (
                  <Field label={t('auth.password')}>
                    <Input
                      type="password"
                      autoComplete="current-password"
                      value={password}
                      onChange={(e) => setPassword(e.target.value)}
                      placeholder="••••••••"
                      required
                      dir="ltr"
                    />
                  </Field>
                ) : null}
              </>
            ) : (
              <>
                <Field label={t('auth.forgot.token')}>
                  <Input value={token} onChange={(e) => setToken(e.target.value)} dir="ltr" required />
                </Field>
                <Field label={t('auth.forgot.newpassword')}>
                  <Input type="password" value={newPassword} onChange={(e) => setNewPassword(e.target.value)} dir="ltr" required />
                </Field>
              </>
            )}
          </motion.div>

          {error ? (
            <motion.div className="notice notice--error" style={{ marginTop: 16 }} initial={{ opacity: 0, y: -4 }} animate={{ opacity: 1, y: 0 }}>
              <span>{error}</span>
            </motion.div>
          ) : null}
          {notice ? (
            <div className="notice notice--info" style={{ marginTop: 16 }}>
              <span>{notice}</span>
            </div>
          ) : null}

          <motion.div variants={rise} style={{ marginTop: 22 }}>
            <StarBorder
              as="button"
              type="submit"
              disabled={busy}
              className="sign__submit"
              color="#C7F26B"
              backgroundColor="#0F2A22"
              textColor="#F2F4F1"
              borderColor="rgba(199,242,107,0.42)"
              radius={14}
              thickness={1.2}
              duration={6}
              trailLength={0.4}
              glow={0.7}
              hover="brighten"
            >
              {busy
                ? t('auth.submitting')
                : mode === 'signin'
                  ? t('auth.submit')
                  : mode === 'forgot'
                    ? t('auth.forgot.send')
                    : t('auth.forgot.apply')}
            </StarBorder>
          </motion.div>

          <motion.div className="sign__meta" variants={rise}>
            {mode === 'signin' ? (
              <>
                <button type="button" className="linkish" onClick={() => setMode('forgot')}>
                  {t('auth.forgot')}
                </button>
                <span>{t('auth.foot')}</span>
              </>
            ) : (
              <button type="button" className="linkish row gap-1" onClick={() => setMode('signin')}>
                <Back size={13} />
                {t('auth.back')}
              </button>
            )}
          </motion.div>

          {mode === 'signin' ? (
            <motion.div className="sign__hint" variants={rise}>
              <KeyRound size={12} />
              <span>{t('auth.demo')}</span>
              <code>demo@erp.local</code>
              <button type="button" className="linkish" onClick={fillDemo}>
                {t('auth.demo.fill')}
              </button>
            </motion.div>
          ) : null}
        </motion.form>
      </div>
    </div>
  )
}
