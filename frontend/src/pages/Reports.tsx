import { Fragment, useEffect, useMemo, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { ChevronDown, ChevronUp, Download } from 'lucide-react'
import { api } from '../lib/api'
import { useI18n } from '../lib/i18n'
import { money, num } from '../lib/format'
import type { LowStock, Order, SalesSummary } from '../lib/types'
import { HBars, PairedBars, TrendChart, daysBetween, isoDay } from '../ui/charts'
import { MetricBand } from '../ui/metric-band'
import { dayEndUtc, dayStartUtc, fetchAllPages } from '../lib/paged'
import { saveBlob } from '../lib/xlsx'
import {
  Button,
  Card,
  EmptyState,
  ErrorState,
  PageHeader,
  Pager,
  Pill,
  SkeletonRows,
  Tabs,
  Bdi,
  UnitHead,
  useToast,
} from '../ui/primitives'

type Range = '7' | '30' | '90'

/** One section the export endpoint can produce, as the server names it. */
export type ExportSection = { code: string; titleAr: string; titleEn: string }

// The API's day boundaries are Cairo-local; send local calendar dates.
const iso = (d: Date) =>
  `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`


export default function Reports() {
  const { t, lang } = useI18n()
  const toast = useToast()
  const [range, setRange] = useState<Range>('30')
  const [lowPage, setLowPage] = useState(1)
  const lowPageSize = 10
  const [openBranch, setOpenBranch] = useState<string | null>(null)

  const dates = useMemo(() => {
    const end = new Date()
    const start = new Date()
    start.setDate(start.getDate() - (Number(range) - 1))
    return { from: iso(start), to: iso(end) }
  }, [range])

  const summary = useQuery({
    queryKey: ['reports', 'summary', dates.from, dates.to],
    queryFn: () => api.get<SalesSummary>('/reports/sales-summary', { from: dates.from, to: dates.to }),
  })

  // The same orders the tables are built from, so the charts cannot drift from them.
  const rangeOrders = useQuery({
    queryKey: ['orders', 'range', dates.from, dates.to],
    queryFn: () =>
      fetchAllPages<Order>('/orders', {
        from: dayStartUtc(dates.from),
        to: dayEndUtc(dates.to),
        sortBy: 'createdAt',
        sortDir: 'asc',
      }),
  })

  const low = useQuery({
    queryKey: ['reports', 'low-stock-full'],
    queryFn: () => api.get<LowStock[]>('/reports/low-stock', { limit: 100 }),
  })

  const items = rangeOrders.data?.items ?? []

  const trend = useMemo(() => {
    const byDay = new Map<string, number>()
    for (const d of daysBetween(dates.from, dates.to)) byDay.set(d, 0)
    for (const o of items) {
      if (o.status === 'Cancelled') continue
      const day = isoDay(new Date(o.createdAt))
      if (byDay.has(day)) byDay.set(day, (byDay.get(day) ?? 0) + o.total)
    }
    return [...byDay.entries()].map(([day, value]) => ({ label: day.slice(5), value }))
  }, [items, dates.from, dates.to])

  const topCustomers = useMemo(() => {
    const map = new Map<string, { name: string; total: number }>()
    for (const o of items) {
      if (o.status === 'Cancelled') continue
      const row = map.get(o.customerId) ?? { name: o.customerName, total: 0 }
      row.total += o.total
      map.set(o.customerId, row)
    }
    return [...map.values()].sort((a, b) => b.total - a.total).slice(0, 6)
  }, [items])

  const discount = useMemo(() => {
    let gross = 0
    let off = 0
    for (const o of items) {
      if (o.status === 'Cancelled') continue
      gross += o.subTotal
      off += o.discount
    }
    return { gross, off, net: Math.max(0, gross - off) }
  }, [items])

  const sharePct = discount.gross ? Math.round((discount.off / discount.gross) * 100) : 0

  const invoiced = summary.data?.invoicedAmount ?? 0
  const collected = summary.data?.collectedAmount ?? 0
  const maxBranchCollected = Math.max(1, ...(summary.data?.byBranch.map((b) => b.collectedAmount) ?? [0]))

  // The five sections, in the order they appear, named exactly as their cards
  // are titled so a chip never invents a second name for the same thing.
  const sections = [
    { id: 'rep-movement', title: lang === 'ar' ? 'الحركة اليومية' : 'Daily movement' },
    { id: 'rep-customers', title: lang === 'ar' ? 'أعلى العملاء' : 'Top customers' },
    { id: 'rep-discount', title: lang === 'ar' ? 'الخصم من المبيعات' : 'Discount share' },
    { id: 'rep-branch', title: t('rep.bybranch') },
    { id: 'rep-low', title: t('rep.lowstock') },
  ]

  const pageRef = useRef<HTMLDivElement>(null)
  const headRef = useRef<HTMLDivElement>(null)
  const navRef = useRef<HTMLElement>(null)
  const [active, setActive] = useState(sections[0].id)

  // Both bars are sticky, so the jump target has to clear their combined height:
  // measure it rather than hardcode it, because the head wraps at narrow widths.
  useEffect(() => {
    const page = pageRef.current
    if (!page) return
    const measure = () => {
      const headH = Math.round(headRef.current?.getBoundingClientRect().height ?? 0)
      const navH = Math.round(navRef.current?.getBoundingClientRect().height ?? 0)
      page.style.setProperty('--rep-head-h', `${headH}px`)
      page.style.setProperty('--rep-nav-h', `${navH}px`)
      page.style.setProperty('--rep-anchor', `${headH + navH + 12}px`)
    }
    measure()
    const ro = new ResizeObserver(measure)
    if (headRef.current) ro.observe(headRef.current)
    if (navRef.current) ro.observe(navRef.current)
    return () => ro.disconnect()
  }, [lang])

  // Which section is in view. Two cards can share a grid row and therefore a top
  // edge; the row's first card owns the mark so the highlight does not flip.
  useEffect(() => {
    let queued = false
    const compute = () => {
      const anchor = parseFloat(
        getComputedStyle(pageRef.current ?? document.body).getPropertyValue('--rep-anchor') || '116',
      )
      let current = sections[0].id
      let seenTop: number | null = null
      // A jump lands a few pixels below the measured line (scroll-margin and the
      // browser's own rounding), so the section that just arrived still counts.
      const tolerance = 28
      for (const section of sections) {
        const el = document.getElementById(section.id)
        if (!el) continue
        const top = Math.round(el.getBoundingClientRect().top)
        if (top > anchor + tolerance) continue
        if (seenTop !== null && top === seenTop) continue
        current = section.id
        seenTop = top
      }
      setActive(current)
    }
    const onScroll = () => {
      if (queued) return
      queued = true
      requestAnimationFrame(() => {
        queued = false
        compute()
      })
    }
    compute()
    window.addEventListener('scroll', onScroll, { passive: true })
    window.addEventListener('resize', onScroll)
    return () => {
      window.removeEventListener('scroll', onScroll)
      window.removeEventListener('resize', onScroll)
    }
  }, [lang])

  const jump = (id: string) => {
    const el = document.getElementById(id)
    if (!el) return
    const reduce = window.matchMedia('(prefers-reduced-motion: reduce)').matches
    el.scrollIntoView({ behavior: reduce ? 'auto' : 'smooth', block: 'start' })
    setActive(id)
  }

  /* The server builds the workbook, not the browser: one file with the summary
     sheet first, then the sections it actually sends. Its own section list names
     them, so the button never promises a sheet the file does not hold. */
  const exportSections = useQuery({
    queryKey: ['reports', 'export-sections'],
    queryFn: () => api.get<ExportSection[]>('/reports/export/sections'),
    staleTime: 30 * 60 * 1000,
    retry: false,
  })
  const [exporting, setExporting] = useState<'all' | string | null>(null)

  const exportAll = async () => {
    setExporting('all')
    try {
      const { blob, filename } = await api.download('/reports/export', { from: dates.from, to: dates.to })
      saveBlob(blob, filename)
    } catch (e) {
      toast(e instanceof Error ? e.message : String(e), 'error')
    } finally {
      setExporting(null)
    }
  }

  const exportSection = async (code: string) => {
    setExporting(code)
    try {
      const { blob, filename } = await api.download(`/reports/export/${code}`, {
        from: dates.from,
        to: dates.to,
        format: 'xlsx',
      })
      saveBlob(blob, filename)
    } catch (e) {
      toast(e instanceof Error ? e.message : String(e), 'error')
    } finally {
      setExporting(null)
    }
  }

  return (
    <div className="rep-page" ref={pageRef}>
      <div className="rep-sticky">
        <div ref={headRef}>
          <PageHeader
            title={t('rep.title')}
            sub={t('rep.sub')}
            actions={
              <div className="row gap-2" style={{ alignItems: 'center' }}>
                <Tabs
                  tabs={[
                    { id: '7' as Range, label: t('rep.range.7') },
                    { id: '30' as Range, label: t('rep.range.30') },
                    { id: '90' as Range, label: t('rep.range.90') },
                  ]}
                  value={range}
                  onChange={setRange}
                />
                <div className="rep-export">
                  <Button size="sm" variant="primary" onClick={exportAll} loading={exporting === 'all'}>
                    <Download /> {t('rep.exportAll')}
                  </Button>
                  {exportSections.data?.length ? (
                    <span className="rep-export__holds">
                      {lang === 'ar' ? 'يحتوي الملف: ' : 'Holds: '}
                      {exportSections.data.map((sec) => (lang === 'ar' ? sec.titleAr : sec.titleEn)).join(' · ')}
                    </span>
                  ) : null}
                </div>
              </div>
            }
          />
        </div>
        <nav className="report-nav" aria-label={t('rep.title')} ref={navRef}>
          {sections.map((s) => (
            <a
              key={s.id}
              href={`#${s.id}`}
              aria-current={active === s.id}
              onClick={(e) => {
                e.preventDefault()
                jump(s.id)
              }}
            >
              {s.title}
            </a>
          ))}
        </nav>
      </div>

      {summary.isLoading ? (
        <Card>
          <SkeletonRows rows={4} cols={3} />
        </Card>
      ) : summary.isError ? (
        <Card>
          <ErrorState error={summary.error} onRetry={() => summary.refetch()} />
        </Card>
      ) : (
        <>
          <div style={{ marginBottom: 20 }}>
            <MetricBand
              cells={[
                {
                  label: t('rep.invoiced'),
                  value: invoiced,
                  unit: lang === 'ar' ? 'ج.م' : 'EGP',
                  foot: <span>{t('dash.kpi.invoiced.sub')}</span>,
                },
                {
                  label: t('rep.orders'),
                  value: summary.data?.orderCount ?? 0,
                  foot: <span>{t('dash.period.30')}</span>,
                },
                {
                  label: t('rep.aovInvoiced'),
                  value: Math.round(summary.data?.averageInvoicedOrderValue ?? 0),
                  unit: lang === 'ar' ? 'ج.م' : 'EGP',
                  foot: <span>{t('common.total')}</span>,
                },
                {
                  label: t('rep.lowstock'),
                  value: low.data?.length ?? 0,
                  foot: <span>{t('stock.tab.levels')}</span>,
                },
                {
                  label: t('rep.collected'),
                  value: collected,
                  unit: lang === 'ar' ? 'ج.م' : 'EGP',
                  accent: true,
                  foot: (
                    <span dir="ltr">
                      {dates.from} → {dates.to}
                    </span>
                  ),
                },
              ]}
            />
          </div>

          <Card
            id="rep-movement"
            className="rep-section"
            title={lang === 'ar' ? 'الحركة اليومية' : 'Daily movement'}
            sub={
              <span>
                {lang === 'ar' ? 'الإيراد المحجوز لكل يوم في الفترة' : 'Reserved per day in the period'}
                {rangeOrders.data?.truncated ? (lang === 'ar' ? ' · أول 800 أوردر' : ' · first 800 orders') : null}
              </span>
            }
          >
            {rangeOrders.isLoading ? (
              <SkeletonRows rows={4} cols={1} />
            ) : (
              <TrendChart
                points={trend}
                unit={lang === 'ar' ? 'ج.م' : 'EGP'}
                ariaLabel={lang === 'ar' ? 'الإيراد المحجوز لكل يوم' : 'Reserved amount per day'}
              />
            )}
          </Card>

          <div className="grid-2" style={{ marginTop: 'var(--s4)' }}>
            <Card
              id="rep-customers"
              className="rep-section"
              title={lang === 'ar' ? 'أعلى العملاء' : 'Top customers'}
              sub={
                <span>
                  {lang === 'ar' ? 'حسب قيمة الأوردرات في الفترة' : 'By order value in the period'} ·{' '}
                  <span className="num">{money(invoiced, lang)}</span>
                </span>
              }
            >
              {rangeOrders.isLoading ? (
                <SkeletonRows rows={4} cols={2} />
              ) : topCustomers.length === 0 ? (
                <EmptyState title={t('dash.empty.orders')} body={t('dash.recent.sub')} />
              ) : (
                <HBars
                  rows={topCustomers.map((c) => ({
                    label: c.name,
                    value: c.total,
                    hint: invoiced ? `${Math.round((c.total / invoiced) * 100)}%` : undefined,
                  }))}
                />
              )}
            </Card>

            <Card
              id="rep-discount"
              className="rep-section"
              title={lang === 'ar' ? 'الخصم من المبيعات' : 'Discount share'}
              sub={lang === 'ar' ? 'كم أخذ العميل خصمًا من الإجمالي قبل الخصم' : 'How much was given away before net'}
            >
              {rangeOrders.isLoading ? (
                <SkeletonRows rows={3} cols={1} />
              ) : discount.gross === 0 ? (
                <EmptyState title={t('dash.empty.orders')} body={t('dash.recent.sub')} />
              ) : (
                <div className="stack gap-4">
                  {/* A 1% slice is a hairline as an arc, so the rate is a figure and
                      the split a strip: the small end keeps a 4px floor and stays
                      visible however thin its share is. */}
                  <div className="share">
                    <div className="share__fig">
                      <span className="share__pct num">{sharePct}%</span>
                      <span className="share__cap">{lang === 'ar' ? 'خصم' : 'discount'}</span>
                    </div>
                    <div className="share__col">
                      <div
                        className="share__strip"
                        role="img"
                        aria-label={
                          lang === 'ar'
                            ? `الخصم ${sharePct}٪ من الإجمالي قبل الخصم`
                            : `Discount is ${sharePct}% of gross`
                        }
                      >
                        <span
                          className="share__seg"
                          style={{ width: `calc(${sharePct}% - 1px)`, minWidth: 4, background: 'var(--coral-500)' }}
                        />
                        <span
                          className="share__seg"
                          style={{ width: `calc(${100 - sharePct}% - 1px)`, minWidth: 4, background: 'var(--lime-500)' }}
                        />
                      </div>
                      <div className="share__scale">
                        <span>0</span>
                        <span>100%</span>
                      </div>
                    </div>
                  </div>
                  <div className="row gap-4 muted" style={{ fontSize: 'var(--fs-xs)' }}>
                    <span>
                      {lang === 'ar' ? 'قبل الخصم' : 'Gross'}: <span className="num t-strong">{money(discount.gross, lang)}</span>
                    </span>
                    <span>
                      {lang === 'ar' ? 'الخصم' : 'Discount'}: <span className="num t-strong">{money(discount.off, lang)}</span>
                    </span>
                  </div>
                </div>
              )}
            </Card>
          </div>

          <div style={{ marginTop: 'var(--s4)', display: 'grid', gap: 'var(--s4)' }}>
            <Card
              id="rep-branch"
              className="rep-section"
              title={t('rep.bybranch')}
              sub={<span dir="ltr">{dates.from} → {dates.to}</span>}
              action={
                <Button
                  size="sm"
                  variant="ghost"
                  loading={exporting === 'branch-sales'}
                  onClick={() => exportSection('branch-sales')}
                >
                  <Download /> {t('rep.export')}
                </Button>
              }
              flush
            >
              {summary.data && summary.data.byBranch.length > 0 ? (
                <>
                <div style={{ padding: '4px 16px 16px' }}>
                  <PairedBars
                    rows={summary.data.byBranch.map((b) => ({
                      label: b.branchName,
                      a: b.collectedAmount,
                      b: b.invoicedAmount,
                    }))}
                    labelA={t('rep.collected')}
                    labelB={t('rep.invoiced')}
                  />
                </div>
                <div className="table-wrap">
                  <table className="table table--fit">
                    <thead>
                      <tr>
                        <th className="only-narrow" style={{ width: 34 }} />
                        <th>{t('common.branch')}</th>
                        <th className="t-num">{t('rep.orders')}</th>
                        <th className="t-num">
                          <UnitHead label={t('rep.collected')} />
                        </th>
                        <th className="t-num col-opt">
                          <UnitHead label={t('rep.invoiced')} />
                        </th>
                        <th className="col-opt">{t('rep.share')}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {summary.data.byBranch.map((b) => {
                        const open = openBranch === b.branchId
                        const share = collected ? Math.round((b.collectedAmount / collected) * 100) : 0
                        return (
                          <Fragment key={b.branchId}>
                            <tr
                              className="row--tap-narrow"
                              onClick={() => setOpenBranch(open ? null : b.branchId)}
                            >
                              <td className="only-narrow" style={{ color: 'var(--ink-300)' }}>
                                {open ? <ChevronUp size={14} /> : <ChevronDown size={14} />}
                              </td>
                              <td className="t-strong">{b.branchName}</td>
                              <td className="t-num">{num(b.orderCount)}</td>
                              <td className="t-num">{num(b.collectedAmount)}</td>
                              <td className="t-num muted col-opt">{num(b.invoicedAmount)}</td>
                              <td className="col-opt" style={{ width: 160 }}>
                                <div className="row gap-2">
                                  <div className="bar-row__track" style={{ flex: 1 }}>
                                    <div
                                      className="bar-row__fill bar-row__fill--brass"
                                      style={{ width: `${Math.max(2, (b.collectedAmount / maxBranchCollected) * 100)}%` }}
                                    />
                                  </div>
                                  <span className="num muted" style={{ fontSize: 'var(--fs-2xs)', width: 40 }}>
                                    {share}%
                                  </span>
                                </div>
                              </td>
                            </tr>
                            {open ? (
                              <tr className="only-narrow">
                                <td colSpan={6} style={{ background: 'var(--surface-2)', padding: '12px 14px' }}>
                                  <div className="row gap-3" style={{ flexWrap: 'wrap' }}>
                                    <span className="muted" style={{ fontSize: 'var(--fs-2xs)' }}>
                                      {t('rep.invoiced')}: <span className="t-strong">{money(b.invoicedAmount, lang)}</span>
                                    </span>
                                    <span className="muted" style={{ fontSize: 'var(--fs-2xs)' }}>
                                      {t('rep.share')}: <span className="t-strong">{share}%</span>
                                    </span>
                                    <div className="bar-row__track" style={{ flex: 1, minWidth: 120 }}>
                                      <div
                                        className="bar-row__fill bar-row__fill--brass"
                                        style={{ width: `${Math.max(2, (b.collectedAmount / maxBranchCollected) * 100)}%` }}
                                      />
                                    </div>
                                  </div>
                                </td>
                              </tr>
                            ) : null}
                          </Fragment>
                        )
                      })}
                    </tbody>
                  </table>
                </div>
                </>
              ) : (
                <EmptyState title={t('dash.empty.branch')} body={t('dash.bybranch.sub')} />
              )}
            </Card>

            <Card
              id="rep-low"
              className="rep-section"
              title={t('rep.lowstock')}
              sub={t('dash.lowstock.sub')}
              action={
                <Button
                  size="sm"
                  variant="ghost"
                  loading={exporting === 'low-stock'}
                  onClick={() => exportSection('low-stock')}
                >
                  <Download /> {t('rep.export')}
                </Button>
              }
              flush
            >
              {low.data && low.data.length > 0 ? (
                <>
                  <div className="table-wrap lowstock-wrap">
                    <table className="table table--fit table--wide lowstock-table">
                      {/* The budget follows the longest thing each column holds:
                          a SKU and a warehouse name fit on one line, and the
                          product name gets the room the other two do not need. */}
                      <colgroup>
                        <col style={{ width: '13%' }} />
                        <col style={{ width: '36%' }} />
                        <col style={{ width: '27%' }} />
                        <col style={{ width: '12%' }} />
                        <col style={{ width: '12%' }} />
                      </colgroup>
                      <thead>
                        <tr>
                          <th>{t('cat.sku')}</th>
                          <th>{t('common.product')}</th>
                          <th className="col-opt">{t('common.warehouse')}</th>
                          <th className="t-num">{t('common.quantity')}</th>
                          <th className="t-num">{t('cat.reorder')}</th>
                        </tr>
                      </thead>
                      <tbody>
                        {low.data
                          .slice((lowPage - 1) * lowPageSize, lowPage * lowPageSize)
                          .map((l) => (
                            <tr key={`${l.productId}-${l.warehouseId}`}>
                              <td className="mono t-strong">{l.sku}</td>
                              <td>
                                <Bdi>{l.productName}</Bdi>
                              </td>
                              <td className="muted col-opt">{l.warehouseName}</td>
                              <td className="t-num">
                                <Pill tone="clay">{num(l.quantity)}</Pill>
                              </td>
                              <td className="t-num muted">{num(l.reorderLevel)}</td>
                            </tr>
                          ))}
                      </tbody>
                    </table>
                  </div>
                  <Pager
                    page={lowPage}
                    pageSize={lowPageSize}
                    totalCount={low.data.length}
                    hasNext={lowPage * lowPageSize < low.data.length}
                    hasPrevious={lowPage > 1}
                    onPage={setLowPage}
                  />
                </>
              ) : (
                <EmptyState title={t('dash.empty.lowstock')} body={t('dash.lowstock.sub')} />
              )}
            </Card>
          </div>
        </>
      )}
    </div>
  )
}
