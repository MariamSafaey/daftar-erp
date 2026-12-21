import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ShieldCheck } from 'lucide-react'
import { api } from '../lib/api'
import { useAuth } from '../lib/auth'
import { useEnumLabel, useI18n } from '../lib/i18n'
import type { Permission, Role } from '../lib/types'
import {
  Button,
  Card,
  Drawer,
  EmptyState,
  ErrorState,
  PageHeader,
  Pill,
  SkeletonRows,
  useToast,
} from '../ui/primitives'
import { useDeleteGuard } from '../ui/delete-guard'

export default function Roles() {
  const { t, lang } = useI18n()
  const { can } = useAuth()
  const toast = useToast()
  const label = useEnumLabel()
  const qc = useQueryClient()

  const [editing, setEditing] = useState<Role | null>(null)
  const [selected, setSelected] = useState<string[]>([])
  const [error, setError] = useState<string | null>(null)

  const roles = useQuery({ queryKey: ['roles'], queryFn: () => api.get<Role[]>('/roles') })
  const permissions = useQuery({
    queryKey: ['permissions'],
    queryFn: () => api.get<Permission[]>('/permissions'),
  })

  const grouped = useMemo(() => {
    const map = new Map<string, Permission[]>()
    permissions.data?.forEach((p) => {
      const list = map.get(p.group) ?? []
      list.push(p)
      map.set(p.group, list)
    })
    return [...map.entries()]
  }, [permissions.data])

  const save = useMutation({
    mutationFn: () => api.put(`/roles/${editing!.id}/permissions`, { permissions: selected }),
    onSuccess: () => {
      toast(t('rol.saved'))
      setEditing(null)
      qc.invalidateQueries({ queryKey: ['roles'] })
    },
    onError: (e: Error) => setError(e.message),
  })

  const guard = useDeleteGuard({
    path: '/roles',
    invalidate: [['roles'], ['users']],
    successMessage: t('roles.deleted'),
  })

  const canWrite = can('roles.write')

  return (
    <>
      <PageHeader title={t('rol.title')} sub={t('rol.sub')} />

      {roles.isLoading ? (
        <Card>
          <SkeletonRows rows={6} cols={3} />
        </Card>
      ) : roles.isError ? (
        <Card>
          <ErrorState error={roles.error} onRetry={() => roles.refetch()} />
        </Card>
      ) : roles.data && roles.data.length > 0 ? (
        <div
          style={{
            display: 'grid',
            gridTemplateColumns: 'repeat(auto-fill, minmax(300px, 1fr))',
            gap: 16,
          }}
        >
          {roles.data.map((r) => (
            <Card
              key={r.id}
              title={label(r.name)}
              sub={
                r.isSystemRole
                  ? t(`rol.desc.${r.name}` as never)
                  : (r.description ?? undefined)
              }
              action={
                r.isSystemRole ? (
                  <Pill tone="neutral">{t('rol.system')}</Pill>
                ) : (
                  <Pill tone="brass">{lang === 'ar' ? 'مخصّص' : 'Custom'}</Pill>
                )
              }
            >
              <div className="row gap-2" style={{ marginBottom: 12 }}>
                <ShieldCheck size={14} style={{ color: 'var(--lime-600)' }} />
                <span className="num" style={{ fontSize: 'var(--fs-sm)' }}>
                  {r.permissions.length} {t('usr.permissions')}
                </span>
              </div>
              <div className="row gap-1" style={{ flexWrap: 'wrap', marginBottom: 14 }}>
                {r.permissions.slice(0, 6).map((p) => (
                  <span key={p} className="muted" style={{ fontSize: 'var(--fs-2xs)' }}>
                    {label(p)}
                  </span>
                ))}
                {r.permissions.length > 6 ? (
                  <span className="muted" style={{ fontSize: 'var(--fs-2xs)' }}>
                    +{r.permissions.length - 6}
                  </span>
                ) : null}
              </div>
              {canWrite ? (
                <div className="row gap-2">
                  <Button
                    size="sm"
                    onClick={() => {
                      setError(null)
                      setEditing(r)
                      setSelected(r.permissions)
                    }}
                  >
                    {t('rol.permissions')}
                  </Button>
                  {r.isSystemRole ? null : (
                    <Button
                      size="sm"
                      variant="danger"
                      onClick={() => guard.request({ id: r.id, name: label(r.name) })}
                    >
                      {t('common.delete')}
                    </Button>
                  )}
                </div>
              ) : null}
            </Card>
          ))}
        </div>
      ) : (
        <Card>
          <EmptyState />
        </Card>
      )}

      {guard.dialog}

      <Drawer
        open={!!editing}
        onClose={() => setEditing(null)}
        title={editing ? label(editing.name) : ''}
        sub={editing?.description ?? undefined}
        width={620}
        footer={
          <>
            <Button onClick={() => setEditing(null)}>{t('common.cancel')}</Button>
            <Button
              variant="primary"
              loading={save.isPending}
              onClick={() => {
                setError(null)
                save.mutate()
              }}
            >
              {t('rol.save')}
            </Button>
          </>
        }
      >
        <div className="stack gap-6">
          {grouped.map(([group, list]) => (
            <div key={group}>
              <div className="row" style={{ justifyContent: 'space-between', marginBottom: 8 }}>
                <span className="eyebrow">{group}</span>
                <button
                  className="linkish"
                  style={{ fontSize: 'var(--fs-2xs)' }}
                  onClick={() =>
                    setSelected((prev) => {
                      const codes = list.map((p) => p.code)
                      const allIn = codes.every((c) => prev.includes(c))
                      return allIn ? prev.filter((c) => !codes.includes(c)) : [...new Set([...prev, ...codes])]
                    })
                  }
                >
                  {list.every((p) => selected.includes(p.code))
                    ? lang === 'ar'
                      ? 'إلغاء الكل'
                      : 'Clear'
                    : lang === 'ar'
                      ? 'تحديد الكل'
                      : 'Select all'}
                </button>
              </div>
              <div className="stack gap-1">
                {list.map((p) => (
                  <label
                    key={p.code}
                    className="row gap-3"
                    style={{ padding: '7px 10px', border: '1px solid var(--line)', borderRadius: 3 }}
                  >
                    <input
                      type="checkbox"
                      checked={selected.includes(p.code)}
                      onChange={(e) =>
                        setSelected((prev) =>
                          e.target.checked ? [...prev, p.code] : prev.filter((c) => c !== p.code),
                        )
                      }
                    />
                    <span className="mono" style={{ fontSize: 'var(--fs-xs)', minWidth: 140 }}>
                      {p.code}
                    </span>
                    <span className="muted" style={{ fontSize: 'var(--fs-xs)' }}>
                      {p.description}
                    </span>
                  </label>
                ))}
              </div>
            </div>
          ))}
        </div>
        {error ? (
          <div className="notice notice--error" style={{ marginTop: 12 }}>
            <span>{error}</span>
          </div>
        ) : null}
      </Drawer>
    </>
  )
}
