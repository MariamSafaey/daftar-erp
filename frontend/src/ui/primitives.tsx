import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useRef,
  useState,
  type ButtonHTMLAttributes,
  type InputHTMLAttributes,
  type ReactNode,
  type SelectHTMLAttributes,
  type TextareaHTMLAttributes,
} from 'react'
import { createPortal } from 'react-dom'
import { AlertTriangle, Check, ChevronLeft, ChevronRight, Search, X } from 'lucide-react'
import { ApiError } from '../lib/api'
import { useEnumLabel, useI18n } from '../lib/i18n'
import { approvalStatusTone, money as fmtMoney, num, orderStatusTone, paymentStatusTone, type Tone } from '../lib/format'
import { revealTableHead } from '../lib/reveal-table'

/* ---------------------------------------------------------------- button */
type ButtonProps = ButtonHTMLAttributes<HTMLButtonElement> & {
  variant?: 'default' | 'primary' | 'brass' | 'ghost' | 'danger' | 'danger-solid'
  size?: 'sm' | 'md' | 'lg' | 'icon'
  loading?: boolean
}

export function Button({ variant = 'default', size = 'md', loading, children, className, disabled, ...rest }: ButtonProps) {
  const cls = [
    'btn',
    variant !== 'default' ? `btn--${variant}` : '',
    size !== 'md' ? `btn--${size}` : '',
    className ?? '',
  ]
    .filter(Boolean)
    .join(' ')
  return (
    <button className={cls} disabled={disabled || loading} {...rest}>
      {loading ? <span className="spinner" /> : null}
      {children}
    </button>
  )
}

/* ---------------------------------------------------------------- fields */
export function Field({
  label,
  hint,
  error,
  children,
  full,
}: {
  label?: string
  hint?: string
  error?: string
  children: ReactNode
  full?: boolean
}) {
  return (
    <label className={`field${full ? ' form-grid--full' : ''}`}>
      {label ? <span className="field__label">{label}</span> : null}
      {children}
      {error ? <span className="field__error">{error}</span> : hint ? <span className="field__hint">{hint}</span> : null}
      {!error && hint ? <span className="field__hint">{hint}</span> : null}
    </label>
  )
}

/** Values here are often Latin (names, emails, codes) inside an Arabic page;
 *  dir=auto lets each field follow its own first letter unless a caller pins it. */
export const Input = ({ dir = 'auto', ...props }: InputHTMLAttributes<HTMLInputElement>) => (
  <input dir={dir} {...props} className={`input ${props.className ?? ''}`} />
)

export const Select = (props: SelectHTMLAttributes<HTMLSelectElement>) => (
  <select {...props} className={`select ${props.className ?? ''}`} />
)

export const Textarea = (props: TextareaHTMLAttributes<HTMLTextAreaElement>) => (
  <textarea {...props} className={`textarea ${props.className ?? ''}`} />
)

export function SearchInput({
  value,
  onChange,
  placeholder,
}: {
  value: string
  onChange: (v: string) => void
  placeholder?: string
}) {
  const { t } = useI18n()
  const inputRef = useRef<HTMLInputElement>(null)
  const hasText = value.length > 0
  return (
    <div className={`search${hasText ? ' search--has' : ''}`}>
      <Search />
      <input
        ref={inputRef}
        className="input"
        value={value}
        placeholder={placeholder}
        onChange={(e) => onChange(e.target.value)}
        onKeyDown={(e) => {
          if (e.key !== 'Escape' || !value) return
          // Emptying the field stops here: the sheet, drawer or dialog behind the
          // field must not also close because the reader was clearing a search.
          e.preventDefault()
          e.stopPropagation()
          onChange('')
        }}
      />
      {hasText ? (
        <button
          type="button"
          className="search__clear"
          aria-label={t('common.clearSearch')}
          title={t('common.clearSearch')}
          onClick={() => {
            onChange('')
            inputRef.current?.focus({ preventScroll: true })
          }}
        >
          <X size={14} />
        </button>
      ) : null}
    </div>
  )
}

/* ---------------------------------------------------------------- card */
export function Card({
  title,
  sub,
  action,
  flush,
  children,
  className,
  id,
}: {
  title?: ReactNode
  sub?: ReactNode
  action?: ReactNode
  flush?: boolean
  children: ReactNode
  className?: string
  /** Anchor target, for a page that links to its own sections. */
  id?: string
}) {
  return (
    <section className={`card ${className ?? ''}`} id={id}>
      {title || action ? (
        <header className="card__head">
          <div>
            {title ? <h2 className="card__title">{title}</h2> : null}
            {sub ? <p className="card__sub">{sub}</p> : null}
          </div>
          {action}
        </header>
      ) : null}
      <div className={`card__body${flush ? ' card__body--flush' : ''}`}>{children}</div>
    </section>
  )
}

