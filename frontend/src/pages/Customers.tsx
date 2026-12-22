import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Plus } from 'lucide-react'
import { api, type Paged } from '../lib/api'
import { useAuth } from '../lib/auth'
import { useI18n } from '../lib/i18n'
import { date, num } from '../lib/format'
import type { Customer } from '../lib/types'
import {
  Button,
  Card,
  Drawer,
  EmptyState,
  ErrorState,
  Field,
  Input,
  PageHeader,
  Pager,
  SearchInput,
  SkeletonRows,
  Textarea,
  useToast,
  Bdi,
} from '../ui/primitives'
import { RowActions, useDeleteGuard } from '../ui/delete-guard'

export default function Customers() {
  const { t, lang } = useI18n()
  const { can } = useAuth()
  const toast = useToast()
  const qc = useQueryClient()

  const [page, setPage] = useState(1)
  const [search, setSearch] = useState('')
  const [creating, setCreating] = useState(false)
  const [editing, setEditing] = useState<Customer | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [form, setForm] = useState({ name: '', email: '', phone: '', address: '' })

  const customers = useQuery({
    queryKey: ['customers', page],
    queryFn: () => api.get<Paged<Customer>>('/customers', { page, pageSize: 20, sortBy: 'name' }),
  })

  const visible = useMemo(() => {
    if (!customers.data || !search.trim()) return customers.data
    const q = search.trim().toLowerCase()
    return {
      ...customers.data,
      items: customers.data.items.filter(
        (c) => c.name.toLowerCase().includes(q) || (c.email ?? '').toLowerCase().includes(q),
      ),
    }
  }, [customers.data, search])

  const create = useMutation({
    mutationFn: () => {
      const body = {
        name: form.name.trim(),
        email: form.email.trim() || null,
        phone: form.phone.trim() || null,
        address: form.address.trim() || null,
      }
      if (editing) return api.put(`/customers/${editing.id}`, body)
      return api.post('/customers', body)
    },
    onSuccess: () => {
      toast(editing ? t('cus.updated') : t('cus.created'))
      setCreating(false)
      setEditing(null)
      setForm({ name: '', email: '', phone: '', address: '' })
      qc.invalidateQueries({ queryKey: ['customers'] })
    },
    onError: (e: Error) => setError(e.message),
  })

  const guard = useDeleteGuard({
    path: '/customers',
    invalidate: [['customers']],
    successMessage: t('common.deleted'),
  })

  const openEdit = (c: Customer) => {
    setError(null)
    setForm({ name: c.name, email: c.email ?? '', phone: c.phone ?? '', address: c.address ?? '' })
    setEditing(c)
  }

  const closeForm = () => {
    setCreating(false)
    setEditing(null)
    setError(null)
  }

  return (
    <>
      <PageHeader
        title={t('cus.title')}
        sub={t('cus.sub')}
        actions={
          can('orders.write') ? (
            <Button
              variant="primary"
              onClick={() => {
                setError(null)
                setCreating(true)
              }}
            >
              <Plus /> {t('cus.new')}
            </Button>
          ) : null
        }
      />

      <div className="row" style={{ justifyContent: 'flex-end', marginBottom: 14 }}>
        <SearchInput value={search} onChange={setSearch} placeholder={t('cus.search')} />
      </div>

      <Card flush>
        {customers.isLoading ? (
          <SkeletonRows rows={8} cols={5} />
        ) : customers.isError ? (
          <ErrorState error={customers.error} onRetry={() => customers.refetch()} />
        ) : visible && visible.items.length > 0 ? (
          <>
            <div className="table-wrap">
              <table className="table table--fit">
                <thead>
                  <tr>
                    <th>{t('cus.name')}</th>
                    <th className="col-opt">{t('cus.email')}</th>
                    <th className="col-opt">{t('cus.phone')}</th>
                    <th className="col-opt">{t('cus.address')}</th>
                    <th className="t-num">{t('cus.orders')}</th>
                    <th className="t-num col-date">{t('common.date')}</th>
                    <th className="col-actions" />
                  </tr>
                </thead>
                <tbody>
                  {visible.items.map((c) => (
                    <tr key={c.id}>
                      <td className="t-strong">
                        <Bdi>{c.name}</Bdi>
                        <div
                          className="only-narrow muted"
                          style={{ fontSize: 'var(--fs-2xs)', fontWeight: 400, marginTop: 2 }}
                        >
                          <Bdi>{c.email ?? '—'}</Bdi>
                          {c.phone ? (
                            <span className="num">
                              {' · '}
                              <Bdi>{c.phone}</Bdi>
                            </span>
                          ) : null}
                          {c.address ? <div>{c.address}</div> : null}
                        </div>
                        {can('orders.write') ? (
                          <div className="only-narrow" style={{ marginTop: 4 }}>
                            <RowActions
                              onEdit={() => openEdit(c)}
                              onDelete={() => guard.request({ id: c.id, name: c.name })}
                              editLabel={t('common.edit')}
                              deleteLabel={t('common.delete')}
                            />
                          </div>
                        ) : null}
                      </td>
                      <td className="muted col-opt" dir="ltr" style={{ textAlign: 'start' }}>
                        {c.email ?? '—'}
                      </td>
                      <td className="muted num col-opt" dir="ltr" style={{ textAlign: 'start' }}>
                        {c.phone ?? '—'}
                      </td>
                      <td className="muted col-opt">{c.address ?? '—'}</td>
                      <td className="t-num">{num(c.orderCount)}</td>
                      <td className="t-num muted col-date">{date(c.createdAt, lang)}</td>
                      <td className="t-actions col-actions">
                        {can('orders.write') ? (
                          <RowActions
                            onEdit={() => openEdit(c)}
                            onDelete={() => guard.request({ id: c.id, name: c.name })}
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
          <EmptyState />
        )}
      </Card>

      <Drawer
        open={creating || !!editing}
        onClose={closeForm}
        title={editing ? t('cus.edit') : t('cus.new')}
        sub={editing?.name}
        footer={
          <>
            <Button onClick={closeForm}>{t('common.cancel')}</Button>
            <Button
              variant="primary"
              loading={create.isPending}
              disabled={!form.name.trim()}
              onClick={() => {
                setError(null)
                create.mutate()
              }}
            >
              {t('common.save')}
            </Button>
          </>
        }
      >
        <div className="form-grid">
          <Field label={t('cus.name')} full>
            <Input value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} />
          </Field>
          <Field label={t('cus.email')}>
            <Input dir="ltr" value={form.email} onChange={(e) => setForm({ ...form, email: e.target.value })} />
          </Field>
          <Field label={t('cus.phone')}>
            <Input dir="ltr" value={form.phone} onChange={(e) => setForm({ ...form, phone: e.target.value })} />
          </Field>
          <Field label={t('cus.address')} full>
            <Textarea value={form.address} onChange={(e) => setForm({ ...form, address: e.target.value })} />
          </Field>
        </div>
        {error ? (
          <div className="notice notice--error" style={{ marginTop: 12 }}>
            <span>{error}</span>
          </div>
        ) : null}
      </Drawer>

      {guard.dialog}
    </>
  )
}
