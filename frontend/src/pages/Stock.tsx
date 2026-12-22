import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowLeftRight, Plus } from 'lucide-react'
import { api, type Paged } from '../lib/api'
import { useAuth } from '../lib/auth'
import { useEnumLabel, useI18n } from '../lib/i18n'
import { dateTime, num, signed } from '../lib/format'
import type { Approval, Product, StockLevel, StockMovement, Warehouse } from '../lib/types'
import { HBars, PairedBars, isoDay } from '../ui/charts'
import { dayEndUtc, dayStartUtc, fetchAllPages } from '../lib/paged'
import {
  Button,
  Card,
  Drawer,
  EmptyState,
  ErrorState,
  Field,
  Input,
  Meter,
  PageHeader,
  Pager,
  Pill,
  SearchInput,
  Select,
  SkeletonRows,
  Tabs,
  Textarea,
  useToast,
  Bdi,
} from '../ui/primitives'
import { movementTone } from '../lib/format'

type Tab = 'levels' | 'movements'

const movementTypes = [
  { value: 0, key: 'Receipt' },
  { value: 1, key: 'Issue' },
  { value: 3, key: 'Adjustment' },
  { value: 4, key: 'Return' },
]

export default function Stock() {
  const { t, lang } = useI18n()
  const { can } = useAuth()
  const label = useEnumLabel()
  const toast = useToast()
  const qc = useQueryClient()

  const [tab, setTab] = useState<Tab>('levels')
  const [warehouseId, setWarehouseId] = useState('')
  const [lowOnly, setLowOnly] = useState(false)
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)

  const [adjustOpen, setAdjustOpen] = useState(false)
  const [transferOpen, setTransferOpen] = useState(false)
  const [formError, setFormError] = useState<string | null>(null)
  const [queued, setQueued] = useState<Approval | null>(null)
  const [detail, setDetail] = useState<StockLevel | null>(null)

  const [adjustForm, setAdjustForm] = useState({
    productId: '',
    warehouseId: '',
    quantity: '',
    type: 3,
    reference: '',
    notes: '',
  })

  const [transferForm, setTransferForm] = useState({
    productId: '',
    fromWarehouseId: '',
    toWarehouseId: '',
    quantity: '',
    notes: '',
  })

  const warehouses = useQuery({
    queryKey: ['warehouses', 'all'],
    queryFn: () => api.get<Paged<Warehouse>>('/warehouses', { pageSize: 100 }),
  })

  const products = useQuery({
    queryKey: ['products', 'picker'],
    queryFn: () => api.get<Paged<Product>>('/products', { pageSize: 100, sortBy: 'name' }),
    enabled: adjustOpen || transferOpen,
  })

  const levels = useQuery({
    queryKey: ['stock', 'levels', page, warehouseId, lowOnly],
    queryFn: () =>
      api.get<Paged<StockLevel>>('/stock', {
        page,
        pageSize: 20,
        warehouseId: warehouseId || undefined,
        lowOnly: lowOnly || undefined,
        sortBy: 'sku',
      }),
    enabled: tab === 'levels',
  })

  const movements = useQuery({
    queryKey: ['stock', 'movements', page, warehouseId],
    queryFn: () =>
      api.get<Paged<StockMovement>>('/stock/movements', {
        page,
        pageSize: 20,
        warehouseId: warehouseId || undefined,
      }),
    enabled: tab === 'movements',
  })

  // Lines per warehouse, with the count below reorder level as the hint. The
  // low-stock report alone is one or two lines per warehouse, which makes for a
  // flat chart; the full level list is the same table the tab shows.
  const allLevels = useQuery({
    queryKey: ['stock', 'levels-all'],
    queryFn: () => fetchAllPages<StockLevel>('/stock', {}),
    enabled: tab === 'levels',
  })

  // Total units on hand per product, summed across warehouses. The hint flags a
  // product whose total still sits under its reorder level.
  const byProduct = useMemo(() => {
    const map = new Map<string, { qty: number; reorder: number; low: boolean }>()
    for (const l of allLevels.data?.items ?? []) {
      const slot = map.get(l.productName) ?? { qty: 0, reorder: 0, low: false }
      slot.qty += l.quantity
      slot.reorder = Math.max(slot.reorder, l.reorderLevel)
      slot.low = slot.low || l.quantity < l.reorderLevel
      map.set(l.productName, slot)
    }
    return [...map.entries()]
      .map(([label, v]) => ({
        label,
        value: v.qty,
        hint: v.low ? (lang === 'ar' ? `تحت الحد ${num(v.reorder)}` : `low · ${v.reorder}`) : undefined,
      }))
      .sort((a, b) => b.value - a.value)
      .slice(0, 8)
  }, [allLevels.data, lang])

  const moveRange = useMemo(() => {
    const end = new Date()
    const start = new Date()
    start.setDate(start.getDate() - 29)
    return { from: isoDay(start), to: isoDay(end) }
  }, [])

  // Every movement in the period, grouped per product into in and out. The seed
  // only carries today's movements, so a day-by-day trend would be one bar; the
  // in/out split per product is the same data and stays readable.
  const moveAgg = useQuery({
    queryKey: ['stock', 'move-agg', moveRange.from, moveRange.to],
    queryFn: () =>
      fetchAllPages<StockMovement>('/stock/movements', {
        from: dayStartUtc(moveRange.from),
        to: dayEndUtc(moveRange.to),
      }),
    enabled: tab === 'movements',
  })

  const moveMovers = useMemo(() => {
    const map = new Map<string, { in: number; out: number }>()
    for (const m of moveAgg.data?.items ?? []) {
      const key = m.productName
      const slot = map.get(key) ?? { in: 0, out: 0 }
      if (m.quantity >= 0) slot.in += m.quantity
      else slot.out += Math.abs(m.quantity)
      map.set(key, slot)
    }
    return [...map.entries()]
      .map(([label, v]) => ({ label, a: v.in, b: v.out }))
      .sort((x, y) => y.a + y.b - (x.a + x.b))
      .slice(0, 7)
  }, [moveAgg.data])

  const filteredLevels = useMemo(() => {
    if (!levels.data || !search.trim()) return levels.data
    const q = search.trim().toLowerCase()
    return {
      ...levels.data,
      items: levels.data.items.filter(
        (l) => l.productName.toLowerCase().includes(q) || l.sku.toLowerCase().includes(q),
      ),
    }
  }, [levels.data, search])

  const adjust = useMutation({
    mutationFn: async () =>
      api.postWithStatus<StockMovement | Approval>('/stock/adjustments', {
        productId: adjustForm.productId,
        warehouseId: adjustForm.warehouseId,
        quantity: Number(adjustForm.quantity),
        type: Number(adjustForm.type),
        reference: adjustForm.reference.trim() || null,
        notes: adjustForm.notes.trim() || null,
      }),
    onSuccess: (res) => {
      if (res.status === 202) {
        setQueued(res.data as Approval)
        toast(t('stock.queued'))
      } else {
        toast(t('stock.applied'))
        setAdjustOpen(false)
      }
      qc.invalidateQueries({ queryKey: ['stock'] })
      qc.invalidateQueries({ queryKey: ['approvals'] })
      qc.invalidateQueries({ queryKey: ['reports'] })
      qc.invalidateQueries({ queryKey: ['products'] })
    },
    onError: (e: Error) => setFormError(e.message),
  })

  const transfer = useMutation({
    mutationFn: async () =>
      api.post('/stock/transfers', {
        productId: transferForm.productId,
        fromWarehouseId: transferForm.fromWarehouseId,
        toWarehouseId: transferForm.toWarehouseId,
        quantity: Number(transferForm.quantity),
        notes: transferForm.notes.trim() || null,
      }),
    onSuccess: () => {
      toast(t('stock.transferred'))
      setTransferOpen(false)
      qc.invalidateQueries({ queryKey: ['stock'] })
      qc.invalidateQueries({ queryKey: ['products'] })
    },
    onError: (e: Error) => setFormError(e.message),
  })

  const canAdjust = can('stock.adjust')
  const activeWarehouses = warehouses.data?.items.filter((w) => w.isActive) ?? []

  return (
    <>
      <PageHeader
        title={t('stock.title')}
        sub={t('stock.sub')}
        actions={
          canAdjust ? (
            <>
              <Button
                onClick={() => {
                  setFormError(null)
                  setTransferForm({
                    productId: '',
                    fromWarehouseId: activeWarehouses[0]?.id ?? '',
                    toWarehouseId: activeWarehouses[1]?.id ?? '',
                    quantity: '',
                    notes: '',
                  })
                  setTransferOpen(true)
                }}
              >
                <ArrowLeftRight /> {t('stock.transfer')}
              </Button>
              <Button
                variant="primary"
                onClick={() => {
                  setFormError(null)
                  setQueued(null)
                  setAdjustForm({
                    productId: '',
                    warehouseId: activeWarehouses[0]?.id ?? '',
                    quantity: '',
                    type: 3,
                    reference: '',
                    notes: '',
                  })
                  setAdjustOpen(true)
                }}
              >
                <Plus /> {t('stock.adjust')}
              </Button>
            </>
          ) : null
        }
      />

      <div className="row gap-6" style={{ marginBottom: 16, justifyContent: 'space-between', flexWrap: 'wrap' }}>
        <Tabs
          tabs={[
            { id: 'levels', label: t('stock.tab.levels'), count: levels.data?.totalCount },
            { id: 'movements', label: t('stock.tab.movements'), count: movements.data?.totalCount },
          ]}
          value={tab}
          onChange={(v) => {
            setTab(v)
            setPage(1)
          }}
        />
        <div className="toolbar">
          {tab === 'levels' ? (
            <SearchInput
              value={search}
              onChange={setSearch}
              placeholder={lang === 'ar' ? 'ابحث بالصنف' : 'Search products'}
            />
          ) : null}
          <Select
            value={warehouseId}
            onChange={(e) => {
              setWarehouseId(e.target.value)
              setPage(1)
            }}
            style={{ width: 190 }}
          >
            <option value="">{t('common.all')}</option>
            {activeWarehouses.map((w) => (
              <option key={w.id} value={w.id}>
                {w.name}
              </option>
            ))}
          </Select>
          {tab === 'levels' ? (
            <label className="row gap-2" style={{ fontSize: 'var(--fs-xs)', color: 'var(--ink-500)' }}>
              <input type="checkbox" checked={lowOnly} onChange={(e) => setLowOnly(e.target.checked)} />
              {t('stock.lowOnly')}
            </label>
          ) : null}
        </div>
      </div>

      {tab === 'levels' ? (
        <>
        {byProduct.length > 0 ? (
          <Card
            className="chart-card--gap"
            title={lang === 'ar' ? 'الكمية المتاحة حسب الصنف' : 'Units on hand by product'}
            sub={
              lang === 'ar'
                ? 'مجموع الكميات في كل المخازن لأعلى 8 أصناف'
                : 'Totals across every warehouse, top 8 products'
            }
          >
            {allLevels.isLoading ? (
              <SkeletonRows rows={3} cols={1} />
            ) : (
              <HBars rows={byProduct} format={(n) => num(n)} tone="forest" />
            )}
          </Card>
        ) : null}
        <Card flush>
          {levels.isLoading ? (
            <SkeletonRows rows={8} cols={5} />
          ) : levels.isError ? (
            <ErrorState error={levels.error} onRetry={() => levels.refetch()} />
          ) : filteredLevels && filteredLevels.items.length > 0 ? (
            <>
              <div className="table-wrap">
                <table className="table table--fit">
                  <thead>
                    <tr>
                      <th className="col-sku">{t('cat.sku')}</th>
                      <th>{t('common.product')}</th>
                      <th>{t('common.warehouse')}</th>
                      <th>{t('common.quantity')}</th>
                      <th className="t-num col-reorder">{t('cat.reorder')}</th>
                      <th className="col-status">{t('common.status')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {filteredLevels.items.map((l) => (
                      <tr
                        key={`${l.productId}-${l.warehouseId}`}
                        className="row--tap"
                        tabIndex={0}
                        onClick={() => setDetail(l)}
                        onKeyDown={(e) => {
                          if (e.key === 'Enter' || e.key === ' ') {
                            e.preventDefault()
                            setDetail(l)
                          }
                        }}
                      >
                        <td className="mono t-strong col-sku">{l.sku}</td>
                        <td><Bdi>{l.productName}</Bdi></td>
                        <td className="muted">{l.warehouseName}</td>
                        <td className="qty-cell">
                          <Meter
                            value={l.quantity}
                            max={Math.max(l.reorderLevel * 3, l.quantity, 1)}
                            low={l.belowReorderLevel}
                            mark={l.reorderLevel}
                          />
                        </td>
                        <td className="t-num muted col-reorder">
                          {num(l.reorderLevel)}
                        </td>
                        <td className="col-status">
                          {l.belowReorderLevel ? (
                            <Pill tone="clay">{t('stock.lowOnly')}</Pill>
                          ) : (
                            <span
                              className="statusdot"
                              role="img"
                              aria-label={t('stock.healthy')}
                              title={t('stock.healthy')}
                            />
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <Pager
                page={levels.data!.page}
                pageSize={levels.data!.pageSize}
                totalCount={levels.data!.totalCount}
                hasNext={levels.data!.hasNext}
                hasPrevious={levels.data!.hasPrevious}
                onPage={setPage}
                range={
                  search.trim()
                    ? { from: filteredLevels.items.length ? 1 : 0, to: filteredLevels.items.length, total: filteredLevels.items.length }
                    : undefined
                }
            />
            </>
          ) : (
            <EmptyState />
          )}
        </Card>
        </>
      ) : (
        <>
        {moveMovers.length > 0 ? (
          <Card
            className="chart-card--gap"
            title={lang === 'ar' ? 'الأصناف الأكثر حركة' : 'Busiest products'}
            sub={
              lang === 'ar'
                ? 'الوحدات الداخلة والخارجة لكل صنف خلال آخر 30 يومًا'
                : 'Units in and out per product over the last 30 days'
            }
          >
            {moveAgg.isLoading ? (
              <SkeletonRows rows={4} cols={2} />
            ) : moveAgg.isError ? (
              <ErrorState error={moveAgg.error} onRetry={() => moveAgg.refetch()} />
            ) : (
              <PairedBars
                rows={moveMovers}
                labelA={lang === 'ar' ? 'داخل' : 'In'}
                labelB={lang === 'ar' ? 'خارج' : 'Out'}
                unit={lang === 'ar' ? 'وحدة' : 'units'}
                format={(n) => num(n)}
              />
            )}
          </Card>
        ) : null}
        <Card flush>
          {movements.isLoading ? (
            <SkeletonRows rows={8} cols={5} />
          ) : movements.data && movements.data.items.length > 0 ? (
            <>
              <div className="table-wrap">
                <table className="table table--fit">
                  <thead>
                    <tr>
                      <th>{t('stock.movement.when')}</th>
                      <th className="col-sku">{t('cat.sku')}</th>
                      <th>{t('common.product')}</th>
                      <th className="col-warehouse">{t('common.warehouse')}</th>
                      <th>{t('stock.movement.type')}</th>
                      <th className="t-num">{t('common.quantity')}</th>
                      <th className="col-ref">{t('stock.reference')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {movements.data.items.map((m) => (
                      <tr key={m.id}>
                        <td className="muted num">{dateTime(m.occurredAt, lang)}</td>
                        <td className="mono t-strong col-sku">{m.sku}</td>
                        <td><Bdi>{m.productName}</Bdi></td>
                        <td className="muted col-warehouse">{m.warehouseName}</td>
                        <td>
                          <Pill tone={movementTone[m.type] ?? 'neutral'}>{label(m.type)}</Pill>
                        </td>
                        <td
                          className="t-num"
                          style={{
                            fontWeight: 500,
                            color:
                              m.type === 'Issue' || m.quantity < 0 ? 'var(--coral-600)' : 'var(--teal-600)',
                          }}
                        >
                          {signed(m.type, m.quantity)}
                        </td>
                        <td className="mono muted col-ref">{m.reference ?? '—'}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <Pager
                page={movements.data.page}
                pageSize={movements.data.pageSize}
                totalCount={movements.data.totalCount}
                hasNext={movements.data.hasNext}
                hasPrevious={movements.data.hasPrevious}
                onPage={setPage}
              />
            </>
          ) : (
            <EmptyState />
          )}
        </Card>
        </>
      )}

      {/* ---------- adjust ---------- */}
      <Drawer
        open={adjustOpen}
        onClose={() => setAdjustOpen(false)}
        title={t('stock.adjust.title')}
        sub={t('stock.adjust.sub')}
        footer={
          <>
            <Button onClick={() => setAdjustOpen(false)}>{t('common.close')}</Button>
            <Button
              variant="primary"
              loading={adjust.isPending}
              disabled={!adjustForm.productId || !adjustForm.warehouseId || !adjustForm.quantity}
              onClick={() => {
                setFormError(null)
                setQueued(null)
                adjust.mutate()
              }}
            >
              {t('common.save')}
            </Button>
          </>
        }
      >
        <div className="form-grid">
          <Field label={t('common.product')} full>
            <Select
              value={adjustForm.productId}
              onChange={(e) => setAdjustForm({ ...adjustForm, productId: e.target.value })}
            >
              <option value="">—</option>
              {products.data?.items.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.sku} · {p.name}
                </option>
              ))}
            </Select>
          </Field>
          <Field label={t('common.warehouse')}>
            <Select
              value={adjustForm.warehouseId}
              onChange={(e) => setAdjustForm({ ...adjustForm, warehouseId: e.target.value })}
            >
              {activeWarehouses.map((w) => (
                <option key={w.id} value={w.id}>
                  {w.name}
                </option>
              ))}
            </Select>
          </Field>
          <Field label={t('stock.type')}>
            <Select
              value={adjustForm.type}
              onChange={(e) => setAdjustForm({ ...adjustForm, type: Number(e.target.value) })}
            >
              {movementTypes.map((mt) => (
                <option key={mt.value} value={mt.value}>
                  {label(mt.key)}
                </option>
              ))}
            </Select>
          </Field>
          <Field label={t('stock.quantity')} hint={t('stock.quantity.hint')}>
            <Input
              type="number"
              dir="ltr"
              value={adjustForm.quantity}
              onChange={(e) => setAdjustForm({ ...adjustForm, quantity: e.target.value })}
            />
          </Field>
          <Field label={t('stock.reference')}>
            <Input
              value={adjustForm.reference}
              onChange={(e) => setAdjustForm({ ...adjustForm, reference: e.target.value })}
              dir="ltr"
            />
          </Field>
          <Field label={t('stock.notes')} full>
            <Textarea
              value={adjustForm.notes}
              onChange={(e) => setAdjustForm({ ...adjustForm, notes: e.target.value })}
            />
          </Field>
        </div>

        <div className="notice" style={{ marginTop: 16 }}>
          <span>{t('stock.threshold.note', { n: 50 })}</span>
        </div>

        {queued ? (
          <div className="notice notice--info" style={{ marginTop: 12 }}>
            <span>
              {t('stock.queued')} · {label(queued.action)}
            </span>
          </div>
        ) : null}

        {formError ? (
          <div className="notice notice--error" style={{ marginTop: 12 }}>
            <span>{formError}</span>
          </div>
        ) : null}
      </Drawer>

      {/* ---------- transfer ---------- */}
      <Drawer
        open={transferOpen}
        onClose={() => setTransferOpen(false)}
        title={t('stock.transfer.title')}
        sub={t('stock.transfer.sub')}
        footer={
          <>
            <Button onClick={() => setTransferOpen(false)}>{t('common.close')}</Button>
            <Button
              variant="primary"
              loading={transfer.isPending}
              disabled={
                !transferForm.productId ||
                !transferForm.fromWarehouseId ||
                !transferForm.toWarehouseId ||
                !transferForm.quantity
              }
              onClick={() => {
                setFormError(null)
                transfer.mutate()
              }}
            >
              {t('common.save')}
            </Button>
          </>
        }
      >
        <div className="form-grid">
          <Field label={t('common.product')} full>
            <Select
              value={transferForm.productId}
              onChange={(e) => setTransferForm({ ...transferForm, productId: e.target.value })}
            >
              <option value="">—</option>
              {products.data?.items.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.sku} · {p.name}
                </option>
              ))}
            </Select>
          </Field>
          <Field label={t('stock.from')}>
            <Select
              value={transferForm.fromWarehouseId}
              onChange={(e) => setTransferForm({ ...transferForm, fromWarehouseId: e.target.value })}
            >
              {activeWarehouses.map((w) => (
                <option key={w.id} value={w.id}>
                  {w.name}
                </option>
              ))}
            </Select>
          </Field>
          <Field label={t('stock.to')}>
            <Select
              value={transferForm.toWarehouseId}
              onChange={(e) => setTransferForm({ ...transferForm, toWarehouseId: e.target.value })}
            >
              {activeWarehouses.map((w) => (
                <option key={w.id} value={w.id}>
                  {w.name}
                </option>
              ))}
            </Select>
          </Field>
          <Field label={t('common.quantity')}>
            <Input
              type="number"
              dir="ltr"
              value={transferForm.quantity}
              onChange={(e) => setTransferForm({ ...transferForm, quantity: e.target.value })}
            />
          </Field>
          <Field label={t('stock.notes')} full>
            <Textarea
              value={transferForm.notes}
              onChange={(e) => setTransferForm({ ...transferForm, notes: e.target.value })}
            />
          </Field>
        </div>
        {formError ? (
          <div className="notice notice--error" style={{ marginTop: 12 }}>
            <span>{formError}</span>
          </div>
        ) : null}
      </Drawer>

      <Drawer
        open={!!detail}
        onClose={() => setDetail(null)}
        title={t('stock.detail')}
        sub={t('stock.detail.sub')}
        footer={
          <>
            <Button onClick={() => setDetail(null)}>{t('common.close')}</Button>
            <Button
              variant="primary"
              onClick={() => {
                if (!detail) return
                setAdjustForm({
                  ...adjustForm,
                  productId: detail.productId,
                  warehouseId: detail.warehouseId,
                })
                setDetail(null)
                setAdjustOpen(true)
              }}
            >
              {t('stock.adjust')}
            </Button>
          </>
        }
      >
        {detail ? (
          <div className="stack gap-4">
            <div className="dl">
              <dt>{t('common.product')}</dt>
              <dd>
                <Bdi>{detail.productName}</Bdi>
              </dd>
              <dt>{t('cat.sku')}</dt>
              <dd className="mono">{detail.sku}</dd>
              <dt>{t('common.warehouse')}</dt>
              <dd>{detail.warehouseName}</dd>
              <dt>{t('common.quantity')}</dt>
              <dd className="t-num t-strong">{num(detail.quantity)}</dd>
              <dt>{t('cat.reorder')}</dt>
              <dd className="t-num">{num(detail.reorderLevel)}</dd>
              <dt>{t('common.status')}</dt>
              <dd>
                {detail.belowReorderLevel ? (
                  <Pill tone="clay">{t('stock.lowOnly')}</Pill>
                ) : (
                  <Pill tone="sage">{lang === 'ar' ? 'طبيعي' : 'Healthy'}</Pill>
                )}
              </dd>
            </div>
            <Meter
              value={detail.quantity}
              max={Math.max(detail.reorderLevel * 3, detail.quantity, 1)}
              low={detail.belowReorderLevel}
            />
          </div>
        ) : null}
      </Drawer>
    </>
  )
}