/* ---------------------------------------------------------------- bdi */
/** Isolates a run of text so a Latin name keeps its punctuation and order inside RTL. */
export const Bdi = ({ children }: { children: ReactNode }) => <bdi>{children}</bdi>

/* ---------------------------------------------------------------- pills */
export function Pill({
  tone = 'neutral',
  outline,
  children,
}: {
  tone?: Tone
  outline?: boolean
  children: ReactNode
}) {
  return <span className={`pill pill--${tone}${outline ? ' pill--outline' : ''}`}>{children}</span>
}

/**
 * A status and a payment are different things, so they are different objects: the
 * status is a filled pill with a dot, the payment a hollow pill with no dot. Where
 * there is no column header to say which is which, the payment also names itself.
 */
export function StatusPill({
  value,
  kind,
  withLabel,
}: {
  value: string
  kind: 'order' | 'approval' | 'payment'
  withLabel?: boolean
}) {
  const label = useEnumLabel()
  const { t } = useI18n()
  if (kind === 'payment') {
    return (
      <Pill tone={paymentStatusTone[value] ?? 'neutral'} outline>
        {withLabel ? <span className="pill__kind">{t('ord.payment')}:</span> : null}
        {label(value)}
      </Pill>
    )
  }
  const map = kind === 'order' ? orderStatusTone : approvalStatusTone
  return <Pill tone={map[value] ?? 'neutral'}>{label(value)}</Pill>
}

/* ---------------------------------------------------------------- money */
export function Money({
  value,
  tone,
  bare,
}: {
  value: number | null | undefined
  tone?: 'pos' | 'neg'
  /** Figures only: the unit lives in the column header. */
  bare?: boolean
}) {
  const { lang } = useI18n()
  return (
    <span className={`money${tone ? ` money--${tone}` : ''}`}>
      {bare ? num(value) : fmtMoney(value, lang)}
    </span>
  )
}

/** The unit that sits in a money column's header: الإجمالي (ج.م) */
export function UnitHead({ label }: { label: string }) {
  const { lang } = useI18n()
  return (
    <span className="unit-head">
      {label} <span className="unit-head__unit">({lang === 'ar' ? 'ج.م' : 'EGP'})</span>
    </span>
  )
}

/* ---------------------------------------------------------------- states */
export function EmptyState({ title, body, action }: { title?: string; body?: string; action?: ReactNode }) {
  const { t } = useI18n()
  return (
    <div className="empty">
      <div className="empty__title">{title ?? t('common.empty.title')}</div>
      <div className="empty__body">{body ?? t('common.empty.body')}</div>
      {action}
    </div>
  )
}

