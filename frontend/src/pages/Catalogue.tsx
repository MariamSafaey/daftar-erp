import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Pencil, Plus, Trash2 } from 'lucide-react'
import { api, type Paged } from '../lib/api'
import { useAuth } from '../lib/auth'
import { useI18n } from '../lib/i18n'
import { date, money, num } from '../lib/format'
import type { Category, Product, ProductStock } from '../lib/types'
import {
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
  Pill,
  SearchInput,
  Select,
  SkeletonRows,
  Tabs,
  Textarea,
  useToast,
  Bdi,
  UnitHead,
} from '../ui/primitives'
import { RowActions, useDeleteGuard } from '../ui/delete-guard'

type Tab = 'products' | 'categories'

type ProductForm = {
  sku: string
  name: string
  description: string
  categoryId: string
  unitPrice: string
  costPrice: string
  reorderLevel: string
  isActive: boolean
}

const emptyForm = (categoryId = ''): ProductForm => ({
  sku: '',
  name: '',
  description: '',
  categoryId,
  unitPrice: '',
  costPrice: '',
  reorderLevel: '10',
  isActive: true,
})

export default function Catalogue() {
  const { t, lang } = useI18n()
  const { can } = useAuth()
  const toast = useToast()
  const qc = useQueryClient()

  const [tab, setTab] = useState<Tab>('products')
  const [search, setSearch] = useState('')
  const [categoryId, setCategoryId] = useState('')
  const [page, setPage] = useState(1)

  const [editing, setEditing] = useState<Product | null>(null)
  const [creating, setCreating] = useState(false)
  const [form, setForm] = useState<ProductForm>(emptyForm())
  const [formError, setFormError] = useState<string | null>(null)
  const [detail, setDetail] = useState<Product | null>(null)
  const [categoryForm, setCategoryForm] = useState<{
    id?: string
    name: string
    parentId: string
  } | null>(null)

  const categories = useQuery({
    queryKey: ['categories'],
    queryFn: () => api.get<Category[]>('/categories'),
  })

  const products = useQuery({
    queryKey: ['products', page, search, categoryId],
    queryFn: () =>
      api.get<Paged<Product>>('/products', {
        page,
        pageSize: 20,
        search: search || undefined,
        categoryId: categoryId || undefined,
        sortBy: 'name',
      }),
    enabled: tab === 'products',
  })

  const stockOf = useQuery({
    queryKey: ['product-stock', detail?.id],
    queryFn: () => api.get<ProductStock[]>(`/products/${detail!.id}/stock`),
    enabled: !!detail,
  })

  const openCreate = () => {
    setForm(emptyForm(categories.data?.[0]?.id ?? ''))
    setFormError(null)
    setCreating(true)
  }

  const openEdit = (p: Product) => {
    setForm({
      sku: p.sku,
      name: p.name,
      description: p.description ?? '',
      categoryId: p.categoryId,
      unitPrice: String(p.unitPrice),
      costPrice: String(p.costPrice),
      reorderLevel: String(p.reorderLevel),
      isActive: p.isActive,
    })
    setFormError(null)
    setEditing(p)
  }

  const saveProduct = useMutation({
    mutationFn: async () => {
      const body = {
        name: form.name.trim(),
        description: form.description.trim() || null,
        categoryId: form.categoryId,
        unitPrice: Number(form.unitPrice),
        costPrice: Number(form.costPrice),
        reorderLevel: Number(form.reorderLevel),
      }
      if (editing) return api.put(`/products/${editing.id}`, { ...body, isActive: form.isActive })
      return api.post('/products', { ...body, sku: form.sku.trim() })
    },
    onSuccess: () => {
      toast(editing ? t('cat.updated') : t('cat.created'))
      setCreating(false)
      setEditing(null)
      qc.invalidateQueries({ queryKey: ['products'] })
    },
    onError: (e: Error) => setFormError(e.message),
  })

  const saveCategory = useMutation({
    mutationFn: (payload: { id?: string; name: string; parentId: string }) => {
      const body = { name: payload.name.trim(), parentId: payload.parentId || null }
      if (payload.id) return api.put(`/categories/${payload.id}`, body)
      return api.post('/categories', body)
    },
    onSuccess: (_data, payload) => {
      toast(payload.id ? t('cat.category.updated') : t('cat.category.created'))
      setCategoryForm(null)
      qc.invalidateQueries({ queryKey: ['categories'] })
      qc.invalidateQueries({ queryKey: ['products'] })
    },
    onError: (e: Error) => toast(e.message, 'error'),
  })

  const productGuard = useDeleteGuard({
    path: '/products',
    invalidate: [['products'], ['product-stock'], ['stock'], ['reports']],
    successMessage: t('cat.deleted'),
  })

  const categoryGuard = useDeleteGuard({
    path: '/categories',
    invalidate: [['categories'], ['products']],
    successMessage: t('cat.category.deleted'),
  })

  const canWrite = can('products.write')

  const totalStockValue = useMemo(() => {
    if (!products.data) return 0
    return products.data.items.reduce((s, p) => s + p.unitPrice * p.totalStock, 0)
  }, [products.data])

  return (
    <>
      <PageHeader
        title={t('cat.title')}
        sub={t('cat.sub')}
        actions={
          canWrite ? (
            <>
              <Button onClick={() => setCategoryForm({ name: '', parentId: '' })}>
                <Plus /> {t('cat.newCategory')}
              </Button>
              <Button variant="primary" onClick={openCreate}>
                <Plus /> {t('cat.new')}
              </Button>
            </>
          ) : null
        }
      />

      <div className="row gap-6" style={{ marginBottom: 16, justifyContent: 'space-between', flexWrap: 'wrap' }}>
        <Tabs
          tabs={[
            { id: 'products', label: t('cat.tab.products'), count: products.data?.totalCount },
            { id: 'categories', label: t('cat.tab.categories'), count: categories.data?.length },
          ]}
          value={tab}
          onChange={setTab}
        />
        <div className="toolbar">
          {tab === 'products' ? (
            <>
              <SearchInput
                value={search}
                onChange={(v) => {
                  setSearch(v)
                  setPage(1)
                }}
                placeholder={t('cat.search')}
              />
              <Select
                value={categoryId}
                onChange={(e) => {
                  setCategoryId(e.target.value)
                  setPage(1)
                }}
                style={{ width: 190 }}
              >
                <option value="">{t('common.all')}</option>
                {categories.data?.map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.name}
                  </option>
                ))}
              </Select>
            </>
          ) : null}
        </div>
      </div>

      {tab === 'products' ? (
        <Card
          flush
          title={`${num(products.data?.totalCount ?? 0)} ${t('cat.products')}`}
          sub={
            products.data
              ? `${t('common.total')}: ${money(totalStockValue, lang)} · ${lang === 'ar' ? 'قيمة بيعية' : 'at selling price'}`
              : undefined
          }
        >
          {products.isLoading ? (
            <SkeletonRows rows={8} cols={6} />
          ) : products.isError ? (
            <ErrorState error={products.error} onRetry={() => products.refetch()} />
          ) : products.data && products.data.items.length > 0 ? (
            <>
              <div className="table-wrap">
                <table className="table table--clickable table--fit">
                  <thead>
                    <tr>
                      <th className="col-sku">{t('cat.sku')}</th>
                      <th>{t('cat.name')}</th>
                      <th className="col-opt">{t('cat.category')}</th>
                      <th className="t-num">
                        <UnitHead label={t('common.price')} />
                      </th>
                      <th className="t-num col-cost">
                        <UnitHead label={t('common.cost')} />
                      </th>
                      <th className="t-num">{t('cat.stock')}</th>
                      <th className="col-status">{t('common.status')}</th>
                      <th className="col-actions" />
                    </tr>
                  </thead>
                  <tbody>
                    {products.data.items.map((p) => (
                      <tr key={p.id} onClick={() => setDetail(p)}>
                        <td className="mono t-strong col-sku">{p.sku}</td>
                        <td>
                          <div className="t-strong"><Bdi>{p.name}</Bdi></div>
                          {p.description ? (
                            <div className="muted" style={{ fontSize: 'var(--fs-2xs)' }}>
                              {p.description}
                            </div>
                          ) : null}
                        </td>
                        <td className="muted col-opt">{p.categoryName}</td>
                        <td className="t-num">
                          <Money value={p.unitPrice} bare />
                        </td>
                        <td className="t-num muted col-cost">
                          <Money value={p.costPrice} bare />
                        </td>
                        <td className="t-num">
                          <div style={{ fontWeight: 500 }}>{num(p.totalStock)}</div>
                          <div className="muted" style={{ fontSize: 'var(--fs-2xs)' }}>
                            {t('cat.reorder')} {num(p.reorderLevel)}
                          </div>
                        </td>
                        <td className="col-status">
                          <Pill tone={p.isActive ? 'sage' : 'neutral'}>
                            {p.isActive ? t('common.active') : t('common.inactive')}
                          </Pill>
                        </td>
                        <td className="t-actions col-actions">
                          {canWrite ? (
                            <button
                              className="btn btn--ghost btn--sm btn--icon"
                              onClick={(e) => {
                                e.stopPropagation()
                                openEdit(p)
                              }}
                            >
                              <Pencil />
                            </button>
                          ) : null}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <Pager
                page={products.data.page}
                pageSize={products.data.pageSize}
                totalCount={products.data.totalCount}
                hasNext={products.data.hasNext}
                hasPrevious={products.data.hasPrevious}
                onPage={setPage}
              />
            </>
          ) : (
            <EmptyState />
          )}
        </Card>
      ) : (
        <Card flush title={t('cat.tab.categories')}>
          {categories.isLoading ? (
            <SkeletonRows rows={5} cols={3} />
          ) : categories.data && categories.data.length > 0 ? (
            <div className="table-wrap">
              <table className="table table--fit">
                <thead>
                  <tr>
                    <th>{t('cat.name')}</th>
                    <th className="col-opt">{t('cat.parent')}</th>
                    <th className="t-num">{t('cat.products')}</th>
                    <th className="col-actions" />
                  </tr>
                </thead>
                <tbody>
                  {categories.data.map((c) => (
                    <tr key={c.id}>
                      <td className="t-strong">
                        <Bdi>{c.name}</Bdi>
                        {c.parentName ? (
                          <div className="only-narrow muted" style={{ fontSize: 'var(--fs-2xs)' }}>
                            {t('cat.parent')}: <Bdi>{c.parentName}</Bdi>
                          </div>
                        ) : null}
                        {canWrite ? (
                          <div className="only-narrow" style={{ marginTop: 4 }}>
                            <RowActions
                              onEdit={() => setCategoryForm({ id: c.id, name: c.name, parentId: c.parentId ?? '' })}
                              onDelete={() => categoryGuard.request({ id: c.id, name: c.name })}
                              editLabel={t('common.edit')}
                              deleteLabel={t('common.delete')}
                            />
                          </div>
                        ) : null}
                      </td>
                      <td className="muted col-opt">{c.parentName ?? '—'}</td>
                      <td className="t-num">{num(c.productCount)}</td>
                      <td className="t-actions col-actions">
                        {canWrite ? (
                          <RowActions
                            onEdit={() => setCategoryForm({ id: c.id, name: c.name, parentId: c.parentId ?? '' })}
                            onDelete={() => categoryGuard.request({ id: c.id, name: c.name })}
                            editLabel={t('common.edit')}
                            deleteLabel={t('common.delete')}
                          />
                        ) : null}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ) : (
            <EmptyState />
          )}
        </Card>
      )}

      {productGuard.dialog}
      {categoryGuard.dialog}

      {/* ---------- product drawer ---------- */}
      <Drawer
        open={!!detail}
        onClose={() => setDetail(null)}
        title={detail?.name ?? ''}
        sub={detail ? `${detail.sku} · ${detail.categoryName}` : undefined}
        footer={
          canWrite && detail ? (
            <>
              <Button
                variant="danger"
                onClick={() => {
                  const p = detail
                  if (p) productGuard.request({ id: p.id, name: p.name })
                }}
              >
                <Trash2 /> {t('common.delete')}
              </Button>
              <Button
                variant="primary"
                onClick={() => {
                  const p = detail
                  setDetail(null)
                  if (p) openEdit(p)
                }}
              >
                <Pencil /> {t('common.edit')}
              </Button>
            </>
          ) : null
        }
      >
        {detail ? (
          <div className="stack gap-6">
            <div className="strip">
              <div className="strip__cell">
                <div className="strip__label">{t('common.price')}</div>
                <div className="strip__value">{money(detail.unitPrice, lang)}</div>
              </div>
              <div className="strip__cell">
                <div className="strip__label">{t('common.cost')}</div>
                <div className="strip__value">{money(detail.costPrice, lang)}</div>
              </div>
              <div className="strip__cell">
                <div className="strip__label">{t('cat.reorder')}</div>
                <div className="strip__value">{num(detail.reorderLevel)}</div>
              </div>
            </div>

            {detail.description ? <p className="quiet">{detail.description}</p> : null}

            <div>
              <div className="eyebrow" style={{ marginBottom: 8 }}>
                {t('cat.stock.title')}
              </div>
              {stockOf.isLoading ? (
                <SkeletonRows rows={2} cols={3} />
              ) : stockOf.data && stockOf.data.length > 0 ? (
                <table className="table">
                  <tbody>
                    {stockOf.data.map((s) => (
                      <tr key={s.warehouseId}>
                        <td>{s.warehouseName}</td>
                        <td className="t-num">
                          <span style={{ fontWeight: 500 }}>{num(s.quantity)}</span>
                          <span className="muted"> / {num(s.reorderLevel)}</span>
                        </td>
                        <td className="t-actions">
                          {s.belowReorderLevel ? <Pill tone="clay">{t('stock.lowOnly')}</Pill> : null}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              ) : (
                <p className="muted">{t('cat.stock.empty')}</p>
              )}
            </div>

            <div className="dl">
              <dt>{t('common.date')}</dt>
              <dd>{date(detail.createdAt, lang)}</dd>
              <dt>{t('common.status')}</dt>
              <dd>{detail.isActive ? t('common.active') : t('common.inactive')}</dd>
            </div>
          </div>
        ) : null}
      </Drawer>

      {/* ---------- create / edit product ---------- */}
      <Drawer
        open={creating || !!editing}
        onClose={() => {
          setCreating(false)
          setEditing(null)
        }}
        title={editing ? t('cat.edit') : t('cat.new')}
        sub={editing ? t('cat.form.edit.sub') : t('cat.form.new.sub')}
        footer={
          <>
            <Button
              onClick={() => {
                setCreating(false)
                setEditing(null)
              }}
            >
              {t('common.cancel')}
            </Button>
            <Button
              variant="primary"
              loading={saveProduct.isPending}
              onClick={() => {
                setFormError(null)
                saveProduct.mutate()
              }}
            >
              {t('common.save')}
            </Button>
          </>
        }
      >
        <div className="form-grid">
          {!editing ? (
            <Field label={t('cat.sku')}>
              <Input
                value={form.sku}
                onChange={(e) => setForm({ ...form, sku: e.target.value })}
                placeholder="STA-1004"
                dir="ltr"
              />
            </Field>
          ) : null}
          <Field label={t('cat.name')} full={!!editing}>
            <Input value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} />
          </Field>
          <Field label={t('cat.category')}>
            <Select value={form.categoryId} onChange={(e) => setForm({ ...form, categoryId: e.target.value })}>
              <option value="">—</option>
              {categories.data?.map((c) => (
                <option key={c.id} value={c.id}>
                  {c.name}
                </option>
              ))}
            </Select>
          </Field>
          <Field label={t('common.price')}>
            <Input
              type="number"
              value={form.unitPrice}
              onChange={(e) => setForm({ ...form, unitPrice: e.target.value })}
              dir="ltr"
            />
          </Field>
          <Field label={t('common.cost')}>
            <Input
              type="number"
              value={form.costPrice}
              onChange={(e) => setForm({ ...form, costPrice: e.target.value })}
              dir="ltr"
            />
          </Field>
          <Field label={t('cat.reorder')}>
            <Input
              type="number"
              value={form.reorderLevel}
              onChange={(e) => setForm({ ...form, reorderLevel: e.target.value })}
              dir="ltr"
            />
          </Field>
          <Field label={t('cat.description')} full>
            <Textarea
              value={form.description}
              onChange={(e) => setForm({ ...form, description: e.target.value })}
            />
          </Field>
          {editing ? (
            <Field label={t('common.status')} full>
              <Select
                value={form.isActive ? '1' : '0'}
                onChange={(e) => setForm({ ...form, isActive: e.target.value === '1' })}
              >
                <option value="1">{t('common.active')}</option>
                <option value="0">{t('common.inactive')}</option>
              </Select>
            </Field>
          ) : null}
        </div>
        {formError ? (
          <div className="notice notice--error" style={{ marginTop: 16 }}>
            <span>{formError}</span>
          </div>
        ) : null}
      </Drawer>

      {/* ---------- create category ---------- */}
      <Drawer
        open={!!categoryForm}
        onClose={() => setCategoryForm(null)}
        title={categoryForm?.id ? t('cat.editCategory') : t('cat.newCategory')}
        footer={
          <>
            <Button onClick={() => setCategoryForm(null)}>{t('common.cancel')}</Button>
            <Button
              variant="primary"
              loading={saveCategory.isPending}
              onClick={() => categoryForm && saveCategory.mutate(categoryForm)}
            >
              {t('common.save')}
            </Button>
          </>
        }
      >
        {categoryForm ? (
          <div className="form-grid">
            <Field label={t('cat.name')} full>
              <Input
                value={categoryForm.name}
                onChange={(e) => setCategoryForm({ ...categoryForm, name: e.target.value })}
              />
            </Field>
            <Field label={t('cat.parent')} full>
              <Select
                value={categoryForm.parentId}
                onChange={(e) => setCategoryForm({ ...categoryForm, parentId: e.target.value })}
              >
                <option value="">{t('cat.noParent')}</option>
                {categories.data
                  ?.filter((c) => c.id !== categoryForm?.id)
                  .map((c) => (
                    <option key={c.id} value={c.id}>
                      {c.name}
                    </option>
                  ))}
              </Select>
            </Field>
          </div>
        ) : null}
      </Drawer>
    </>
  )
}
