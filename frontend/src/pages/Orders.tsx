import { Fragment, useMemo, useRef, useState, useEffect } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { motion } from 'motion/react'
import { Columns3, Plus, RefreshCw, Trash2 } from 'lucide-react'
import { api, type Paged } from '../lib/api'
import { useAuth } from '../lib/auth'
import { useEnumLabel, useI18n } from '../lib/i18n'
import { dateShort, money, num } from '../lib/format'
import type { ApprovalChainStep, Branch, Customer, Order, Product, Warehouse } from '../lib/types'
import {
  Bdi,
  Button,
  Card,
  Drawer,
  EmptyState,
  ErrorState,
  Field,
  Input,
  Money,
  PageHeader,
  Pager,
  SearchInput,
  Select,
  SkeletonRows,
  StatusPill,
  UnitHead,
  Textarea,
  useToast,
} from '../ui/primitives'

const statuses = ['Draft', 'Confirmed', 'Paid', 'Shipped', 'Completed', 'Cancelled'] as const
type StatusFilter = 'all' | (typeof statuses)[number]
type Line = { productId: string; quantity: string }

const allColumns = ['branch', 'status', 'payment', 'total', 'paid', 'date'] as const
type Column = (typeof allColumns)[number]

export default function Orders() {
  const { t, lang } = useI18n()
  const { can, user } = useAuth()
  const label = useEnumLabel()
  const toast = useToast()
  const qc = useQueryClient()
  const navigate = useNavigate()

  const [status, setStatus] = useState<StatusFilter>('all')
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const [columns, setColumns] = useState<Column[]>([...allColumns])
  const [colOpen, setColOpen] = useState(false)
  const colRef = useRef<HTMLDivElement>(null)
  const [creating, setCreating] = useState(false)
  const [formError, setFormError] = useState<string | null>(null)

  const [form, setForm] = useState({ customerId: '', branchId: '', warehouseId: '', discount: '0', tax: '0', notes: '' })

  /** The caller's own rung on the approval ladder, read from the endpoint the
   *  ceilings screen already uses. No new endpoint; absent or forbidden, the
   *  drawer falls back to a generic sentence. */
  const chain = useQuery({
    queryKey: ['roles', 'approval-chain'],
    queryFn: () => api.get<ApprovalChainStep[]>('/roles/approval-chain'),
    // The session carries the caller's own ceiling; the ladder is only a
    // fallback for a build of the API that does not send it yet.
    enabled: creating && can('roles.read') && !user?.approvalCeiling,
    staleTime: 5 * 60 * 1000,
    retry: false,
  })
  const myRung = useMemo(() => {
    const steps = chain.data ?? []
    const mine = steps.filter((s) => {
      const n = s.roleName ?? s.name ?? ''
      return n !== '' && (user?.roles ?? []).includes(n)
    })
    if (!mine.length) return null
    return mine.reduce((a, b) => (b.approvalLevel > a.approvalLevel ? b : a))
  }, [chain.data, user])
  const [lines, setLines] = useState<Line[]>([{ productId: '', quantity: '1' }])

  useEffect(() => {
    const onClick = (e: MouseEvent) => {
      if (colRef.current && !colRef.current.contains(e.target as Node)) setColOpen(false)
    }
    document.addEventListener('mousedown', onClick)
    return () => document.removeEventListener('mousedown', onClick)
  }, [])

  const orders = useQuery({
    queryKey: ['orders', 'list', page, status],
    // No timer: the hub pushes OrderChanged and the row is patched from that
    // payload. A dropped socket still refreshes on focus, and the refresh
    // button is beside the search box.
    queryFn: () =>
      api.get<Paged<Order>>('/orders', {
        page,
        pageSize: 20,
        status: status === 'all' ? undefined : status,
        sortBy: 'createdAt',
        sortDir: 'desc',
      }),
  })

  const customers = useQuery({
    queryKey: ['customers', 'picker'],
    queryFn: () => api.get<Paged<Customer>>('/customers', { pageSize: 100 }),
    enabled: creating,
  })

  const branches = useQuery({
    queryKey: ['branches', 'picker'],
    queryFn: () => api.get<Paged<Branch>>('/branches', { pageSize: 100 }),
    enabled: creating,
  })

  const warehouses = useQuery({
    queryKey: ['warehouses', 'picker'],
    queryFn: () => api.get<Paged<Warehouse>>('/warehouses', { pageSize: 100 }),
    enabled: creating,
  })

  const products = useQuery({
    queryKey: ['products', 'picker'],
    queryFn: () => api.get<Paged<Product>>('/products', { pageSize: 100, sortBy: 'name' }),
    enabled: creating,
  })

  const branchWarehouses = useMemo(
    () => warehouses.data?.items.filter((w) => !form.branchId || w.branchId === form.branchId) ?? [],
    [warehouses.data, form.branchId],
  )

  const visible = useMemo(() => {
    if (!orders.data) return orders.data
    if (!search.trim()) return orders.data
    const q = search.trim().toLowerCase()
    return {
      ...orders.data,
      items: orders.data.items.filter(
        (o) => o.orderNumber.toLowerCase().includes(q) || o.customerName.toLowerCase().includes(q),
      ),
    }
  }, [orders.data, search])

  const create = useMutation({
    mutationFn: () =>
      api.post<Order>('/orders', {
        customerId: form.customerId,
        branchId: form.branchId,
        warehouseId: form.warehouseId || null,
        items: lines
          .filter((l) => l.productId && Number(l.quantity) > 0)
          .map((l) => ({ productId: l.productId, quantity: Number(l.quantity) })),
        discount: Number(form.discount) || 0,
        tax: Number(form.tax) || 0,
        notes: form.notes.trim() || null,
      }),
    onSuccess: (order) => {
      toast(t('ord.created'))
      setCreating(false)
      qc.invalidateQueries({ queryKey: ['orders'] })
      navigate(`/orders/${order.id}`)
    },
    onError: (e: Error) => setFormError(e.message),
  })

  const openCreate = () => {
    setForm({ customerId: '', branchId: '', warehouseId: '', discount: '0', tax: '0', notes: '' })
    setLines([{ productId: '', quantity: '1' }])
    setFormError(null)
    setCreating(true)
  }

  const unitPrice = (productId: string) => products.data?.items.find((p) => p.id === productId)?.unitPrice ?? 0
  const subtotal = lines.reduce((s, l) => s + unitPrice(l.productId) * (Number(l.quantity) || 0), 0)
  const total = subtotal - (Number(form.discount) || 0) + (Number(form.tax) || 0)

  /** Approval is not a fixed percentage any more: it depends on the signed-in
   *  user's role ceiling, so the drawer states that ceiling when it can read it. */
  const approvalNotice = useMemo(() => {
    const pct = (v: number) => `${num(v, 1)}${lang === 'ar' ? '٪' : '%'}`
    // Prefer the caller's own ceiling from the auth payload; fall back to the
    // rung read off the ladder, then to a sentence with no number in it.
    const own = user?.approvalCeiling ?? null
    const d = own ? own.maxDiscountPercent : (myRung?.maxDiscountPercent ?? null)
    const t = own ? own.maxOrderTotal : (myRung?.maxOrderTotal ?? null)
    const matched = own ?? myRung
    if (matched && d == null && t == null) {
      return lang === 'ar'
        ? 'حسابك بلا سقف على الخصم أو قيمة الأوردر، فالسقف مش بيوقف التأكيد.'
        : 'Your account has no ceiling on discount or order value, so the ceiling will not hold a confirmation.'
    }
    if (matched) {
      const limits =
        d != null && t != null
          ? lang === 'ar'
            ? `خصم حتى ${pct(d)} وقيمة أوردر حتى ${money(t, lang)}`
            : `discount up to ${pct(d)} and order value up to ${money(t, lang)}`
          : d != null
            ? lang === 'ar'
              ? `خصم حتى ${pct(d)}`
              : `discount up to ${pct(d)}`
            : lang === 'ar'
              ? `قيمة أوردر حتى ${money(t as number, lang)}`
              : `order value up to ${money(t as number, lang)}`
      return lang === 'ar'
        ? `سقفك في الموافقة: ${limits}. الأوردر أو الخصم اللي يتجاوز السقف يحتاج موافقة قبل التأكيد.`
        : `Your approval ceiling: ${limits}. An order or discount above it needs approval before the order can be confirmed.`
    }
    return lang === 'ar'
      ? 'الأوردر أو الخصم اللي يتجاوز سقفك في الموافقة يحتاج موافقة قبل التأكيد.'
      : 'An order or discount above your approval ceiling needs approval before the order can be confirmed.'
  }, [myRung, user, lang])
  const show = (c: Column) => columns.includes(c)

  return (
    <>
      <PageHeader
        title={t('ord.title')}
        sub={t('ord.sub')}
        actions={
          can('orders.write') ? (
            <Button variant="primary" onClick={openCreate}>
              <Plus /> {t('ord.new')}
            </Button>
          ) : null
        }
      />

      <Card flush>
        <div className="tablecard__toolbar">
          <div className="row gap-2" style={{ flexWrap: 'wrap' }}>
            {/* The chips filter; the count line is the one place a number is
                shown, so no chip carries a count that could disagree with it. */}
            <button className={`chip${status === 'all' ? ' chip--active' : ''}`} onClick={() => { setStatus('all'); setPage(1) }}>
              {t('common.all')}
            </button>
            {statuses.map((s) => (
              <button
                key={s}
                className={`chip${status === s ? ' chip--active' : ''}`}
                onClick={() => {
                  setStatus(s)
                  setPage(1)
                }}
              >
                {label(s)}
              </button>
            ))}
          </div>

          <div className="row gap-2" style={{ marginInlineStart: 'auto' }}>
            <SearchInput value={search} onChange={setSearch} placeholder={t('ord.search')} />
            <button className="iconbtn" onClick={() => orders.refetch()} title="refresh">
              <RefreshCw className={orders.isFetching ? 'spin-anim' : undefined} />
            </button>
            <div className="colmenu colmenu--desktop" ref={colRef}>
              <button className="btn btn--sm" onClick={() => setColOpen((v) => !v)}>
                <Columns3 /> {lang === 'ar' ? 'الأعمدة' : 'Columns'}
              </button>
              {colOpen ? (
                <div className="colmenu__panel">
                  {allColumns.map((c) => (
                    <button
                      key={c}
                      className="colmenu__row"
                      onClick={() =>
                        setColumns((prev) => (prev.includes(c) ? prev.filter((x) => x !== c) : [...prev, c]))
                      }
                    >
                      <input type="checkbox" checked={columns.includes(c)} readOnly />
                      {c === 'branch'
                        ? t('common.branch')
                        : c === 'status'
                          ? t('ord.status')
                          : c === 'payment'
                            ? t('ord.payment')
                            : c === 'total'
                              ? t('ord.total')
                              : c === 'paid'
                                ? t('ord.paid')
                                : t('common.date')}
                    </button>
                  ))}
                </div>
              ) : null}
            </div>
          </div>
        </div>

        {orders.isLoading ? (
          <SkeletonRows rows={8} cols={6} />
        ) : orders.isError ? (
          <ErrorState error={orders.error} onRetry={() => orders.refetch()} />
        ) : visible && visible.items.length > 0 ? (
          <>
            <div className="table-wrap">
              <table className="table table--clickable table--fit">
                <thead>
                  <tr>
                    <th>{t('ord.number')}</th>
                    <th>{t('ord.customer')}</th>
                    {show('branch') ? <th className="col-opt">{t('common.branch')}</th> : null}
                    {show('status') ? <th className="col-opt">{t('ord.status')}</th> : null}
                    {show('payment') ? <th className="col-cost">{t('ord.payment')}</th> : null}
                    {show('total') ? (
                      <th className="t-num">
                        <UnitHead label={t('ord.total')} />
                      </th>
                    ) : null}
                    {show('paid') ? (
                      <th className="t-num col-opt">
                        <UnitHead label={t('ord.paid')} />
                      </th>
                    ) : null}
                    {show('date') ? <th className="t-num col-date">{t('common.date')}</th> : null}
                  </tr>
                </thead>
                <tbody>
                  {visible.items.map((o, i) => (
                    <Fragment key={o.id}>
                    <motion.tr
                      initial={{ opacity: 0 }}
                      animate={{ opacity: 1 }}
                      transition={{ delay: Math.min(i * 0.02, 0.2), duration: 0.25 }}
                      onClick={() => navigate(`/orders/${o.id}`)}
                    >
                      <td className="ord-num">
                        <Link to={`/orders/${o.id}`} className="mono t-strong">
                          {o.orderNumber}
                        </Link>
                      </td>
                      <td>
                        <Bdi>{o.customerName}</Bdi>
                      </td>
                      {show('branch') ? <td className="muted col-opt">{o.branchName}</td> : null}
                      {show('status') ? (
                        <td className="col-opt">
                          <StatusPill value={o.status} kind="order" />
                        </td>
                      ) : null}
                      {show('payment') ? (
                        <td className="col-cost">
                          <StatusPill value={o.paymentStatus} kind="payment" />
                        </td>
                      ) : null}
                      {show('total') ? (
                        <td className="t-num">
                          <Money value={o.total} bare />
                        </td>
                      ) : null}
                      {show('paid') ? (
                        <td className="t-num muted col-opt">
                          <Money value={o.paidAmount} bare />
                        </td>
                      ) : null}
                      {show('date') ? (
                        <td className="t-num muted col-date">{dateShort(o.createdAt, lang)}</td>
                      ) : null}
                    </motion.tr>
                    {/* A phone has no room for the status, payment and date
                        columns; they fold into one line under the order rather
                        than disappearing, so a row still says where it stands.
                        Above 720 this row is display:none. */}
                    <tr className="ord-metarow" onClick={() => navigate(`/orders/${o.id}`)}>
                      <td colSpan={3}>
                        <span className="ord-meta">
                          <StatusPill value={o.status} kind="order" />
                          <span className="ord-meta__item">
                            {/* no column header on a phone, so the payment says what it is */}
                            <StatusPill value={o.paymentStatus} kind="payment" withLabel />
                          </span>
                          <span className="ord-meta__item">{dateShort(o.createdAt, lang)}</span>
                        </span>
                      </td>
                    </tr>
                    </Fragment>
                  ))}
                </tbody>
              </table>
            </div>
            <Pager
              page={visible.page}
              pageSize={visible.pageSize}
              totalCount={visible.totalCount}
              hasNext={visible.hasNext}
              hasPrevious={visible.hasPrevious}
              onPage={setPage}
              range={
                search.trim()
                  ? { from: visible.items.length ? 1 : 0, to: visible.items.length, total: visible.items.length }
                  : undefined
              }
            />
          </>
        ) : (
          <EmptyState title={t('ord.empty')} body={t('common.empty.body')} />
        )}
      </Card>

      <Drawer
        open={creating}
        onClose={() => setCreating(false)}
        title={t('ord.new')}
        sub={t('ord.new.sub')}
        width={660}
        footer={
          <>
            <Button onClick={() => setCreating(false)}>{t('common.cancel')}</Button>
            <Button
              variant="primary"
              loading={create.isPending}
              disabled={!form.customerId || !form.branchId || lines.every((l) => !l.productId)}
              onClick={() => {
                setFormError(null)
                create.mutate()
              }}
            >
              {t('common.create')}
            </Button>
          </>
        }
      >
        <div className="form-grid">
          <Field label={t('ord.customer')} full>
            <Select value={form.customerId} onChange={(e) => setForm({ ...form, customerId: e.target.value })}>
              <option value="">—</option>
              {customers.data?.items.map((c) => (
                <option key={c.id} value={c.id}>
                  {c.name}
                </option>
              ))}
            </Select>
          </Field>
          <Field label={t('common.branch')}>
            <Select value={form.branchId} onChange={(e) => setForm({ ...form, branchId: e.target.value, warehouseId: '' })}>
              <option value="">—</option>
              {branches.data?.items.map((b) => (
                <option key={b.id} value={b.id}>
                  {b.name}
                </option>
              ))}
            </Select>
          </Field>
          <Field label={t('common.warehouse')}>
            <Select value={form.warehouseId} onChange={(e) => setForm({ ...form, warehouseId: e.target.value })}>
              <option value="">—</option>
              {branchWarehouses.map((w) => (
                <option key={w.id} value={w.id}>
                  {w.name}
                </option>
              ))}
            </Select>
          </Field>
        </div>

        <div style={{ marginTop: 20 }}>
          <div className="row" style={{ justifyContent: 'space-between', marginBottom: 8 }}>
            <span className="eyebrow">{t('ord.items')}</span>
            <Button size="sm" variant="ghost" onClick={() => setLines([...lines, { productId: '', quantity: '1' }])}>
              <Plus /> {t('ord.addLine')}
            </Button>
          </div>

          <div className="linegrid">
            <div className="linegrid__head">
              <span>{t('common.product')}</span>
              <span>{t('common.quantity')}</span>
              <span className="t-num">
                <UnitHead label={t('ord.lineTotal')} />
              </span>
              <span />
            </div>
            {lines.map((line, i) => (
              <div className="linegrid__row" key={i}>
                <Select
                  value={line.productId}
                  onChange={(e) => {
                    const next = [...lines]
                    next[i] = { ...line, productId: e.target.value }
                    setLines(next)
                  }}
                >
                  <option value="">—</option>
                  {products.data?.items.map((p) => (
                    <option key={p.id} value={p.id}>
                      {p.sku} · {p.name} · {money(p.unitPrice, lang)}
                    </option>
                  ))}
                </Select>
                <Input
                  type="number"
                  min={1}
                  dir="ltr"
                  value={line.quantity}
                  onChange={(e) => {
                    const next = [...lines]
                    next[i] = { ...line, quantity: e.target.value }
                    setLines(next)
                  }}
                />
                <span className="linegrid__amount num">
                  {num(unitPrice(line.productId) * (Number(line.quantity) || 0))}
                </span>
                <button
                  className="btn btn--ghost btn--sm btn--icon linegrid__bin"
                  onClick={() => setLines(lines.filter((_, idx) => idx !== i))}
                  disabled={lines.length === 1}
                  aria-label={t('common.delete')}
                >
                  <Trash2 />
                </button>
              </div>
            ))}
            <div className="linegrid__totals">
              <span className="linegrid__pair">
                <span className="quiet">{t('ord.subtotal')}</span>
                <span className="num">{num(subtotal)}</span>
              </span>
              <span className="linegrid__pair">
                <span className="quiet">{t('ord.total')}</span>
                <span className="num t-strong">{num(total)}</span>
              </span>
            </div>
          </div>
        </div>

        <div className="form-grid" style={{ marginTop: 20 }}>
          <Field label={t('ord.discount')}>
            <Input type="number" dir="ltr" value={form.discount} onChange={(e) => setForm({ ...form, discount: e.target.value })} />
          </Field>
          <Field label={t('ord.tax')}>
            <Input type="number" dir="ltr" value={form.tax} onChange={(e) => setForm({ ...form, tax: e.target.value })} />
          </Field>
          <Field label={t('ord.notes')} full>
            <Textarea value={form.notes} onChange={(e) => setForm({ ...form, notes: e.target.value })} />
          </Field>
        </div>

        <div className="notice" style={{ marginTop: 12 }}>
          <span>{approvalNotice}</span>
        </div>

        {formError ? (
          <div className="notice notice--error" style={{ marginTop: 12 }}>
            <span>{formError}</span>
          </div>
        ) : null}
      </Drawer>
    </>
  )
}
