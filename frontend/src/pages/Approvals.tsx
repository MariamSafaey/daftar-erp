import { useEffect, useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { AnimatePresence, motion } from 'motion/react'
import { Check, Clock3, X } from 'lucide-react'
import { api, type Paged } from '../lib/api'
import { useAuth } from '../lib/auth'
import { enumLabelFor, hasDictKey, hasEnumLabel, useEnumLabel, useI18n } from '../lib/i18n'
import { dateTime, money, num, relative } from '../lib/format'
import type { Approval } from '../lib/types'
import { Donut, HBars } from '../ui/charts'
import {
  Button,
  Card,
  Drawer,
  EmptyState,
  ErrorState,
  Field,
  PageHeader,
  Pill,
  SkeletonRows,
  StatusPill,
  Textarea,
  useToast,
} from '../ui/primitives'

const parsePayload = (json: string | null): Record<string, unknown> => {
  if (!json) return {}
  try {
    return JSON.parse(json) as Record<string, unknown>
  } catch {
    return {}
  }
}

/** The money or quantity a request is really about, read from its own payload. */
function headline(a: Approval, lang: 'ar' | 'en') {
  const p = parsePayload(a.payloadJson)
  const pick = (...keys: string[]) => {
    for (const k of keys) {
      const v = p[k]
      if (typeof v === 'number') return v
      if (typeof v === 'string' && v.trim() !== '' && !Number.isNaN(Number(v))) return Number(v)
    }
    return null
  }
  const moneyKeys = ['Amount', 'amount', 'Total', 'total', 'Discount', 'discount', 'Value', 'value']
  const qtyKeys = ['Quantity', 'quantity', 'Delta', 'delta']

  const amount = pick(...moneyKeys)
  if (amount != null && amount !== 0) return { value: money(Math.abs(amount), lang), kind: 'money' as const }

  const qty = pick(...qtyKeys)
  if (qty != null) return { value: `${qty > 0 ? '+' : '−'}${Math.abs(qty)}`, kind: 'qty' as const }

  return { value: '—', kind: 'none' as const }
}

type BulkResult = { id: string; label: string; ok: boolean; message?: string }

const columns = [
  { id: 'Pending', dot: 'var(--amber-500)', titleAr: 'بانتظار المراجعة', titleEn: 'Waiting' },
  { id: 'Approved', dot: 'var(--teal-600)', titleAr: 'تمت الموافقة', titleEn: 'Approved' },
  { id: 'Rejected', dot: 'var(--coral-500)', titleAr: 'مرفوضة', titleEn: 'Rejected' },
] as const

export default function Approvals() {
  const { t, lang } = useI18n()
  const { user, can } = useAuth()
  const label = useEnumLabel()
  const toast = useToast()
  const qc = useQueryClient()

  const [selected, setSelected] = useState<Approval | null>(null)
  const [picked, setPicked] = useState<Set<string>>(new Set())
  const [bulkResults, setBulkResults] = useState<BulkResult[] | null>(null)
  const [decision, setDecision] = useState<'approve' | 'reject' | null>(null)
  const [comment, setComment] = useState('')
  const [error, setError] = useState<string | null>(null)

  const lists = useQuery({
    queryKey: ['approvals', 'board'],
    queryFn: async () => {
      const [pending, approved, rejected] = await Promise.all([
        api.get<Paged<Approval>>('/approvals', { status: 'Pending', pageSize: 50 }),
        api.get<Paged<Approval>>('/approvals', { status: 'Approved', pageSize: 20 }),
        api.get<Paged<Approval>>('/approvals', { status: 'Rejected', pageSize: 20 }),
      ])
      return { Pending: pending, Approved: approved, Rejected: rejected }
    },
    refetchInterval: 45_000,
  })

  const decide = useMutation({
    mutationFn: () => api.post(`/approvals/${selected!.id}/${decision}`, { comments: comment.trim() || null }),
    onSuccess: () => {
      toast(decision === 'approve' ? t('apr.approved') : t('apr.rejected'))
      setDecision(null)
      setSelected(null)
      setComment('')
      qc.invalidateQueries({ queryKey: ['approvals'] })
      qc.invalidateQueries({ queryKey: ['stock'] })
      qc.invalidateQueries({ queryKey: ['orders'] })
      qc.invalidateQueries({ queryKey: ['reports'] })
      qc.invalidateQueries({ queryKey: ['products'] })
    },
    onError: (e: Error) => setError(e.message),
  })

  const pendingItems = lists.data?.Pending.items ?? []
  const pendingById = useMemo(() => new Map(pendingItems.map((a) => [a.id, a])), [pendingItems])

  // A request that left Pending (decided elsewhere, or by the hub) drops out of
  // the selection instead of lingering as a count that cannot be acted on.
  useEffect(() => {
    setPicked((prev) => {
      if (prev.size === 0) return prev
      const next = new Set([...prev].filter((id) => pendingById.has(id)))
      return next.size === prev.size ? prev : next
    })
  }, [pendingById])

  const togglePick = (id: string) =>
    setPicked((prev) => {
      const next = new Set(prev)
      if (next.has(id)) next.delete(id)
      else next.add(id)
      return next
    })

  /** Bulk decisions run one request at a time so each item keeps its own
   *  answer: the API enforces the rung and the ceiling per request, and a
   *  refusal on one item must not read as a refusal of the whole batch. */
  const bulk = useMutation({
    mutationFn: async (kind: 'approve' | 'reject') => {
      const results: BulkResult[] = []
      for (const id of [...picked]) {
        const item = pendingById.get(id)
        const labelText = item ? label(item.action) : id
        try {
          await api.post(`/approvals/${id}/${kind}`, { comments: null })
          results.push({ id, label: labelText, ok: true })
        } catch (e) {
          results.push({ id, label: labelText, ok: false, message: e instanceof Error ? e.message : String(e) })
        }
      }
      return results
    },
    onSuccess: (results) => {
      setBulkResults(results)
      setPicked(new Set())
      qc.invalidateQueries({ queryKey: ['approvals'] })
      qc.invalidateQueries({ queryKey: ['stock'] })
      qc.invalidateQueries({ queryKey: ['orders'] })
      qc.invalidateQueries({ queryKey: ['reports'] })
      qc.invalidateQueries({ queryKey: ['products'] })
      qc.invalidateQueries({ queryKey: ['notifications'] })
    },
  })

  // How the board is distributed right now. Counted from the same three lists
  // the columns render, so the chart and the board can never disagree.
  const boardMix = useMemo(() => {
    const d = lists.data
    if (!d) return []
    return [
      { label: label('Pending'), value: d.Pending.totalCount, tone: 'pending' as const },
      { label: label('Approved'), value: d.Approved.totalCount, tone: 'approved' as const },
      { label: label('Rejected'), value: d.Rejected.totalCount, tone: 'rejected' as const },
    ].filter((x) => x.value > 0)
  }, [lists.data, lang, label])

  const boardTotal = boardMix.reduce((sum, x) => sum + x.value, 0)

  // Pending requests grouped by the rung they are waiting on. The API carries
  // requiredApprovalLevel and the roles that can decide it, so the chart names
  // the role rather than making the reader decode a level number.
  const waitingByRung = useMemo(() => {
    const map = new Map<number, { role: string; count: number }>()
    for (const a of lists.data?.Pending.items ?? []) {
      const level = a.requiredApprovalLevel ?? 0
      const role = a.awaitingRoles?.[0] ? label(a.awaitingRoles[0]) : lang === 'ar' ? 'أي مسؤول' : 'any approver'
      const slot = map.get(level) ?? { role, count: 0 }
      slot.count += 1
      map.set(level, slot)
    }
    return [...map.entries()]
      .sort((a, b) => a[0] - b[0])
      .map(([level, v]) => ({
        label: v.role,
        value: v.count,
        hint:
          level > 0
            ? lang === 'ar'
              ? `مستوى ${level}`
              : `level ${level}`
            : lang === 'ar'
              ? 'غير مرتبط بسقف'
              : 'no ceiling gate',
      }))
  }, [lists.data, lang])

  /** The request's own reason, in the reader's language. A row written before
   *  reasonCode existed keeps its stored text; a code we have never seen falls
   *  back to a plain sentence instead of printing the dotted key. */
  const reasonText = (a: Approval | null): string | null => {
    if (!a) return null
    const code = a.reasonCode ?? null
    if (!code) return a.comments ?? null
    if (code === 'manual') return a.comments ?? null
    const key = `approvals.reason.${code}`
    if (!hasDictKey(key)) return t('apr.reason.unknown')
    // Facts arrive display-ready; the ones that name a role or a state go
    // through the dictionary so they read in Arabic rather than as tokens.
    const vars: Record<string, string> = {}
    for (const [k, v] of Object.entries(a.details ?? {})) {
      vars[k] = k === 'roleName' || k === 'orderStatus' || k === 'movementType' ? label(v) : v
    }
    const out = t(key as never, vars)
    // A fact the server did not send must not leave a placeholder on screen;
    // each fact is isolated so codes like STA-1002 keep their own direction.
    return out.replace(/\{\{(\w+)\}\}/g, '—').replace(/-?[A-Za-z0-9][A-Za-z0-9.\-]*/g, (m) => `\u2068${m}\u2069`)
  }

  // The payload carries ids; a person reading a request needs names. These are
  // the same lists the order screens use, fetched only while a request is open.
  const lookups = useQuery({
    queryKey: ['approvals', 'payload-lookups'],
    queryFn: async () => {
      const [products, warehouses, customers, branches] = await Promise.all([
        api.get<Paged<{ id: string; name: string; sku: string }>>('/products', { pageSize: 200 }).catch(() => null),
        api.get<unknown>('/warehouses').catch(() => null),
        api.get<Paged<{ id: string; name: string }>>('/customers', { pageSize: 200 }).catch(() => null),
        api.get<unknown>('/branches').catch(() => null),
      ])
      const list = (v: unknown): { id: string; name: string; code?: string; sku?: string }[] => {
        if (!v) return []
        if (Array.isArray(v)) return v as never
        const items = (v as { items?: unknown }).items
        return Array.isArray(items) ? (items as never) : []
      }
      const map = new Map<string, string>()
      for (const p of products?.items ?? []) map.set(p.id, p.sku ? `${p.sku} · ${p.name}` : p.name)
      for (const w of list(warehouses)) map.set(w.id, w.code ? `${w.name} (${w.code})` : w.name)
      for (const c of customers?.items ?? []) map.set(c.id, c.name)
      for (const b of list(branches)) map.set(b.id, b.name)
      return map
    },
    enabled: !!selected,
    staleTime: 5 * 60 * 1000,
    retry: false,
  })

  const canDecide = can('approvals.decide')
  const isOwn = selected?.requestedByUserId === user?.id
  const payloadRows = useMemo(() => {
    const p = parsePayload(selected?.payloadJson ?? null)
    const names = lookups.data
    const movementTypes = ['Receipt', 'Issue', 'Transfer', 'Adjustment', 'Return']
    return Object.entries(p)
      // the drawer already prints the requester's note; the payload's copy is noise
      .filter(([k]) => !(k.toLowerCase() === 'notes' && !!selected?.comments))
      .map(([k, v]) => {
      const known = enumLabelFor(k, lang)
      let value: string
      if (k === 'RequiredApprovalLevel' && selected?.awaitingRoles?.length) {
        // the level number alone means nothing; the role that decides it does
        value = label(selected.awaitingRoles[0])
      } else if (k.toLowerCase() === 'type' && typeof v === 'number' && movementTypes[v]) {
        value = label(movementTypes[v])
      } else if (typeof v === 'string' && names?.has(v)) {
        // an id in the payload reads as the thing it points at
        value = names.get(v) as string
      } else if (Array.isArray(v)) {
        value = `${v.length}`
      } else if (typeof v === 'object' && v !== null) {
        value = JSON.stringify(v)
      } else {
        value = String(v ?? '—')
      }
      return { key: k, keyLabel: known, value }
    })
  }, [selected, lookups.data, lang, label])

  return (
    <>
      <PageHeader
        title={t('apr.title')}
        sub={t('apr.sub')}
        actions={
          <Pill tone="brass">
            {lang === 'ar' ? 'بانتظار قرار' : 'Awaiting'} · {lists.data?.Pending.totalCount ?? 0}
          </Pill>
        }
      />

      {lists.isLoading ? (
        <SkeletonRows rows={5} cols={3} />
      ) : lists.isError ? (
        <ErrorState error={lists.error} onRetry={() => lists.refetch()} />
      ) : (
        <>
        <div className="grid-2 chart-card--gap">
          <Card
            title={lang === 'ar' ? 'بانتظار مَن' : 'Waiting on whom'}
            sub={
              lang === 'ar'
                ? 'الطلبات المعلّقة موزّعة على مستويات الموافقة'
                : 'Pending requests by the approval rung they sit on'
            }
          >
            {waitingByRung.length === 0 ? (
              <EmptyState title={t('apr.empty')} body={t('apr.detail')} />
            ) : (
              <HBars rows={waitingByRung} format={(n) => String(n)} tone="brass" />
            )}
          </Card>
          <Card
            title={lang === 'ar' ? 'توزيع الطلبات' : 'Requests by state'}
            sub={lang === 'ar' ? 'اللوحة كما هي الآن' : 'The board as it stands'}
          >
            {boardMix.length === 0 ? (
              <EmptyState title={t('apr.empty')} body={t('apr.detail')} />
            ) : (
              <Donut
                slices={boardMix}
                centerLabel={lang === 'ar' ? 'طلب' : 'requests'}
                centerValue={String(boardTotal)}
              />
            )}
          </Card>
        </div>
        <div className="board">
          {columns.map((col) => {
            const page = lists.data?.[col.id]
            const items = page?.items ?? []
            return (
              <div className="column" key={col.id}>
                <div className="column__head">
                  <span className="column__dot" style={{ background: col.dot }} />
                  <span className="column__title">{lang === 'ar' ? col.titleAr : col.titleEn}</span>
                  <span className="column__count">{page?.totalCount ?? 0}</span>
                </div>

                <AnimatePresence initial={false}>
                  {items.map((a, i) => {
                    const head = headline(a, lang)
                    return (
                      <motion.div
                        key={a.id}
                        className={`req${
                          a.status === 'Pending' && a.canDecide !== false && a.requestedByUserId !== user?.id
                            ? ' req--mine'
                            : ''
                        }${head.kind === 'none' ? ' req--nomoney' : ''}`}
                        layout
                        initial={{ opacity: 0, y: 8 }}
                        animate={{ opacity: 1, y: 0 }}
                        exit={{ opacity: 0, scale: 0.97 }}
                        transition={{ delay: Math.min(i * 0.03, 0.2), duration: 0.28, ease: [0.16, 1, 0.3, 1] }}
                        onClick={() => setSelected(a)}
                      >
                        <div className="req__top">
                          <div className="req__titles">
                            {/* The column header is the state, so the card does not
                                repeat it; the amount, when there is one, is the
                                loudest thing on the card. */}
                            <div className="req__title">{label(a.action)}</div>
                            {head.kind === 'none' ? null : (
                              <div className="req__amount">
                                {head.value}
                                {head.kind === 'qty' ? <small>{lang === 'ar' ? 'قطعة' : 'units'}</small> : null}
                              </div>
                            )}
                          </div>
                          {a.status === 'Pending' && canDecide && a.requestedByUserId !== user?.id ? (
                            <input
                              type="checkbox"
                              className="req__check"
                              checked={picked.has(a.id)}
                              aria-label={t('apr.bulk.pick')}
                              onClick={(e) => e.stopPropagation()}
                              onChange={() => togglePick(a.id)}
                            />
                          ) : null}
                        </div>

                        <div className="req__rule" />

                        <div className="req__meta">
                          {a.awaitingRoles && a.awaitingRoles.length > 0 && a.status === 'Pending' ? (
                            <span className="req__rung">
                              {lang === 'ar' ? 'بانتظار' : 'waiting on'} {label(a.awaitingRoles[0])}
                            </span>
                          ) : null}
                          <span>{a.requestedByName}</span>
                          <span className="greet__dot" />
                          <span>{relative(a.createdAt, lang)}</span>
                          <span className="greet__dot" />
                          <span className="mono">{a.entityId.slice(0, 8)}</span>
                        </div>

                        {a.status === 'Pending' && canDecide ? (
                          <div className="req__actions" onClick={(e) => e.stopPropagation()}>
                            <Button
                              size="sm"
                              variant="brass"
                              disabled={a.requestedByUserId === user?.id}
                              onClick={() => {
                                setSelected(a)
                                setError(null)
                                setComment('')
                                setDecision('approve')
                              }}
                            >
                              <Check /> {t('apr.approve')}
                            </Button>
                            <Button
                              size="sm"
                              disabled={a.requestedByUserId === user?.id}
                              onClick={() => {
                                setSelected(a)
                                setError(null)
                                setComment('')
                                setDecision('reject')
                              }}
                            >
                              <X /> {t('apr.reject')}
                            </Button>
                          </div>
                        ) : (
                          <div className="req__meta" style={{ marginTop: 10 }}>
                            <Clock3 size={12} />
                            <span>
                              {a.reviewedByName
                                ? `${a.reviewedByName} · ${a.reviewedAtUtc ? dateTime(a.reviewedAtUtc, lang) : ''}`
                                : dateTime(a.createdAt, lang)}
                            </span>
                          </div>
                        )}
                      </motion.div>
                    )
                  })}
                </AnimatePresence>

                {items.length === 0 ? (
                  <div className="req__empty">{lang === 'ar' ? 'لا شيء هنا' : 'Nothing here'}</div>
                ) : null}
              </div>
            )
          })}
        </div>
        </>
      )}

      <Drawer
        open={!!selected && !decision}
        onClose={() => setSelected(null)}
        title={selected ? label(selected.action) : ''}
        sub={
          selected
            ? `${dateTime(selected.createdAt, lang)}${
                selected.entityId ? ` · ${selected.entityId.slice(0, 8)}` : ''
              }`
            : undefined
        }
        footer={
          selected && selected.status === 'Pending' && canDecide ? (
            <>
              <Button
                variant="danger"
                disabled={isOwn}
                onClick={() => {
                  setError(null)
                  setComment('')
                  setDecision('reject')
                }}
              >
                <X /> {t('apr.reject')}
              </Button>
              <Button
                variant="brass"
                disabled={isOwn}
                onClick={() => {
                  setError(null)
                  setComment('')
                  setDecision('approve')
                }}
              >
                <Check /> {t('apr.approve')}
              </Button>
            </>
          ) : null
        }
      >
        {selected ? (
          <div className="stack gap-5">
            <div className="strip">
              <div className="strip__cell">
                <div className="strip__label">{t('apr.action')}</div>
                <div className="strip__value" style={{ fontSize: 'var(--fs-sm)' }}>
                  {label(selected.action)}
                </div>
              </div>
              <div className="strip__cell">
                <div className="strip__label">{t('apr.requestedBy')}</div>
                <div className="strip__value" style={{ fontSize: 'var(--fs-sm)' }}>
                  {selected.requestedByName}
                </div>
              </div>
              <div className="strip__cell">
                <div className="strip__label">{t('common.status')}</div>
                <div className="strip__value" style={{ fontSize: 'var(--fs-sm)' }}>
                  <StatusPill value={selected.status} kind="approval" />
                </div>
              </div>
            </div>

            {isOwn ? <div className="notice">{t('apr.selfNote')}</div> : null}

            <div>
              <div className="eyebrow" style={{ marginBottom: 8 }}>
                {t('apr.payload')}
              </div>
              {payloadRows.length > 0 ? (
                <div style={{ border: '1px solid var(--line)', borderRadius: 'var(--r-md)', overflow: 'hidden' }}>
                  <table className="table">
                    <tbody>
                      {payloadRows.map((row) => {
                        const valueLabel = hasEnumLabel(row.value) ? label(row.value) : row.value
                        return (
                          <tr key={row.key}>
                            <td className="muted" style={{ width: 160 }}>
                              {row.keyLabel ?? (lang === 'ar' ? t('aud.fieldOther') : row.key)}
                            </td>
                            <td className={row.value === row.value && /^[A-Za-z0-9 .\-()·]+$/.test(valueLabel) && !hasEnumLabel(row.value) ? '' : 'mono'}>
                              {valueLabel}
                            </td>
                          </tr>
                        )
                      })}
                    </tbody>
                  </table>
                </div>
              ) : (
                <p className="muted">—</p>
              )}
            </div>

            {reasonText(selected) ? (
              <div className="dl">
                <dt>{selected.reasonCode ? t('apr.reason') : t('common.notes')}</dt>
                <dd>{reasonText(selected)}</dd>
              </div>
            ) : null}
            {selected.reasonCode && selected.comments ? (
              <div className="dl">
                <dt>{t('apr.requesterNote')}</dt>
                <dd>{selected.comments}</dd>
              </div>
            ) : null}
            {selected.decisionComments ? (
              <div className="dl">
                <dt>{t('apr.comment')}</dt>
                <dd>{selected.decisionComments}</dd>
              </div>
            ) : null}
          </div>
        ) : null}
      </Drawer>

      <Drawer
        open={!!decision}
        onClose={() => setDecision(null)}
        title={decision === 'approve' ? t('apr.approve.title') : t('apr.reject.title')}
        sub={t('apr.decision.sub')}
        footer={
          <>
            <Button onClick={() => setDecision(null)}>{t('common.cancel')}</Button>
            <Button
              variant={decision === 'approve' ? 'brass' : 'danger'}
              loading={decide.isPending}
              onClick={() => {
                setError(null)
                decide.mutate()
              }}
            >
              {decision === 'approve' ? t('apr.approve') : t('apr.reject')}
            </Button>
          </>
        }
      >
        {selected ? (
          <>
            <div className="strip" style={{ marginBottom: 16 }}>
              <div className="strip__cell">
                <div className="strip__label">{t('apr.action')}</div>
                <div className="strip__value" style={{ fontSize: 'var(--fs-sm)' }}>
                  {label(selected.action)}
                </div>
              </div>
              <div className="strip__cell">
                <div className="strip__label">{t('apr.requestedBy')}</div>
                <div className="strip__value" style={{ fontSize: 'var(--fs-sm)' }}>
                  {selected.requestedByName}
                </div>
              </div>
            </div>
            <Field label={t('apr.comment')}>
              <Textarea value={comment} onChange={(e) => setComment(e.target.value)} />
            </Field>
            {error ? (
              <div className="notice notice--error" style={{ marginTop: 12 }}>
                <span>{error}</span>
              </div>
            ) : null}
          </>
        ) : null}
      </Drawer>

      {picked.size > 0 ? (
        <div className="bulkbar" role="region" aria-label={t('apr.bulk.selected')}>
          <span className="bulkbar__count">
            <span className="num">{num(picked.size)}</span> · {t('apr.bulk.selected')}
          </span>
          <div className="row gap-2">
            <Button
              size="sm"
              variant="brass"
              loading={bulk.isPending}
              disabled={bulk.isPending}
              onClick={() => bulk.mutate('approve')}
            >
              <Check /> {t('apr.bulk.approve')}
            </Button>
            <Button
              size="sm"
              variant="danger"
              loading={bulk.isPending}
              disabled={bulk.isPending}
              onClick={() => bulk.mutate('reject')}
            >
              <X /> {t('apr.bulk.reject')}
            </Button>
            <Button size="sm" variant="ghost" disabled={bulk.isPending} onClick={() => setPicked(new Set())}>
              {t('apr.bulk.clear')}
            </Button>
          </div>
        </div>
      ) : null}

      <Drawer
        open={!!bulkResults}
        onClose={() => setBulkResults(null)}
        title={t('apr.bulk.results')}
        sub={
          bulkResults
            ? lang === 'ar'
              ? `${num(bulkResults.filter((r) => r.ok).length)} نجحت · ${num(bulkResults.filter((r) => !r.ok).length)} لم تنجح`
              : `${bulkResults.filter((r) => r.ok).length} done · ${bulkResults.filter((r) => !r.ok).length} refused`
            : undefined
        }
        footer={<Button onClick={() => setBulkResults(null)}>{t('common.close')}</Button>}
      >
        <ul className="bulkres">
          {(bulkResults ?? []).map((r) => (
            <li className="bulkres__row" key={r.id}>
              <span className={`bulkres__dot bulkres__dot--${r.ok ? 'ok' : 'bad'}`} aria-hidden="true" />
              <div className="bulkres__body">
                <div className="t-strong">{r.label}</div>
                <div className="muted mono" style={{ fontSize: 'var(--fs-2xs)' }}>
                  {r.id.slice(0, 8)}
                </div>
                {r.message ? <div className="field-error">{r.message}</div> : null}
              </div>
              <Pill tone={r.ok ? 'sage' : 'clay'}>{r.ok ? t('apr.bulk.ok') : t('apr.bulk.fail')}</Pill>
            </li>
          ))}
        </ul>
      </Drawer>
    </>
  )
}
