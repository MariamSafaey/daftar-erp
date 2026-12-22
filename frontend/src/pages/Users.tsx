import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Lock, Plus, Unlock } from 'lucide-react'
import { api, type Paged } from '../lib/api'
import { useAuth } from '../lib/auth'
import { enumLabelFor, useI18n } from '../lib/i18n'
import { dateTime, initials, relative } from '../lib/format'
import type { Role, User } from '../lib/types'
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
  Pill,
  SearchInput,
  Select,
  SkeletonRows,
  useToast,
  Bdi,
} from '../ui/primitives'
import { RowActions, useDeleteGuard } from '../ui/delete-guard'

export default function Users() {
  const { t, lang } = useI18n()
  // A role with no Arabic label reads as a custom role, never as its raw
  // English name in an Arabic interface.
  const label = (value: string) => enumLabelFor(value, lang) ?? (lang === 'ar' ? t('rol.other') : value)
  const { can, user: me } = useAuth()
  const toast = useToast()
  const qc = useQueryClient()

  const [page, setPage] = useState(1)
  const [search, setSearch] = useState('')
  const [creating, setCreating] = useState(false)
  const [editing, setEditing] = useState<User | null>(null)
  const [rolesFor, setRolesFor] = useState<User | null>(null)
  const [selectedRoles, setSelectedRoles] = useState<string[]>([])
  const [error, setError] = useState<string | null>(null)
  const [form, setForm] = useState({
    email: '',
    fullName: '',
    password: '',
    phoneNumber: '',
    role: 'SalesAgent',
    isActive: true,
  })

  const users = useQuery({
    queryKey: ['users', page],
    queryFn: () => api.get<Paged<User>>('/users', { page, pageSize: 20, sortBy: 'fullName' }),
  })

  const roles = useQuery({
    queryKey: ['roles'],
    queryFn: () => api.get<Role[]>('/roles'),
  })

  const visible = useMemo(() => {
    if (!users.data || !search.trim()) return users.data
    const q = search.trim().toLowerCase()
    return {
      ...users.data,
      items: users.data.items.filter(
        (u) => u.fullName.toLowerCase().includes(q) || u.email.toLowerCase().includes(q),
      ),
    }
  }, [users.data, search])

  const create = useMutation({
    mutationFn: () => {
      if (editing)
        return api.put(`/users/${editing.id}`, {
          fullName: form.fullName.trim(),
          phoneNumber: form.phoneNumber.trim() || null,
          isActive: form.isActive,
        })
      return api.post('/users', {
        email: form.email.trim(),
        password: form.password,
        fullName: form.fullName.trim(),
        phoneNumber: form.phoneNumber.trim() || null,
        roles: form.role ? [form.role] : [],
      })
    },
    onSuccess: () => {
      toast(editing ? t('usr.updated') : t('usr.created'))
      setCreating(false)
      setEditing(null)
      setForm({ email: '', fullName: '', password: '', phoneNumber: '', role: 'SalesAgent', isActive: true })
      qc.invalidateQueries({ queryKey: ['users'] })
    },
    onError: (e: Error) => setError(e.message),
  })

  const guard = useDeleteGuard({
    path: '/users',
    invalidate: [['users'], ['employees']],
    successMessage: t('common.deleted'),
  })

  const openEdit = (u: User) => {
    setError(null)
    setForm({
      email: u.email,
      fullName: u.fullName,
      password: '',
      phoneNumber: u.phoneNumber ?? '',
      role: 'SalesAgent',
      isActive: u.isActive,
    })
    setEditing(u)
  }

  const closeForm = () => {
    setCreating(false)
    setEditing(null)
    setError(null)
  }

  const setRoles = useMutation({
    mutationFn: () => api.post(`/users/${rolesFor!.id}/roles`, { roles: selectedRoles }),
    onSuccess: () => {
      toast(t('common.saved'))
      setRolesFor(null)
      qc.invalidateQueries({ queryKey: ['users'] })
    },
    onError: (e: Error) => setError(e.message),
  })

  const toggleLock = useMutation({
    mutationFn: (u: User) => api.post(`/users/${u.id}/${u.isLockedOut ? 'unlock' : 'lock'}`),
    onSuccess: () => {
      toast(t('common.saved'))
      qc.invalidateQueries({ queryKey: ['users'] })
    },
    onError: (e: Error) => toast(e.message, 'error'),
  })

  const canWrite = can('users.write')

  return (
    <>
      <PageHeader
        title={t('usr.title')}
        sub={t('usr.sub')}
        actions={
          canWrite ? (
            <Button
              variant="primary"
              onClick={() => {
                setError(null)
                setCreating(true)
              }}
            >
              <Plus /> {t('usr.new')}
            </Button>
          ) : null
        }
      />

      <div className="row" style={{ justifyContent: 'flex-end', marginBottom: 14 }}>
        <SearchInput value={search} onChange={setSearch} placeholder={t('usr.search')} />
      </div>

      <Card flush>
        {users.isLoading ? (
          <SkeletonRows rows={6} cols={5} />
        ) : users.isError ? (
          <ErrorState error={users.error} onRetry={() => users.refetch()} />
        ) : visible && visible.items.length > 0 ? (
          <>
            <div className="table-wrap">
              <table className="table table--fit">
                <thead>
                  <tr>
                    <th>{t('usr.name')}</th>
                    <th className="col-opt">{t('usr.email')}</th>
                    <th className="col-opt">{t('usr.roles')}</th>
                    <th>{t('common.status')}</th>
                    <th className="t-num col-date">{t('usr.lastLogin')}</th>
                    <th className="col-actions" />
                  </tr>
                </thead>
                <tbody>
                  {visible.items.map((u) => (
                    <tr key={u.id}>
                      <td>
                        <div className="row gap-2">
                          <span className="avatar">{initials(u.fullName)}</span>
                          <span className="t-strong"><Bdi>{u.fullName}</Bdi></span>
                        </div>
                        <div
                          className="only-narrow muted"
                          style={{ fontSize: 'var(--fs-2xs)', marginTop: 2 }}
                        >
                          <Bdi>{u.email}</Bdi>
                          {u.roles.length > 0 ? <div>{u.roles.map((r) => label(r)).join(' · ')}</div> : null}
                          {canWrite ? (
                            <div style={{ marginTop: 4 }}>
                              <RowActions
                                onEdit={() => openEdit(u)}
                                onDelete={
                                  u.id === me?.id
                                    ? undefined
                                    : () => guard.request({ id: u.id, name: u.fullName })
                                }
                                editLabel={t('common.edit')}
                                deleteLabel={t('common.delete')}
                              />
                            </div>
                          ) : null}
                        </div>
                      </td>
                      <td className="mono muted col-opt" dir="ltr" style={{ textAlign: 'start' }}>
                        {u.email}
                      </td>
                      <td className="col-opt">
                        <div className="row gap-1" style={{ flexWrap: 'wrap' }}>
                          {u.roles.length > 0 ? (
                            u.roles.map((r) => (
                              <Pill key={r} tone="steel">
                                {label(r)}
                              </Pill>
                            ))
                          ) : (
                            <span className="muted">—</span>
                          )}
                        </div>
                      </td>
                      <td>
                        {u.isLockedOut ? (
                          <Pill tone="clay">{t('usr.locked')}</Pill>
                        ) : u.isActive ? (
                          <Pill tone="sage">{t('usr.active')}</Pill>
                        ) : (
                          <Pill tone="neutral">{t('usr.disabled')}</Pill>
                        )}
                      </td>
                      <td className="t-num muted col-date">
                        {u.lastLoginAtUtc ? relative(u.lastLoginAtUtc, lang) : t('usr.never')}
                      </td>
                      <td className="t-actions col-actions">
                        {canWrite ? (
                          <div className="row gap-1" style={{ justifyContent: 'flex-end' }}>
                            <RowActions
                              onEdit={() => openEdit(u)}
                              onDelete={
                                u.id === me?.id
                                  ? undefined
                                  : () => guard.request({ id: u.id, name: u.fullName })
                              }
                              editLabel={t('common.edit')}
                              deleteLabel={t('common.delete')}
                            />
                            <Button
                              size="sm"
                              variant="ghost"
                              onClick={() => {
                                setError(null)
                                setRolesFor(u)
                                setSelectedRoles(u.roles)
                              }}
                            >
                              {t('usr.roles')}
                            </Button>
                            {u.id !== me?.id ? (
                              <Button
                                size="sm"
                                variant="ghost"
                                onClick={() => toggleLock.mutate(u)}
                                loading={toggleLock.isPending}
                              >
                                {u.isLockedOut ? <Unlock /> : <Lock />}
                              </Button>
                            ) : null}
                          </div>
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
        title={editing ? t('usr.edit') : t('usr.new')}
        sub={editing?.email}
        footer={
          <>
            <Button onClick={closeForm}>{t('common.cancel')}</Button>
            <Button
              variant="primary"
              loading={create.isPending}
              disabled={
                !form.fullName.trim() ||
                (editing ? false : !form.email.trim() || form.password.length < 8)
              }
              onClick={() => {
                setError(null)
                create.mutate()
              }}
            >
              {editing ? t('common.save') : t('common.create')}
            </Button>
          </>
        }
      >
        <div className="form-grid">
          <Field label={t('usr.name')} full>
            <Input value={form.fullName} onChange={(e) => setForm({ ...form, fullName: e.target.value })} />
          </Field>
          <Field label={t('usr.email')} hint={editing ? (lang === 'ar' ? 'لا يتغيّر' : 'Fixed') : undefined}>
            <Input
              dir="ltr"
              value={form.email}
              onChange={(e) => setForm({ ...form, email: e.target.value })}
              disabled={!!editing}
            />
          </Field>
          <Field label={t('cus.phone')}>
            <Input
              dir="ltr"
              value={form.phoneNumber}
              onChange={(e) => setForm({ ...form, phoneNumber: e.target.value })}
            />
          </Field>
          {editing ? (
            <Field label={t('common.status')}>
              <Select
                value={form.isActive ? '1' : '0'}
                onChange={(e) => setForm({ ...form, isActive: e.target.value === '1' })}
              >
                <option value="1">{t('common.active')}</option>
                <option value="0">{t('common.inactive')}</option>
              </Select>
            </Field>
          ) : (
            <>
              <Field
                label={t('usr.password')}
                hint={lang === 'ar' ? '8 أحرف على الأقل' : 'At least 8 characters'}
              >
                <Input
                  type="password"
                  dir="ltr"
                  value={form.password}
                  onChange={(e) => setForm({ ...form, password: e.target.value })}
                />
              </Field>
              <Field label={t('usr.roles')}>
                <Select value={form.role} onChange={(e) => setForm({ ...form, role: e.target.value })}>
                  {roles.data?.map((r) => (
                    <option key={r.id} value={r.name}>
                      {r.name}
                    </option>
                  ))}
                </Select>
              </Field>
            </>
          )}
        </div>
        {error ? (
          <div className="notice notice--error" style={{ marginTop: 12 }}>
            <span>{error}</span>
          </div>
        ) : null}
      </Drawer>

      <Drawer
        open={!!rolesFor}
        onClose={() => setRolesFor(null)}
        title={rolesFor?.fullName ?? ''}
        sub={rolesFor?.email}
        footer={
          <>
            <Button onClick={() => setRolesFor(null)}>{t('common.cancel')}</Button>
            <Button
              variant="primary"
              loading={setRoles.isPending}
              onClick={() => {
                setError(null)
                setRoles.mutate()
              }}
            >
              {t('common.save')}
            </Button>
          </>
        }
      >
        <div className="stack gap-2">
          {roles.data?.map((r) => (
            <label
              key={r.id}
              className="row gap-3"
              style={{
                padding: '10px 12px',
                border: '1px solid var(--line)',
                borderRadius: 4,
                cursor: 'pointer',
              }}
            >
              <input
                type="checkbox"
                checked={selectedRoles.includes(r.name)}
                onChange={(e) =>
                  setSelectedRoles((prev) =>
                    e.target.checked ? [...prev, r.name] : prev.filter((x) => x !== r.name),
                  )
                }
              />
              <div>
                <div style={{ fontWeight: 500 }}>{r.name}</div>
                <div className="muted" style={{ fontSize: 'var(--fs-2xs)' }}>
                  {r.description ?? `${r.permissions.length} ${t('usr.permissions')}`}
                </div>
              </div>
            </label>
          ))}
        </div>
        {rolesFor?.lastLoginAtUtc ? (
          <p className="muted" style={{ marginTop: 16, fontSize: 'var(--fs-xs)' }}>
            {t('usr.lastLogin')}: {dateTime(rolesFor.lastLoginAtUtc, lang)}
          </p>
        ) : null}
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
