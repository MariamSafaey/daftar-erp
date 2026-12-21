/* Formatting helpers. Digits stay Latin in both languages so figures never break. */

const nf0 = new Intl.NumberFormat('en-US', { maximumFractionDigits: 0 })
const nf2 = new Intl.NumberFormat('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })

export const num = (n: number | null | undefined, decimals = 0) =>
  n == null || Number.isNaN(n) ? '—' : decimals ? nf2.format(n) : nf0.format(n)

export const money = (n: number | null | undefined, lang: 'ar' | 'en' = 'ar') => {
  if (n == null || Number.isNaN(n)) return '—'
  const value = nf0.format(Math.round(n))
  return lang === 'ar' ? `${value} ج.م` : `EGP ${value}`
}

export const money2 = (n: number | null | undefined, lang: 'ar' | 'en' = 'ar') => {
  if (n == null || Number.isNaN(n)) return '—'
  const value = nf2.format(n)
  return lang === 'ar' ? `${value} ج.م` : `EGP ${value}`
}

export const compact = (n: number | null | undefined) => {
  if (n == null) return '—'
  if (Math.abs(n) >= 1_000_000) return `${nf0.format(Math.round(n / 100_000) / 10)}M`
  if (Math.abs(n) >= 10_000) return `${nf0.format(Math.round(n / 100) / 10)}K`
  return nf0.format(n)
}

const dateFmt = (lang: 'ar' | 'en', opts: Intl.DateTimeFormatOptions) =>
  new Intl.DateTimeFormat(lang === 'ar' ? 'ar-EG-u-nu-latn' : 'en-GB', opts)

export const date = (iso: string | null | undefined, lang: 'ar' | 'en' = 'ar') => {
  if (!iso) return '—'
  return dateFmt(lang, { day: 'numeric', month: 'short', year: 'numeric' }).format(new Date(iso))
}

export const dateShort = (iso: string | null | undefined, lang: 'ar' | 'en' = 'ar') => {
  if (!iso) return '—'
  return dateFmt(lang, { day: 'numeric', month: 'short' }).format(new Date(iso))
}

export const dateTime = (iso: string | null | undefined, lang: 'ar' | 'en' = 'ar') => {
  if (!iso) return '—'
  return dateFmt(lang, {
    day: 'numeric',
    month: 'short',
    hour: '2-digit',
    minute: '2-digit',
    hour12: false,
  }).format(new Date(iso))
}

export const timeOnly = (iso: string | null | undefined) => {
  if (!iso) return '—'
  return new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit', hour12: false }).format(
    new Date(iso),
  )
}

export const weekdayLong = (d: Date, lang: 'ar' | 'en' = 'ar') =>
  dateFmt(lang, { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' }).format(d)

export const relative = (iso: string | null | undefined, lang: 'ar' | 'en' = 'ar') => {
  if (!iso) return '—'
  const diff = Date.now() - new Date(iso).getTime()
  const mins = Math.round(diff / 60000)
  const ar = lang === 'ar'
  if (mins < 1) return ar ? 'الآن' : 'just now'
  if (mins < 60) return ar ? `قبل ${mins} د` : `${mins}m ago`
  const hours = Math.round(mins / 60)
  if (hours < 24) return ar ? `قبل ${hours} س` : `${hours}h ago`
  const days = Math.round(hours / 24)
  if (days < 30) return ar ? `قبل ${days} يوم` : `${days}d ago`
  return date(iso, lang)
}

export const initials = (name: string | null | undefined) =>
  (name ?? '')
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((p) => p[0])
    .join('')
    .toUpperCase() || '·'

/* ---------- domain vocabularies ---------- */
export type Tone =
  | 'neutral'
  | 'sage'
  | 'brass'
  | 'clay'
  | 'steel'
  | 'draft'
  | 'confirmed'
  | 'paid'
  | 'shipped'
  | 'completed'
  | 'cancelled'
  | 'pay-pending'
  | 'pay-settled'
  | 'pay-failed'
  | 'pay-refunded'

/* One hue per order status, laddered in lightness as well as hue so the six stay
   apart at pill size, for red-green colour blindness too. Draft and Paid used to
   share sage with Completed, and Confirmed sat next to it; nothing repeats now. */
export const orderStatusTone: Record<string, Tone> = {
  Draft: 'draft',
  Confirmed: 'confirmed',
  Paid: 'paid',
  Shipped: 'shipped',
  Completed: 'completed',
  Cancelled: 'cancelled',
}

export const approvalStatusTone: Record<string, Tone> = {
  Pending: 'brass',
  Approved: 'sage',
  Rejected: 'clay',
}

/* Payment is a different object from status: the pill is hollow, with no dot, so a
   row never reads as two statuses. These four hues only ever appear hollow. */
export const paymentStatusTone: Record<string, Tone> = {
  Pending: 'pay-pending',
  Completed: 'pay-settled',
  Failed: 'pay-failed',
  Refunded: 'pay-refunded',
}

export const movementTone: Record<string, Tone> = {
  Receipt: 'sage',
  Issue: 'steel',
  Transfer: 'brass',
  Adjustment: 'neutral',
  Return: 'sage',
}

export const signed = (type: string, quantity: number) => {
  if (type === 'Receipt' || type === 'Return') return `+${num(quantity)}`
  if (type === 'Issue') return `−${num(Math.abs(quantity))}`
  return quantity >= 0 ? `+${num(quantity)}` : `−${num(Math.abs(quantity))}`
}