export function ErrorState({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  const { t } = useI18n()
  // A refusal is not a failure to load: say what it is, in the reader's language,
  // instead of printing the HTTP reason phrase the API sent.
  const status = error instanceof ApiError ? error.status : null
  const denied = status === 401 || status === 403
  const message = denied
    ? t(status === 401 ? 'common.error.session' : 'common.error.forbidden')
    : error instanceof Error
      ? error.message
      : String(error)
  return (
    <div className="empty">
      <AlertTriangle size={20} style={{ color: 'var(--coral-500)' }} />
      <div className="empty__title">{t(denied ? 'common.error.denied' : 'common.error.title')}</div>
      <div className="empty__body">{message}</div>
      {onRetry ? (
        <Button size="sm" onClick={onRetry} style={{ marginTop: 8 }}>
          {t('common.retry')}
        </Button>
      ) : null}
    </div>
  )
}

export function SkeletonRows({ rows = 6, cols = 5 }: { rows?: number; cols?: number }) {
  return (
    <div style={{ padding: 16, display: 'grid', gap: 10 }}>
      {Array.from({ length: rows }).map((_, r) => (
        <div key={r} style={{ display: 'grid', gridTemplateColumns: `repeat(${cols}, 1fr)`, gap: 12 }}>
          {Array.from({ length: cols }).map((_, c) => (
            <div key={c} className="skeleton" style={{ height: 12, width: c === 0 ? '70%' : '45%' }} />
          ))}
        </div>
      ))}
    </div>
  )
}

/* ---------------------------------------------------------------- pager */
/* Which pager button the reader pressed from the keyboard. The pager unmounts
   while the next page is fetched, so the intent to come back to that control has
   to outlive the component instance: without it the pressed button is replaced,
   focus drops to the body, and the next Tab restarts at the top of the document. */
let pendingPagerFocus: { dir: 'prev' | 'next'; at: number } | null = null
const PAGER_FOCUS_TTL = 5000

export function Pager({
  page,
  pageSize,
  totalCount,
  hasNext,
  hasPrevious,
  onPage,
  range,
}: {
  page: number
  pageSize: number
  totalCount: number
  hasNext: boolean
  hasPrevious: boolean
  onPage: (p: number) => void
  /** What the reader is actually looking at, when a filter has narrowed the
   *  rows below the page the server sent. Paging still moves server pages. */
  range?: { from: number; to: number; total: number }
}) {
  const { t, isRTL } = useI18n()
  const rootRef = useRef<HTMLDivElement>(null)
  const prevRef = useRef<HTMLButtonElement>(null)
  const nextRef = useRef<HTMLButtonElement>(null)
  const from = totalCount === 0 ? 0 : (page - 1) * pageSize + 1
  const to = Math.min(page * pageSize, totalCount)

  // Runs on mount as well as on every later render, because the pager is
  // unmounted for the length of the fetch and comes back already showing the
  // new range. Focus is restored without scrolling: the reveal below owns the
  // scroll position on a phone.
  useEffect(() => {
    const pending = pendingPagerFocus
    if (!pending) return
    if (Date.now() - pending.at > PAGER_FOCUS_TTL) {
      pendingPagerFocus = null
      return
    }
    pendingPagerFocus = null
    const primary = pending.dir === 'prev' ? prevRef.current : nextRef.current
    const secondary = pending.dir === 'prev' ? nextRef.current : prevRef.current
    const target = primary && !primary.disabled ? primary : secondary && !secondary.disabled ? secondary : null
    target?.focus({ preventScroll: true })
  })

  // On a phone the new page lands below the fold with its headers off screen;
  // bring the table head back into view once the rows are rendered.
  const go = (p: number, dir: 'prev' | 'next', fromKeyboard: boolean) => {
    if (fromKeyboard) pendingPagerFocus = { dir, at: Date.now() }
    onPage(p)
    revealTableHead(rootRef.current)
  }
  return (
    <div className="pager" ref={rootRef}>
      <span className="num" aria-live="polite" aria-atomic="true">
        {t('common.showing', range ?? { from, to, total: totalCount })}
      </span>
      <div className="pager__controls">
        <button
          ref={prevRef}
          className="pager__btn"
          disabled={!hasPrevious}
          onClick={(e) => go(page - 1, 'prev', e.detail === 0)}
          aria-label={t('common.prev')}
        >
          {isRTL ? <ChevronRight /> : <ChevronLeft />}
        </button>
        <span className="num" style={{ padding: '0 6px' }}>
          {page}
        </span>
        <button
          ref={nextRef}
          className="pager__btn"
          disabled={!hasNext}
          onClick={(e) => go(page + 1, 'next', e.detail === 0)}
          aria-label={t('common.next')}
        >
          {isRTL ? <ChevronLeft /> : <ChevronRight />}
        </button>
      </div>
    </div>
  )
}

/* ---------------------------------------------------------------- drawer */
export function Drawer({
  open,
  onClose,
  title,
  sub,
  children,
  footer,
  width,
}: {
  open: boolean
  onClose: () => void
  title: string
  sub?: string
  children: ReactNode
  footer?: ReactNode
  width?: number
}) {
  useEffect(() => {
    if (!open) return
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose()
    }
    document.addEventListener('keydown', onKey)
    document.body.style.overflow = 'hidden'
    return () => {
      document.removeEventListener('keydown', onKey)
      document.body.style.overflow = ''
    }
  }, [open, onClose])

  if (!open) return null
  return createPortal(
    <>
      <div className="overlay" onClick={onClose} />
      <aside
        className="drawer"
        style={width ? { width: `min(${width}px, calc(100vw - 24px))` } : undefined}
        role="dialog"
        aria-modal="true"
      >
        <header className="drawer__head">
          <div>
            <h2 className="drawer__title">{title}</h2>
            {sub ? <p className="drawer__sub">{sub}</p> : null}
          </div>
          <button className="iconbtn" onClick={onClose} aria-label="close">
            <X />
          </button>
        </header>
        <div className="drawer__body">{children}</div>
        {footer ? <footer className="drawer__foot">{footer}</footer> : null}
      </aside>
    </>,
    document.body,
  )
}

/* ------------------------------------------------------- confirm dialog */
/** A blocking question before something irreversible. The error slot keeps the
 *  server's own refusal visible (a foreign key or a business rule), instead of
 *  closing as if the delete had worked. */
