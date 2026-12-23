import { useMemo } from 'react'
import { Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { motion } from 'motion/react'
import {
  ArrowDownRight,
  ArrowUpRight,
  Boxes,
  Minus,
  Package,
  ReceiptText,
  ShieldCheck,
  TrendingUp,
  Wallet,
} from 'lucide-react'
import { api, type Paged } from '../lib/api'
import { useAuth } from '../lib/auth'
import { hasEnumLabel, useEnumLabel, useI18n } from '../lib/i18n'
import { dateShort, money, num, relative, weekdayLong } from '../lib/format'
import type { Approval, AuditLog, LowStock, Order, Product, SalesSummary, Warehouse } from '../lib/types'
import { Donut, PairedBars, TrendChart, daysBetween, isoDay, type SliceTone } from '../ui/charts'
import { dayEndUtc, dayStartUtc, fetchAllPages } from '../lib/paged'
import { Bdi, Card, EmptyState, ErrorState, Money, Pill, SkeletonRows, StatusPill } from '../ui/primitives'
import { MetricBand } from '../ui/metric-band'

// The API's day boundaries are Cairo-local, so the range is sent as local
// calendar dates. toISOString would shift the end date back a day for any
// evening request.
const iso = (d: Date) =>
  `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`

const rise = {
  hidden: { opacity: 0, y: 12 },
  show: (i: number) => ({
    opacity: 1,
    y: 0,
    transition: { delay: 0.04 * i, duration: 0.4, ease: [0.16, 1, 0.3, 1] as const },
  }),
}

/* counts up on its own, straight into the DOM: no re-render per frame */

function Delta({ value }: { value: number | null }) {
  if (value == null || !Number.isFinite(value)) {
    return (
      <span className="delta delta--flat">
        <Minus />
      </span>
    )
  }
  if (Math.abs(value) < 0.5) {
    return (
      <span className="delta delta--flat">
        <Minus /> 0%
      </span>
    )
  }
  const up = value > 0
  return (
    <span className={`delta ${up ? 'delta--up' : 'delta--down'}`}>
      {up ? <ArrowUpRight /> : <ArrowDownRight />}
      {num(Math.abs(value))}%
    </span>
  )
}

export default function Dashboard() {
  const { t, lang } = useI18n()
  const { user, can } = useAuth()
  const label = useEnumLabel()
  // The activity feed reads the audit trail, whose verbs and entities are the
  // API's own tokens: anything the dictionary does not know reads in Arabic
  // rather than dropping an English word into the feed.
  const safeLabel = (value: string) =>
    hasEnumLabel(value) || lang === 'en' ? label(value) : 'إجراء آخر'

  const today = useMemo(() => new Date(), [])
  const range = useMemo(() => {
    const end = new Date(today)
    const start = new Date(today)
    start.setDate(start.getDate() - 29)
    const prevEnd = new Date(start)
    prevEnd.setDate(prevEnd.getDate() - 1)
    const prevStart = new Date(prevEnd)
    prevStart.setDate(prevStart.getDate() - 29)
    return { from: iso(start), to: iso(end), prevFrom: iso(prevStart), prevTo: iso(prevEnd) }
  }, [today])

  const summary = useQuery({
    queryKey: ['reports', 'sales', range.from, range.to],
    queryFn: () => api.get<SalesSummary>('/reports/sales-summary', { from: range.from, to: range.to }),
    enabled: can('reports.read'),
  })

  const previous = useQuery({
    queryKey: ['reports', 'sales', range.prevFrom, range.prevTo],
    queryFn: () => api.get<SalesSummary>('/reports/sales-summary', { from: range.prevFrom, to: range.prevTo }),
    enabled: can('reports.read'),
  })

  const products = useQuery({
    queryKey: ['products', 'all-for-value'],
    queryFn: () => api.get<Paged<Product>>('/products', { pageSize: 100 }),
    enabled: can('products.read'),
  })

  const warehouses = useQuery({
    queryKey: ['warehouses', 'count'],
    queryFn: () => api.get<Paged<Warehouse>>('/warehouses', { pageSize: 100 }),
    enabled: can('warehouses.read'),
  })

  const lowStock = useQuery({
    queryKey: ['reports', 'low-stock'],
    queryFn: () => api.get<LowStock[]>('/reports/low-stock', { limit: 5 }),
    enabled: can('reports.read'),
  })

  const orders = useQuery({
    queryKey: ['orders', 'recent'],
    queryFn: () => api.get<Paged<Order>>('/orders', { pageSize: 100, sortBy: 'createdAt', sortDir: 'desc' }),
    enabled: can('orders.read'),
  })

  const approvals = useQuery({
    queryKey: ['approvals', 'pending', 'dash'],
    queryFn: () => api.get<Paged<Approval>>('/approvals', { status: 'Pending', pageSize: 4 }),
    enabled: can('approvals.read'),
  })

  const audit = useQuery({
    queryKey: ['audit', 'recent'],
    queryFn: () => api.get<Paged<AuditLog>>('/audit-logs', { pageSize: 6 }),
    enabled: can('audit.read'),
  })

  // Every order created in the same period the summary covers: the line, the
  // status breakdown and the top-product bars all read from this one query, so
  // they cannot disagree with each other or with the table.
  const rangeOrders = useQuery({
    queryKey: ['orders', 'range', range.from, range.to],
    queryFn: () =>
      fetchAllPages<Order>('/orders', {
        from: dayStartUtc(range.from),
        to: dayEndUtc(range.to),
        sortBy: 'createdAt',
        sortDir: 'asc',
      }),
    enabled: can('orders.read'),
  })

  const stockValue = useMemo(
    () => (products.data ? products.data.items.reduce((s, p) => s + p.costPrice * p.totalStock, 0) : 0),
    [products.data],
  )

  const invoiced = summary.data?.invoicedAmount ?? 0
  const prevInvoiced = previous.data?.invoicedAmount ?? 0
  const invoicedDelta = prevInvoiced > 0 ? ((invoiced - prevInvoiced) / prevInvoiced) * 100 : null

  const collected = summary.data?.collectedAmount ?? 0
  const prevCollected = previous.data?.collectedAmount ?? 0
  const collectedDelta = prevCollected > 0 ? ((collected - prevCollected) / prevCollected) * 100 : null

  const orderCount = summary.data?.orderCount ?? 0
  const prevOrders = previous.data?.orderCount ?? 0
  const orderDelta = prevOrders > 0 ? ((orderCount - prevOrders) / prevOrders) * 100 : null

  const aov = summary.data?.averageInvoicedOrderValue ?? 0
  const prevAov = previous.data?.averageInvoicedOrderValue ?? 0
  const aovDelta = prevAov > 0 ? ((aov - prevAov) / prevAov) * 100 : null

  const topProducts = useMemo(() => {
    const map = new Map<string, { name: string; sku: string; revenue: number; units: number }>()
    for (const o of orders.data?.items ?? []) {
      if (o.status === 'Cancelled') continue
      for (const item of o.items) {
        const row = map.get(item.productId) ?? { name: item.productName, sku: item.sku, revenue: 0, units: 0 }
        row.revenue += item.lineTotal
        row.units += item.quantity
        map.set(item.productId, row)
      }
    }
    return [...map.values()].sort((a, b) => b.revenue - a.revenue).slice(0, 5)
  }, [orders.data])
  const topMax = Math.max(1, ...topProducts.map((p) => p.revenue))
  const topTotal = topProducts.reduce((s, p) => s + p.revenue, 0)

  const rangeItems = rangeOrders.data?.items ?? []

  const trend = useMemo(() => {
    const byDay = new Map<string, number>()
    for (const d of daysBetween(range.from, range.to)) byDay.set(d, 0)
    for (const o of rangeItems) {
      if (o.status === 'Cancelled') continue
      const day = isoDay(new Date(o.createdAt))
      if (byDay.has(day)) byDay.set(day, (byDay.get(day) ?? 0) + o.total)
    }
    return [...byDay.entries()].map(([day, value]) => ({ label: day.slice(5), value }))
  }, [rangeItems, range.from, range.to])

  const statusSlices = useMemo(() => {
    const order: { key: string; tone: SliceTone }[] = [
      { key: 'Draft', tone: 'draft' },
      { key: 'Confirmed', tone: 'confirmed' },
      { key: 'Paid', tone: 'paid' },
      { key: 'Shipped', tone: 'shipped' },
      { key: 'Completed', tone: 'completed' },
      { key: 'Cancelled', tone: 'cancelled' },
    ]
    return order
      .map(({ key, tone }) => ({
        label: label(key),
        value: rangeItems.filter((o) => o.status === key).length,
        tone,
      }))
      .filter((s) => s.value > 0)
  }, [rangeItems, t])

  const hour = today.getHours()
  const greeting = hour < 12 ? t('dash.greet.morning') : hour < 17 ? t('dash.greet.afternoon') : t('dash.greet.evening')
  const pendingCount = approvals.data?.totalCount ?? 0

  return (
    <>
      <div className="greet">
        <div>
          <h1 className="greet__title">
            {greeting}
            {lang === 'ar' ? '، ' : ', '}
            {user?.fullName}
          </h1>
          <div className="greet__sub">
            <span>{weekdayLong(today, lang)}</span>
            <span className="greet__dot" />
            <span>{t('dash.sub')}</span>
          </div>
        </div>
        {/* The pill is a door to /approvals: offered only to an account that can
            open that screen, otherwise it is a one-tap 403. */}
        {can('approvals.read') ? (
          <div className="row gap-2">
            <Link to="/approvals" style={{ textDecoration: 'none' }}>
              <Pill tone={pendingCount > 0 ? 'brass' : 'neutral'}>
                {t('dash.kpi.pending')} · {num(pendingCount)}
              </Pill>
            </Link>
          </div>
        ) : null}
      </div>

      {/* The approvals ladder is the product's differentiator, so it leads the page. */}
      <motion.div variants={rise} initial="hidden" animate="show" custom={1}>
        {can('approvals.read') ? <Card
          title={t('dash.approvals')}
          sub={t('dash.approvals.sub')}
          action={
            <Link to="/approvals" className="linkish" style={{ fontSize: 'var(--fs-xs)' }}>
              {t('dash.viewall')}
            </Link>
          }
          flush
        >
          {approvals.isLoading ? (
            <SkeletonRows rows={3} cols={2} />
          ) : approvals.data && approvals.data.items.length > 0 ? (
            <div>
              {approvals.data.items.map((a) => (
                <div className="feed__item" key={a.id}>
                  <span className="feed__icon">
                    <ShieldCheck />
                  </span>
                  <div className="feed__body">
                    <div className="feed__title">{label(a.action)}</div>
                    <div className="feed__meta">
                      <span>{a.requestedByName}</span>
                      <span className="greet__dot" />
                      <span>{relative(a.createdAt, lang)}</span>
                    </div>
                  </div>
                </div>
              ))}
            </div>
          ) : (
            <EmptyState title={t('dash.empty.approvals')} body={t('dash.approvals.sub')} />
          )}
        </Card> : null}
      </motion.div>

      <MetricBand
        cells={[
          {
            label: t('dash.kpi.invoiced'),
            value: invoiced,
            unit: lang === 'ar' ? 'ج.م' : 'EGP',
            icon: <ReceiptText size={14} />,
            /* The reserved revenue is the headline figure: it is never a zero
               standing in for something that has not happened yet. */
            accent: true,
            foot: (
              <>
                <Delta value={invoicedDelta} />
                <span>{t('dash.kpi.vs')}</span>
              </>
            ),
          },
          {
            label: t('dash.kpi.orders'),
            value: orderCount,
            icon: <ReceiptText size={14} />,
            foot: (
              <>
                <Delta value={orderDelta} />
                <span>{t('dash.kpi.vs')}</span>
              </>
            ),
          },
          {
            label: t('dash.kpi.aov'),
            value: aov,
            unit: lang === 'ar' ? 'ج.م' : 'EGP',
            icon: <Wallet size={14} />,
            foot: (
              <>
                <Delta value={aovDelta} />
                <span>{t('dash.kpi.vs')}</span>
              </>
            ),
          },
          {
            label: t('dash.kpi.stockvalue'),
            value: stockValue,
            unit: lang === 'ar' ? 'ج.م' : 'EGP',
            icon: <Boxes size={14} />,
            foot: (
              <span>
                {t('dash.kpi.skus', {
                  n: num(products.data?.totalCount ?? 0),
                  w: num(warehouses.data?.totalCount ?? 0),
                })}
              </span>
            ),
          },
          {
            label: t('dash.kpi.collected'),
            value: collected,
            unit: lang === 'ar' ? 'ج.م' : 'EGP',
            icon: <TrendingUp size={14} />,
            foot: (
              <>
                <Delta value={collectedDelta} />
                <span>{t('dash.kpi.vs')}</span>
              </>
            ),
          },
        ]}
      />

      <div className="grid-2">
        <motion.div variants={rise} initial="hidden" animate="show" custom={4}>
          <Card
            title={lang === 'ar' ? 'الإيراد المحجوز يوميًا' : 'Reserved per day'}
            sub={
              <span>
                {lang === 'ar' ? 'آخر 30 يومًا، من الأوردرات نفسها' : 'Last 30 days, from the orders themselves'}
                {rangeOrders.data?.truncated ? (lang === 'ar' ? ' · أول 800 أوردر' : ' · first 800 orders') : null}
              </span>
            }
          >
            {rangeOrders.isLoading ? (
              <SkeletonRows rows={4} cols={1} />
            ) : trend.length === 0 ? (
              <EmptyState title={t('dash.empty.orders')} body={t('dash.recent.sub')} />
            ) : (
              <TrendChart
                points={trend}
                unit={lang === 'ar' ? 'ج.م' : 'EGP'}
                ariaLabel={lang === 'ar' ? 'الإيراد المحجوز لكل يوم' : 'Reserved amount per day'}
              />
            )}
          </Card>
        </motion.div>

        <motion.div variants={rise} initial="hidden" animate="show" custom={5}>
          <Card
            title={lang === 'ar' ? 'حالة أوردرات الفترة' : 'Orders by status'}
            sub={lang === 'ar' ? 'عدد الأوردرات في كل مرحلة' : 'How many sit in each stage'}
          >
            {rangeOrders.isLoading ? (
              <SkeletonRows rows={4} cols={1} />
            ) : statusSlices.length === 0 ? (
              <EmptyState title={t('dash.empty.orders')} body={t('dash.recent.sub')} />
            ) : (
              <Donut
                slices={statusSlices}
                centerLabel={lang === 'ar' ? 'أوردر' : 'orders'}
                centerValue={String(rangeItems.length)}
              />
            )}
          </Card>
        </motion.div>
      </div>

      <div style={{ marginTop: 'var(--s4)' }}>
        <motion.div variants={rise} initial="hidden" animate="show" custom={6}>
          <Card
            title={lang === 'ar' ? 'أعلى الأصناف إيرادًا' : 'Top products by revenue'}
            sub={
              <span>
                {lang === 'ar' ? 'من الأوردرات المسجّلة' : 'Across recorded orders'} ·{' '}
                <span className="num">{money(topTotal, lang)}</span>
              </span>
            }
            action={
              <span className="num muted" style={{ fontSize: 'var(--fs-xs)' }}>
                {num(orders.data?.totalCount ?? 0)} {lang === 'ar' ? 'أوردر' : 'orders'}
              </span>
            }
          >
            {orders.isLoading ? (
              <SkeletonRows rows={4} cols={3} />
            ) : orders.isError ? (
              <ErrorState error={orders.error} onRetry={() => orders.refetch()} />
            ) : topProducts.length === 0 ? (
              <EmptyState title={t('dash.empty.orders')} body={t('dash.recent.sub')} />
            ) : (
              <div className="bars">
                {topProducts.map((row, i) => (
                  <motion.div
                    className="bar-row"
                    key={row.sku}
                    initial={{ opacity: 0, x: 8 }}
                    animate={{ opacity: 1, x: 0 }}
                    transition={{ delay: 0.06 * i, duration: 0.4, ease: [0.16, 1, 0.3, 1] }}
                  >
                    <span className="bar-row__label">
                      <Bdi>{row.name}</Bdi>
                    </span>
                    <div className="bar-row__track">
                      <motion.div
                        className="bar-row__fill bar-row__fill--brass"
                        initial={{ scaleX: 0 }}
                        animate={{ scaleX: 1 }}
                        transition={{ delay: 0.1 + 0.06 * i, duration: 0.7, ease: [0.16, 1, 0.3, 1] }}
                        style={{ width: `${Math.max(4, (row.revenue / topMax) * 100)}%`, transformOrigin: 'inline-start' }}
                      />
                    </div>
                    <span className="bar-row__value">{money(row.revenue, lang)}</span>
                  </motion.div>
                ))}
              </div>
            )}
          </Card>
        </motion.div>

      </div>

      <div className="grid-2">
        <motion.div variants={rise} initial="hidden" animate="show" custom={6}>
          <Card
            title={t('dash.recent')}
            sub={t('dash.recent.sub')}
            action={
              can('orders.read') ? (
                <Link to="/orders" className="linkish" style={{ fontSize: 'var(--fs-xs)' }}>
                  {t('dash.viewall')}
                </Link>
              ) : null
            }
            flush
          >
            {orders.isLoading ? (
              <SkeletonRows rows={4} cols={4} />
            ) : orders.data && orders.data.items.length > 0 ? (
              <div className="table-wrap">
                <table className="table table--clickable table--fit">
                  <thead>
                    <tr>
                      <th>{t('nav.orders')}</th>
                      <th>{t('nav.customers')}</th>
                      <th className="col-opt">{t('common.status')}</th>
                      <th className="t-num">{t('common.total')}</th>
                      <th className="t-num col-date">{t('common.date')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {orders.data.items.slice(0, 5).map((o) => (
                      <tr key={o.id}>
                        <td>
                          <Link to={`/orders/${o.id}`} className="mono t-strong">
                            {o.orderNumber}
                          </Link>
                        </td>
                        <td>
                          <Bdi>{o.customerName}</Bdi>
                        </td>
                        <td className="col-opt">
                          <StatusPill value={o.status} kind="order" />
                        </td>
                        <td className="t-num">
                          <Money value={o.total} />
                        </td>
                        <td className="t-num muted col-date">{dateShort(o.createdAt, lang)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ) : (
              <EmptyState title={t('dash.empty.orders')} body={t('dash.recent.sub')} />
            )}
          </Card>
        </motion.div>

        <motion.div variants={rise} initial="hidden" animate="show" custom={7}>
          <Card title={t('dash.lowstock')} sub={t('dash.lowstock.sub')} flush>
            {lowStock.isLoading ? (
              <SkeletonRows rows={4} cols={3} />
            ) : lowStock.data && lowStock.data.length > 0 ? (
              <div className="table-wrap">
                <table className="table table--fit">
                  <thead>
                    <tr>
                      <th>{t('common.product')}</th>
                      <th className="col-opt">{t('common.warehouse')}</th>
                      <th className="t-num">{t('common.quantity')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {lowStock.data.map((row) => (
                      <tr key={`${row.productId}-${row.warehouseId}`}>
                        <td>
                          <div className="t-strong lowstock-mini__name">
                            <Bdi>{row.productName}</Bdi>
                          </div>
                          <div className="mono muted" style={{ fontSize: 'var(--fs-2xs)' }}>
                            {row.sku}
                          </div>
                        </td>
                        <td className="muted col-opt">{row.warehouseName}</td>
                        <td className="t-num">
                          <span style={{ color: 'var(--coral-600)', fontWeight: 500 }}>{num(row.quantity)}</span>
                          <span className="muted">
                            {' '}
                            {lang === 'ar' ? 'من' : 'of'} {num(row.reorderLevel)}
                          </span>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ) : (
              <EmptyState title={t('dash.empty.lowstock')} body={t('dash.lowstock.sub')} />
            )}
          </Card>
        </motion.div>
      </div>

      <div className="grid-2 grid-2--even">
        <motion.div variants={rise} initial="hidden" animate="show" custom={8}>
          <Card title={t('dash.activity')} sub={t('dash.recent.sub')} flush>
            {audit.isLoading ? (
              <SkeletonRows rows={5} cols={3} />
            ) : audit.data && audit.data.items.length > 0 ? (
              <div>
                {audit.data.items.map((row) => (
                  <div className="feed__item" key={row.id}>
                    <span className="feed__icon">
                      <Package />
                    </span>
                    <div className="feed__body">
                      <div className="feed__title">
                        <span style={{ fontWeight: 500 }}>{safeLabel(row.action)}</span> ·{' '}
                        {hasEnumLabel(row.entityName) || lang === 'en' ? label(row.entityName) : 'كيان آخر'}
                      </div>
                      <div className="feed__meta">
                        <span className="mono">{row.entityId ? row.entityId.slice(0, 8) : '—'}</span>
                        <span className="greet__dot" />
                        <span>{relative(row.timestamp, lang)}</span>
                      </div>
                    </div>
                  </div>
                ))}
              </div>
            ) : (
              <EmptyState />
            )}
          </Card>
        </motion.div>

        <motion.div variants={rise} initial="hidden" animate="show" custom={9}>
          <Card title={t('dash.bybranch')} sub={t('dash.bybranch.sub')}>
            {summary.isLoading ? (
              <SkeletonRows rows={3} cols={2} />
            ) : summary.data && summary.data.byBranch.length > 0 ? (
              <PairedBars
                rows={summary.data.byBranch.map((b) => ({
                  label: b.branchName,
                  a: b.collectedAmount,
                  b: b.invoicedAmount,
                }))}
                labelA={t('rep.collected')}
                labelB={t('rep.invoiced')}
              />
            ) : (
              <EmptyState title={t('dash.empty.branch')} body={t('dash.bybranch.sub')} />
            )}
          </Card>
        </motion.div>
      </div>
    </>
  )
}
