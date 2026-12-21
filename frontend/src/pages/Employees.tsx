import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Plus } from 'lucide-react'
import { api, type Paged } from '../lib/api'
import { useAuth } from '../lib/auth'
import { useEnumLabel, useI18n } from '../lib/i18n'
import { date, money } from '../lib/format'
import type { Branch, Employee, User } from '../lib/types'
import {
  Button,
  Card,
  Drawer,
  EmptyState,
  ErrorState,
  Field,
  Input,
  PageHeader,
  Pill,
  Select,
  SkeletonRows,
  useToast,
  Bdi,
} from '../ui/primitives'
import { RowActions, useDeleteGuard } from '../ui/delete-guard'

export default function Employees() {
  const { t, lang } = useI18n()
  const label = useEnumLabel()
  const { can } = useAuth()
  const toast = useToast()
  const qc = useQueryClient()

  const [creating, setCreating] = useState(false)
  const [editing, setEditing] = useState<Employee | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [form, setForm] = useState({
    employeeNumber: '',
    fullName: '',
    branchId: '',
    userId: '',
    position: '',
    hireDate: new Date().toISOString().slice(0, 10),
    salary: '',
    isActive: true,
  })

  const employees = useQuery({
    queryKey: ['employees'],
    queryFn: () => api.get<Paged<Employee>>('/employees', { pageSize: 100, sortBy: 'fullName' }),
  })

  const branches = useQuery({
    queryKey: ['branches', 'all'],
    queryFn: () => api.get<Paged<Branch>>('/branches', { pageSize: 100 }),
    enabled: creating || !!editing,
  })

  const users = useQuery({
    queryKey: ['users', 'all'],
    queryFn: () => api.get<Paged<User>>('/users', { pageSize: 100 }),
    enabled: (creating || !!editing) && can('users.read'),
  })

  const create = useMutation({
    mutationFn: () => {
      const body = {
        fullName: form.fullName.trim(),
        branchId: form.branchId,
        userId: form.userId || null,
        position: form.position.trim(),
        hireDate: new Date(form.hireDate).toISOString(),
        salary: Number(form.salary) || 0,
      }
      if (editing) return api.put(`/employees/${editing.id}`, { ...body, isActive: form.isActive })
      return api.post('/employees', { ...body, employeeNumber: form.employeeNumber.trim() })
    },
    onSuccess: () => {
      toast(editing ? t('emp.updated') : t('emp.created'))
      setCreating(false)
      setEditing(null)
      qc.invalidateQueries({ queryKey: ['employees'] })
    },
    onError: (e: Error) => setError(e.message),
  })

  const guard = useDeleteGuard({
    path: '/employees',
    invalidate: [['employees']],
    successMessage: t('common.deleted'),
  })

  const openEdit = (e: Employee) => {
    setError(null)
    setForm({
      employeeNumber: e.employeeNumber,
      fullName: e.fullName,
      branchId: e.branchId,
      userId: e.userId ?? '',
      position: e.position,
      hireDate: e.hireDate.slice(0, 10),
      salary: String(e.salary),
      isActive: e.isActive,
    })
    setEditing(e)
  }

  const closeForm = () => {
    setCreating(false)
    setEditing(null)
    setError(null)
  }

  return (
    <>
      <PageHeader
        title={t('emp.title')}
        sub={t('emp.sub')}
        actions={
          can('employees.write') ? (
            <Button
              variant="primary"
              onClick={() => {
                setError(null)
                setForm({
                  employeeNumber: '',
                  fullName: '',
                  branchId: branches.data?.items[0]?.id ?? '',
                  userId: '',
                  position: '',
                  hireDate: new Date().toISOString().slice(0, 10),
                  salary: '',
                  isActive: true,
                })
                setEditing(null)
                setCreating(true)
              }}
            >
              <Plus /> {t('emp.new')}
            </Button>
          ) : null
        }
      />

      <Card flush>
        {employees.isLoading ? (
          <SkeletonRows rows={5} cols={6} />
        ) : employees.isError ? (
          <ErrorState error={employees.error} onRetry={() => employees.refetch()} />
        ) : employees.data && employees.data.items.length > 0 ? (
          <div className="table-wrap">
            <table className="table table--fit">
              <thead>
                <tr>
                  <th className="col-opt">{t('emp.number')}</th>
                  <th>{t('emp.name')}</th>
                  <th className="col-opt">{t('common.branch')}</th>
                  <th className="col-opt">{t('emp.position')}</th>
                  <th className="t-num">{t('emp.salary')}</th>
                  <th className="t-num col-date">{t('emp.hireDate')}</th>
                  <th>{t('emp.account')}</th>
                  <th className="col-actions" />
                </tr>
              </thead>
              <tbody>
                {employees.data.items.map((e) => (
                  <tr key={e.id}>
                    <td className="mono t-strong col-opt">{e.employeeNumber}</td>
                    <td className="t-strong">
                      <Bdi>{e.fullName}</Bdi>
                      <div
                        className="only-narrow muted"
                        style={{ fontSize: 'var(--fs-2xs)', fontWeight: 400, marginTop: 2 }}
                      >
                        <span className="mono">{e.employeeNumber}</span>
                        <div>
                          <Bdi>{e.branchName}</Bdi> · <Bdi>{label(e.position)}</Bdi>
                        </div>
                        {can('employees.write') ? (
                          <div className="only-narrow" style={{ marginTop: 4 }}>
                            <RowActions
                              onEdit={() => openEdit(e)}
                              onDelete={() => guard.request({ id: e.id, name: e.fullName })}
                              editLabel={t('common.edit')}
                              deleteLabel={t('common.delete')}
                            />
                          </div>
                        ) : null}
                      </div>
                    </td>
                    <td className="muted col-opt">{e.branchName}</td>
                    <td className="col-opt">{label(e.position)}</td>
                    <td className="t-num">{money(e.salary, lang)}</td>
                    <td className="t-num muted col-date">{date(e.hireDate, lang)}</td>
                    <td>
                      {e.userId ? (
                        <Pill tone="sage">{lang === 'ar' ? 'مرتبط' : 'Linked'}</Pill>
                      ) : (
                        <span className="muted" style={{ fontSize: 'var(--fs-2xs)' }}>
                          {t('emp.none')}
                        </span>
                      )}
                    </td>
                    <td className="t-actions col-actions">
                      {can('employees.write') ? (
                        <RowActions
                          onEdit={() => openEdit(e)}
                          onDelete={() => guard.request({ id: e.id, name: e.fullName })}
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

      <Drawer
        open={creating || !!editing}
        onClose={closeForm}
        title={editing ? t('emp.edit') : t('emp.new')}
        sub={editing ? `${editing.employeeNumber} · ${editing.fullName}` : undefined}
        footer={
          <>
            <Button onClick={closeForm}>{t('common.cancel')}</Button>
            <Button
              variant="primary"
              loading={create.isPending}
              disabled={!form.fullName.trim() || !form.branchId || (!editing && !form.employeeNumber.trim())}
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
          <Field label={t('emp.number')} hint={editing ? (lang === 'ar' ? 'لا يتغيّر' : 'Fixed') : undefined}>
            <Input
              dir="ltr"
              value={form.employeeNumber}
              onChange={(e) => setForm({ ...form, employeeNumber: e.target.value })}
              placeholder="EMP-004"
              disabled={!!editing}
            />
          </Field>
          <Field label={t('emp.name')}>
            <Input value={form.fullName} onChange={(e) => setForm({ ...form, fullName: e.target.value })} />
          </Field>
          <Field label={t('common.branch')}>
            <Select value={form.branchId} onChange={(e) => setForm({ ...form, branchId: e.target.value })}>
              <option value="">—</option>
              {branches.data?.items.map((b) => (
                <option key={b.id} value={b.id}>
                  {b.name}
                </option>
              ))}
            </Select>
          </Field>
          <Field label={t('emp.position')}>
            <Input value={form.position} onChange={(e) => setForm({ ...form, position: e.target.value })} />
          </Field>
          <Field label={t('emp.hireDate')}>
            <Input
              type="date"
              dir="ltr"
              value={form.hireDate}
              onChange={(e) => setForm({ ...form, hireDate: e.target.value })}
            />
          </Field>
          <Field label={t('emp.salary')}>
            <Input
              type="number"
              dir="ltr"
              value={form.salary}
              onChange={(e) => setForm({ ...form, salary: e.target.value })}
            />
          </Field>
          <Field label={t('emp.account')} full hint={lang === 'ar' ? 'اختياري' : 'Optional'}>
            <Select value={form.userId} onChange={(e) => setForm({ ...form, userId: e.target.value })}>
              <option value="">{t('emp.none')}</option>
              {users.data?.items.map((u) => (
                <option key={u.id} value={u.id}>
                  {u.fullName} · {u.email}
                </option>
              ))}
            </Select>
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
