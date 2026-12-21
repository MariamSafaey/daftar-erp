import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowRight, Check, CreditCard, Pencil, RotateCcw, Trash2, Truck, X } from 'lucide-react'
import { api } from '../lib/api'
import { useAuth } from '../lib/auth'
import { useOrderAccess } from '../lib/order-access'
import { useEnumLabel, useI18n } from '../lib/i18n'
import { dateTime, money, num, paymentStatusTone } from '../lib/format'
import type { Approval, Order, Payment } from '../lib/types'
import { OrderEditDrawer } from '../ui/order-edit'
import {
  Button,
  Card,
  ConfirmDialog,
  Drawer,
  EmptyState,
  ErrorState,
  Field,
  Input,
  Money,
  Pill,
  Select,
  SkeletonRows,
  StatusPill,
  Textarea,
  useToast,
  Bdi,
} from '../ui/primitives'

const methods = [
  { value: 0, key: 'Cash' },
  { value: 1, key: 'Card' },
  { value: 2, key: 'BankTransfer' },
  { value: 3, key: 'Wallet' },
]

export default function OrderDetail() {
  const { id } = useParams()
  const navigate = useNavigate()
  const { t, lang } = useI18n()
  const { can } = useAuth()
  const access = useOrderAccess()
  const label = useEnumLabel()
  const toast = useToast()
  const qc = useQueryClient()

  const [payOpen, setPayOpen] = useState(false)
  const [editOpen, setEditOpen] = useState(false)
  const [deleteOpen, setDeleteOpen] = useState(false)
  const [deleteError, setDeleteError] = useState<string | null>(null)
  const [cancelOpen, setCancelOpen] = useState(false)
  const [approvalNotice, setApprovalNotice] = useState<Approval | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [payForm, setPayForm] = useState({ amount: '', method: 1, reference: '' })
  const [reason, setReason] = useState('')

  const order = useQuery({
    queryKey: ['order', id],
    queryFn: () => api.get<Order>(`/orders/${id}`),
    enabled: !!id,
    // The hub pushes OrderChanged for this order; the document is patched from
    // the payload, so it is not polled.
  })

  const payments = useQuery({
    queryKey: ['order-payments', id],
    queryFn: () => api.get<Payment[]>(`/orders/${id}/payments`),
    enabled: !!id && can('payments.read'),
  })

  const refresh = () => {
    qc.invalidateQueries({ queryKey: ['order', id] })
    qc.invalidateQueries({ queryKey: ['order-payments', id] })
    qc.invalidateQueries({ queryKey: ['orders'] })
    qc.invalidateQueries({ queryKey: ['approvals'] })
    qc.invalidateQueries({ queryKey: ['stock'] })
    qc.invalidateQueries({ queryKey: ['reports'] })
  }

  const action = useMutation({
    mutationFn: async ({ path, body }: { path: string; body?: unknown }) => {
      if (path === 'cancel') return api.postWithStatus<Order | Approval>(`/orders/${id}/cancel`, body)
      return { status: 200, data: await api.post<Order>(`/orders/${id}/${path}`) }
    },
    onSuccess: (res, vars) => {
      if (res.status === 202) {
        setApprovalNotice(res.data as Approval)
        toast(t('ord.queued'))
        setCancelOpen(false)
      } else {
        const messages: Record<string, string> = {
          confirm: t('ord.confirmed'),
          cancel: t('ord.cancelled'),
          ship: t('ord.shipped'),
          complete: t('ord.completed'),
        }
        toast(messages[vars.path] ?? t('common.saved'))
        setCancelOpen(false)
      }
      refresh()
    },
    onError: (e: Error) => setError(e.message),
  })

  /* Deleting is a draft-only move and the server has the last word: an order
     whose stock left the warehouse, or that carries payments, comes back with a
     sentence saying so, and that sentence stays on screen in the dialog. */
  const remove = useMutation({
    mutationFn: () => api.del<void>(`/orders/${id}`),
    onSuccess: () => {
      toast(t('ord.delete.done'))
      setDeleteOpen(false)
      qc.invalidateQueries({ queryKey: ['orders'] })
      qc.invalidateQueries({ queryKey: ['approvals'] })
      qc.invalidateQueries({ queryKey: ['dashboard'] })
      qc.invalidateQueries({ queryKey: ['reports'] })
      navigate('/orders')
    },
    onError: (e: Error) => setDeleteError(e.message),
  })

  const pay = useMutation({
    mutationFn: () =>
      api.post(`/orders/${id}/payments`, {
        amount: Number(payForm.amount),
        method: Number(payForm.method),
        reference: payForm.reference.trim() || null,
      }),
    onSuccess: () => {
      toast(t('ord.paid.ok'))
      setPayOpen(false)
      setPayForm({ amount: '', method: 1, reference: '' })
      refresh()
    },
    onError: (e: Error) => setError(e.message),
  })

  const refund = useMutation({
    mutationFn: (paymentId: string) => api.post(`/payments/${paymentId}/refund`),
    onSuccess: () => {
      toast(t('ord.refunded'))
      refresh()
    },
    onError: (e: Error) => toast(e.message, 'error'),
  })

  if (order.isLoading) {
    return (
      <Card>
        <SkeletonRows rows={6} cols={4} />
      </Card>
    )
  }

  if (order.isError || !order.data) {
    return <ErrorState error={order.error} onRetry={() => order.refetch()} />
  }

  const o = order.data
  const balance = o.total - o.paidAmount
  /* The permission opens the door; the order decides whether this account may
     walk through it. The server asks the same question in OrderAccessPolicy. */
  const mayModify = access.mayModify(o)
  const canWrite = can('orders.write') && mayModify
  const canPay = can('payments.write') && mayModify

  const steps = [
    { key: 'draft', at: o.createdAt },
    { key: 'confirmed', at: o.confirmedAtUtc },
    { key: 'paid', at: o.paidAmount >= o.total && o.total > 0 ? o.confirmedAtUtc : null },
    { key: 'shipped', at: ['Shipped', 'Completed'].includes(o.status) ? o.confirmedAtUtc : null },
    { key: 'completed', at: o.completedAtUtc },
  ]
  const reached = (key: string) => {
    const rank: Record<string, number> = { Draft: 0, Confirmed: 1, Paid: 2, Shipped: 3, Completed: 4 }
    const idx: Record<string, number> = { draft: 0, confirmed: 1, paid: 2, shipped: 3, completed: 4 }
    return rank[o.status] >= idx[key]
  }

  return (
    <>
      <div className="row gap-3" style={{ marginBottom: 18 }}>
        <Link to="/orders" className="row gap-1 linkish" style={{ fontSize: 'var(--fs-xs)' }}>
          <ArrowRight size={13} style={{ transform: lang === 'ar' ? 'none' : 'rotate(180deg)' }} />
          {t('ord.title')}
        </Link>
      </div>

      <div className="page__head">
        <div>
          <div className="row gap-3">
            <h1 className="docid mono">{o.orderNumber}</h1>
            <StatusPill value={o.status} kind="order" />
            <StatusPill value={o.paymentStatus} kind="payment" />
          </div>
          <p className="page__sub">
            <Bdi>{o.customerName}</Bdi> · {o.branchName} · {o.warehouseName} · {dateTime(o.createdAt, lang)}
            {o.createdByName ? (
              <>
                {' · '}
                {t('ord.raisedBy')} <Bdi>{o.createdByName}</Bdi>
              </>
            ) : null}
          </p>
        </div>

        <div className="page__actions">
          {canWrite && o.status === 'Draft' ? (
            <Button
              onClick={() => {
                setError(null)
                setEditOpen(true)
              }}
            >
              <Pencil /> {t('ord.edit')}
            </Button>
          ) : null}
          {canWrite && o.status === 'Draft' ? (
            <Button
              variant="ghost"
              onClick={() => {
                setDeleteError(null)
                setDeleteOpen(true)
              }}
            >
              <Trash2 /> {t('ord.delete')}
            </Button>
          ) : null}
          {canWrite && o.status === 'Draft' ? (
            <Button variant="primary" onClick={() => action.mutate({ path: 'confirm' })} loading={action.isPending}>
              <Check /> {t('ord.confirm')}
            </Button>
          ) : null}
          {canWrite && ['Draft', 'Confirmed', 'Paid'].includes(o.status) ? (
            <Button variant="danger" onClick={() => setCancelOpen(true)}>
              <X /> {t('ord.cancel')}
            </Button>
          ) : null}
          {canWrite && o.status === 'Paid' ? (
            <Button variant="primary" onClick={() => action.mutate({ path: 'ship' })} loading={action.isPending}>
              <Truck /> {t('ord.ship')}
            </Button>
          ) : null}
          {canWrite && o.status === 'Shipped' ? (
            <Button variant="primary" onClick={() => action.mutate({ path: 'complete' })} loading={action.isPending}>
              <Check /> {t('ord.complete')}
            </Button>
          ) : null}
          {canPay && !['Cancelled'].includes(o.status) && balance > 0 ? (
            <Button
              onClick={() => {
                setError(null)
                setPayForm({ amount: String(balance), method: 1, reference: '' })
                setPayOpen(true)
              }}
            >
              <CreditCard /> {t('ord.pay')}
            </Button>
          ) : null}
        </div>
      </div>

      {canWrite && !['Draft', 'Cancelled'].includes(o.status) ? (
        <div className="notice" style={{ marginBottom: 16 }}>
          <span>{t('ord.edit.locked')}</span>
        </div>
      ) : null}

      {approvalNotice ? (
        <div className="notice" style={{ marginBottom: 16 }}>
          <span>
            {t('ord.queued')} · {label(approvalNotice.action)}
          </span>
        </div>
      ) : null}
      {error ? (
        <div className="notice notice--error" style={{ marginBottom: 16 }}>
          <span>{error}</span>
        </div>
      ) : null}

      <div className="detail-grid">
        <div className="stack gap-5">
          <Card title={t('ord.items')} sub={`${num(o.items.length)} ${lang === 'ar' ? 'بند' : 'lines'}`} flush>
            <div className="table-wrap">
              <table className="table table--fit">
                <thead>
                  <tr>
                    <th className="col-sku">{t('cat.sku')}</th>
                    <th>{t('common.product')}</th>
                    <th className="t-num">{t('common.quantity')}</th>
                    <th className="t-num col-price">{t('common.price')}</th>
                    <th className="t-num">{t('common.total')}</th>
                  </tr>
                </thead>
                <tbody>
                  {o.items.map((item) => (
                    <tr key={item.id}>
                      <td className="mono t-strong col-sku">{item.sku}</td>
                      <td><Bdi>{item.productName}</Bdi></td>
                      <td className="t-num">{num(item.quantity)}</td>
                      <td className="t-num muted col-price">
                        <Money value={item.unitPrice} />
                      </td>
                      <td className="t-num">
                        <Money value={item.lineTotal} />
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <div className="ledger-wrap">
              <div className="ledger">
                <Row label={t('ord.subtotal')} value={money(o.subTotal, lang)} />
                <Row label={t('ord.discount')} value={o.discount ? `− ${money(o.discount, lang)}` : '—'} />
                <Row label={t('ord.tax')} value={o.tax ? money(o.tax, lang) : '—'} />
                <div className="ledger__rule" />
                <Row label={t('ord.total')} value={money(o.total, lang)} className="ledger__total" />
                <Row label={t('ord.paid')} value={money(o.paidAmount, lang)} />
                <Row
                  label={t('ord.remaining')}
                  value={money(balance, lang)}
                  className={balance > 0 ? 'ledger__remaining is-due' : 'ledger__remaining'}
                />
              </div>
            </div>
          </Card>

          <Card
            title={t('ord.payments')}
            sub={`${num(payments.data?.length ?? 0)} ${lang === 'ar' ? 'دفعة' : 'payments'}`}
            flush
            action={
              canPay && balance > 0 && !['Cancelled'].includes(o.status) ? (
                <Button
                  size="sm"
                  onClick={() => {
                    setError(null)
                    setPayForm({ amount: String(balance), method: 1, reference: '' })
                    setPayOpen(true)
                  }}
                >
                  <CreditCard /> {t('ord.pay')}
                </Button>
              ) : null
            }
          >
            {payments.isLoading ? (
              <SkeletonRows rows={2} cols={4} />
            ) : payments.data && payments.data.length > 0 ? (
              <div className="table-wrap">
                <table className="table">
                  <thead>
                    <tr>
                      <th>{t('common.date')}</th>
                      <th>{t('ord.pay.method')}</th>
                      <th>{t('common.reference')}</th>
                      <th>{t('common.status')}</th>
                      <th className="t-num">{t('common.amount')}</th>
                      <th />
                    </tr>
                  </thead>
                  <tbody>
                    {payments.data.map((p) => (
                      <tr key={p.id}>
                        <td className="muted num">{dateTime(p.paidAtUtc ?? p.createdAt, lang)}</td>
                        <td>{label(p.method)}</td>
                        <td className="mono muted">{p.reference ?? '—'}</td>
                        <td>
                          <Pill tone={paymentStatusTone[p.status] ?? 'neutral'}>{label(p.status)}</Pill>
                        </td>
                        <td className="t-num">
                          <Money value={p.amount} />
                        </td>
                        <td className="t-actions">
                          {canPay && p.status === 'Completed' ? (
                            <Button
                              size="sm"
                              variant="ghost"
                              onClick={() => refund.mutate(p.id)}
                              loading={refund.isPending}
                            >
                              <RotateCcw /> {t('ord.refund')}
                            </Button>
                          ) : null}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ) : (
              <EmptyState title={t('ord.noPayments')} body={t('ord.pay.sub', { amount: money(balance, lang) })} />
            )}
          </Card>
        </div>

        <div className="stack gap-5">
          <Card title={t('ord.history')}>
            <div className="timeline">
              {steps.map((s) => (
                <div
                  key={s.key}
                  className={`timeline__item${reached(s.key) ? ' timeline__item--active' : ''}`}
                >
                  <div className="timeline__title">{t(`ord.step.${s.key}` as never)}</div>
                  <div className="timeline__meta">{s.at ? dateTime(s.at, lang) : '—'}</div>
                </div>
              ))}
              {o.status === 'Cancelled' ? (
                <div className="timeline__item timeline__item--active">
                  <div className="timeline__title">{t('ord.step.cancelled')}</div>
                  <div className="timeline__meta">{o.cancellationReason ?? '—'}</div>
                </div>
              ) : null}
            </div>
          </Card>

          <Card title={t('ord.notes')}>
            <div className="dl">
              <dt>{t('ord.customer')}</dt>
              <dd><Bdi>{o.customerName}</Bdi></dd>
              <dt>{t('common.branch')}</dt>
              <dd>{o.branchName}</dd>
              <dt>{t('common.warehouse')}</dt>
              <dd>{o.warehouseName}</dd>
              <dt>{t('ord.notes')}</dt>
              <dd>{o.notes ?? '—'}</dd>
            </div>
          </Card>
        </div>
      </div>

      {/* record payment */}
      <Drawer
        open={payOpen}
        onClose={() => setPayOpen(false)}
        title={t('ord.pay.title')}
        sub={t('ord.pay.sub', { amount: money(balance, lang) })}
        footer={
          <>
            <Button onClick={() => setPayOpen(false)}>{t('common.cancel')}</Button>
            <Button
              variant="primary"
              loading={pay.isPending}
              disabled={!payForm.amount || Number(payForm.amount) <= 0}
              onClick={() => {
                setError(null)
                pay.mutate()
              }}
            >
              {t('common.save')}
            </Button>
          </>
        }
      >
        <div className="form-grid">
          <Field label={t('ord.pay.amount')}>
            <Input
              type="number"
              dir="ltr"
              value={payForm.amount}
              onChange={(e) => setPayForm({ ...payForm, amount: e.target.value })}
            />
          </Field>
          <Field label={t('ord.pay.method')}>
            <Select
              value={payForm.method}
              onChange={(e) => setPayForm({ ...payForm, method: Number(e.target.value) })}
            >
              {methods.map((m) => (
                <option key={m.value} value={m.value}>
                  {label(m.key)}
                </option>
              ))}
            </Select>
          </Field>
          <Field label={t('common.reference')} full>
            <Input
              dir="ltr"
              value={payForm.reference}
              onChange={(e) => setPayForm({ ...payForm, reference: e.target.value })}
              placeholder="CARD-0001"
            />
          </Field>
        </div>
        {error ? (
          <div className="notice notice--error" style={{ marginTop: 12 }}>
            <span>{error}</span>
          </div>
        ) : null}
      </Drawer>

      {/* cancel */}
      <Drawer
        open={cancelOpen}
        onClose={() => setCancelOpen(false)}
        title={t('ord.cancel.title')}
        sub={t('ord.cancel.sub')}
        footer={
          <>
            <Button onClick={() => setCancelOpen(false)}>{t('common.close')}</Button>
            <Button
              variant="danger"
              loading={action.isPending}
              disabled={!reason.trim()}
              onClick={() => {
                setError(null)
                action.mutate({ path: 'cancel', body: { reason: reason.trim() } })
              }}
            >
              {t('ord.cancel')}
            </Button>
          </>
        }
      >
        <Field label={t('ord.cancel.reason')}>
          <Textarea value={reason} onChange={(e) => setReason(e.target.value)} />
        </Field>
        {error ? (
          <div className="notice notice--error" style={{ marginTop: 12 }}>
            <span>{error}</span>
          </div>
        ) : null}
      </Drawer>

      {editOpen ? (
        <OrderEditDrawer
          order={o}
          onClose={() => setEditOpen(false)}
          onSaved={() => setEditOpen(false)}
        />
      ) : null}

      <ConfirmDialog
        open={deleteOpen}
        title={t('ord.delete.title')}
        body={t('ord.delete.body', {
          name: o.orderNumber,
          lines: `${num(o.items.length)} ${lang === 'ar' ? 'بنود' : 'lines'}`,
        })}
        confirmLabel={t('ord.delete')}
        cancelLabel={t('common.cancel')}
        busy={remove.isPending}
        error={deleteError}
        onConfirm={() => remove.mutate()}
        onClose={() => {
          if (remove.isPending) return
          setDeleteOpen(false)
          setDeleteError(null)
        }}
      />
    </>
  )
}

function Row({
  label,
  value,
  strong,
  tone,
  className,
}: {
  label: string
  value: string
  strong?: boolean
  tone?: 'pos' | 'neg'
  className?: string
}) {
  return (
    <div className={`row ledger__row${className ? ` ${className}` : ''}`}>
      <span className="quiet">{label}</span>
      <span
        className="money"
        style={{
          fontWeight: strong ? 600 : 400,
          color: tone === 'neg' ? 'var(--coral-600)' : tone === 'pos' ? 'var(--teal-600)' : undefined,
        }}
      >
        {value}
      </span>
    </div>
  )
}
