/* Editing a draft order in the drawer it was created in.

   The PUT replaces the whole order: a line sent with its id is edited, a line
   without one is added, and a line the form no longer holds is removed. So the
   form starts from the order itself and submits exactly what it shows. Only a
   draft reaches here - the server refuses anything else with a sentence this
   drawer prints as it arrives. */

import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Plus, Trash2 } from 'lucide-react'
import { api, type Paged } from '../lib/api'
import { useI18n } from '../lib/i18n'
import { money, num } from '../lib/format'
import type { Branch, Customer, Order, Product, Warehouse } from '../lib/types'
import {
  Button,
  Drawer,
  Field,
  Input,
  Select,
  Textarea,
  UnitHead,
  useToast,
} from './primitives'

type Line = { id?: string; productId: string; quantity: string }

export function OrderEditDrawer({
  order,
  onClose,
  onSaved,
}: {
  order: Order
  onClose: () => void
  onSaved: (order: Order) => void
}) {
  const { t, lang } = useI18n()
  const toast = useToast()
  const qc = useQueryClient()

  const [form, setForm] = useState({
    customerId: order.customerId,
    branchId: order.branchId,
    warehouseId: order.warehouseId ?? '',
    discount: String(order.discount ?? 0),
    tax: String(order.tax ?? 0),
    notes: order.notes ?? '',
  })
  const [lines, setLines] = useState<Line[]>(
    order.items.length
      ? order.items.map((i) => ({ id: i.id, productId: i.productId, quantity: String(i.quantity) }))
      : [{ productId: '', quantity: '1' }],
  )
  const [error, setError] = useState<string | null>(null)

  const customers = useQuery({
    queryKey: ['customers', 'picker'],
    queryFn: () => api.get<Paged<Customer>>('/customers', { pageSize: 100 }),
  })
  const branches = useQuery({
    queryKey: ['branches', 'picker'],
    queryFn: () => api.get<Paged<Branch>>('/branches', { pageSize: 100 }),
  })
  const warehouses = useQuery({
    queryKey: ['warehouses', 'picker'],
    queryFn: () => api.get<Paged<Warehouse>>('/warehouses', { pageSize: 100 }),
  })
  const products = useQuery({
    queryKey: ['products', 'picker'],
    queryFn: () => api.get<Paged<Product>>('/products', { pageSize: 100, sortBy: 'name' }),
  })

  const branchWarehouses = warehouses.data?.items.filter((w) => !form.branchId || w.branchId === form.branchId) ?? []

  /** The price a line keeps: its own when the order already had one, otherwise
   *  the product's. A line edited here does not silently re-price itself. */
  const unitPrice = (line: Line) => {
    if (line.id) {
      const existing = order.items.find((i) => i.id === line.id)
      if (existing) return existing.unitPrice
    }
    return products.data?.items.find((p) => p.id === line.productId)?.unitPrice ?? 0
  }
  const subtotal = lines.reduce((s, l) => s + unitPrice(l) * (Number(l.quantity) || 0), 0)
  const total = subtotal - (Number(form.discount) || 0) + (Number(form.tax) || 0)

  const save = useMutation({
    mutationFn: () =>
      api.put<Order>(`/orders/${order.id}`, {
        customerId: form.customerId,
        branchId: form.branchId,
        warehouseId: form.warehouseId || null,
        items: lines
          .filter((l) => l.productId && Number(l.quantity) > 0)
          .map((l) => ({ id: l.id ?? null, productId: l.productId, quantity: Number(l.quantity), unitPrice: null })),
        discount: Number(form.discount) || 0,
        tax: Number(form.tax) || 0,
        notes: form.notes.trim() || null,
      }),
    onSuccess: (saved) => {
      toast(t('ord.saved'))
      qc.invalidateQueries({ queryKey: ['orders'] })
      qc.invalidateQueries({ queryKey: ['order', order.id] })
      qc.invalidateQueries({ queryKey: ['approvals'] })
      qc.invalidateQueries({ queryKey: ['dashboard'] })
      onSaved(saved)
    },
    onError: (e: Error) => setError(e.message),
  })

  return (
    <Drawer
      open
      onClose={onClose}
      title={t('ord.edit')}
      sub={`${order.orderNumber} · ${t('ord.edit.sub')}`}
      width={660}
      footer={
        <>
          <Button onClick={onClose}>{t('common.cancel')}</Button>
          <Button
            variant="primary"
            loading={save.isPending}
            disabled={!form.customerId || !form.branchId || lines.every((l) => !l.productId)}
            onClick={() => {
              setError(null)
              save.mutate()
            }}
          >
            {t('common.save')}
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
            <div className="linegrid__row" key={line.id ?? `new-${i}`}>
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
              <span className="linegrid__amount num">{num(unitPrice(line) * (Number(line.quantity) || 0))}</span>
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

      {error ? (
        <div className="notice notice--error" style={{ marginTop: 12 }}>
          <span>{error}</span>
        </div>
      ) : null}
    </Drawer>
  )
}