export function ConfirmDialog({
  open,
  title,
  body,
  confirmLabel,
  cancelLabel,
  busy,
  error,
  onConfirm,
  onClose,
}: {
  open: boolean
  title: string
  body?: string
  confirmLabel: string
  cancelLabel: string
  busy?: boolean
  error?: string | null
  onConfirm: () => void
  onClose: () => void
}) {
  useEffect(() => {
    if (!open) return
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !busy) onClose()
    }
    document.addEventListener('keydown', onKey)
    return () => document.removeEventListener('keydown', onKey)
  }, [open, busy, onClose])

  if (!open) return null
  return createPortal(
    <>
      <div className="overlay" onClick={() => (busy ? undefined : onClose())} />
      <div className="dialog" role="alertdialog" aria-modal="true">
        <div className="dialog__head">
          <span className="dialog__mark">
            <AlertTriangle />
          </span>
          <h2 className="dialog__title">{title}</h2>
        </div>
        {body ? <p className="dialog__body">{body}</p> : null}
        {error ? (
          <div className="notice notice--error" style={{ marginTop: 12 }}>
            <span>{error}</span>
          </div>
        ) : null}
        <div className="dialog__foot">
          <Button onClick={onClose} disabled={busy}>
            {cancelLabel}
          </Button>
          <Button variant="danger-solid" loading={busy} onClick={onConfirm}>
            {confirmLabel}
          </Button>
        </div>
      </div>
    </>,
    document.body,
  )
}

/* ---------------------------------------------------------------- toasts */
type Toast = { id: number; message: string; tone: 'ok' | 'error' }
const ToastContext = createContext<{ push: (message: string, tone?: 'ok' | 'error') => void } | null>(null)

export function ToastProvider({ children }: { children: ReactNode }) {
  const [items, setItems] = useState<Toast[]>([])
  const idRef = useRef(1)

  const push = useCallback((message: string, tone: 'ok' | 'error' = 'ok') => {
    const id = idRef.current++
    setItems((prev) => [...prev, { id, message, tone }])
    setTimeout(() => setItems((prev) => prev.filter((t) => t.id !== id)), tone === 'error' ? 7000 : 4000)
  }, [])

  const value = useMemo(() => ({ push }), [push])

  return (
    <ToastContext.Provider value={value}>
      {children}
      {createPortal(
        <div className="toasts">
          {items.map((t) => (
            <div key={t.id} className={`toast${t.tone === 'error' ? ' toast--error' : ''}`}>
              {t.tone === 'error' ? <AlertTriangle /> : <Check />}
              <span>{t.message}</span>
            </div>
          ))}
        </div>,
        document.body,
      )}
    </ToastContext.Provider>
  )
}

export function useToast() {
  const ctx = useContext(ToastContext)
  if (!ctx) throw new Error('useToast outside provider')
  return ctx.push
}

/* ---------------------------------------------------------------- page header */
export function PageHeader({
  title,
  sub,
  actions,
}: {
  title: string
  sub?: ReactNode
  actions?: ReactNode
}) {
  return (
    <div className="page__head">
      <div>
        <h1 className="page__title">{title}</h1>
        {sub ? <p className="page__sub">{sub}</p> : null}
      </div>
      {actions ? <div className="page__actions">{actions}</div> : null}
    </div>
  )
}

/* ---------------------------------------------------------------- tabs */
export function Tabs<T extends string>({
  tabs,
  value,
  onChange,
}: {
  tabs: { id: T; label: string; count?: number }[]
  value: T
  onChange: (id: T) => void
}) {
  return (
    <div className="tabs">
      {tabs.map((tab) => (
        <button
          key={tab.id}
          className={`tab${tab.id === value ? ' tab--active' : ''}`}
          onClick={() => onChange(tab.id)}
        >
          {tab.label}
          {tab.count != null ? <span className="tab__count num">{tab.count}</span> : null}
        </button>
      ))}
    </div>
  )
}

/* ---------------------------------------------------------------- meter */
export function Meter({
  value,
  max,
  low,
  mark,
}: {
  value: number
  max: number
  low?: boolean
  /** The reorder threshold, drawn on the track in the same units as value. */
  mark?: number
}) {
  const pct = max <= 0 ? 0 : Math.min(100, Math.round((value / max) * 100))
  const markPct = mark == null || max <= 0 ? null : Math.min(100, Math.max(0, (mark / max) * 100))
  return (
    <div className="meter">
      <div className="meter__track">
        <div className={`meter__fill${low ? ' meter__fill--low' : ''}`} style={{ width: `${pct}%` }} />
        {markPct == null ? null : (
          <span className="meter__tick" style={{ insetInlineStart: `${markPct}%` }} aria-hidden="true" />
        )}
      </div>
      <span className="meter__num">{value}</span>
    </div>
  )
}
