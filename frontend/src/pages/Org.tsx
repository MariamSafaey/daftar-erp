import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Plus } from 'lucide-react'
import { api, type Paged } from '../lib/api'
import { useAuth } from '../lib/auth'
import { useI18n } from '../lib/i18n'
import { num } from '../lib/format'
import type { Branch, Warehouse } from '../lib/types'
import {
  Bdi,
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
  Tabs,
  useToast,
} from '../ui/primitives'
import { RowActions, useDeleteGuard } from '../ui/delete-guard'
import { BranchMap, branchPoint } from '../ui/branch-map'

type Tab = 'branches' | 'warehouses'

export default function Org() {
  const { t, lang } = useI18n()
  const { can } = useAuth()
  const toast = useToast()
  const qc = useQueryClient()

  const [tab, setTab] = useState<Tab>('branches')
  const [pickedBranch, setPickedBranch] = useState<string | null>(null)
  const [branchForm, setBranchForm] = useState<{
    code: string
    name: string
    address: string
    phone: string
    isActive: boolean
  } | null>(null)
  const [editingBranch, setEditingBranch] = useState<Branch | null>(null)
  const [warehouseForm, setWarehouseForm] = useState<{
    code: string
    name: string
    branchId: string
    isActive: boolean
  } | null>(null)
  const [editingWarehouse, setEditingWarehouse] = useState<Warehouse | null>(null)
  const [error, setError] = useState<string | null>(null)

  const branches = useQuery({
    queryKey: ['branches', 'all'],
    queryFn: () => api.get<Paged<Branch>>('/branches', { pageSize: 100 }),
  })

  const warehouses = useQuery({
    queryKey: ['warehouses', 'all'],
    queryFn: () => api.get<Paged<Warehouse>>('/warehouses', { pageSize: 100 }),
  })

  const createBranch = useMutation({
    mutationFn: () => {
      const body = {
        name: branchForm!.name.trim(),
        address: branchForm!.address.trim() || null,
        phone: branchForm!.phone.trim() || null,
      }
      if (editingBranch)
        return api.put(`/branches/${editingBranch.id}`, { ...body, isActive: branchForm!.isActive })
      return api.post('/branches', { ...body, code: branchForm!.code.trim() })
    },
    onSuccess: () => {
      toast(editingBranch ? t('org.updated') : t('org.created'))
      setBranchForm(null)
      setEditingBranch(null)
      qc.invalidateQueries({ queryKey: ['branches'] })
      qc.invalidateQueries({ queryKey: ['warehouses'] })
    },
    onError: (e: Error) => setError(e.message),
  })

  const branchGuard = useDeleteGuard({
    path: '/branches',
    invalidate: [['branches'], ['warehouses']],
    successMessage: t('org.deleted'),
  })

  const warehouseGuard = useDeleteGuard({
    path: '/warehouses',
    invalidate: [['warehouses'], ['stock'], ['reports']],
    successMessage: t('org.deleted'),
  })

  const openBranchEdit = (b: Branch) => {
    setError(null)
    setBranchForm({ code: b.code, name: b.name, address: b.address ?? '', phone: b.phone ?? '', isActive: b.isActive })
    setEditingBranch(b)
  }

  const openWarehouseEdit = (w: Warehouse) => {
    setError(null)
    setWarehouseForm({ code: w.code, name: w.name, branchId: w.branchId, isActive: w.isActive })
    setEditingWarehouse(w)
  }

  const createWarehouse = useMutation({
    mutationFn: () => {
      const body = { name: warehouseForm!.name.trim(), branchId: warehouseForm!.branchId }
      if (editingWarehouse)
        return api.put(`/warehouses/${editingWarehouse.id}`, { ...body, isActive: warehouseForm!.isActive })
      return api.post('/warehouses', { ...body, code: warehouseForm!.code.trim() })
    },
    onSuccess: () => {
      toast(editingWarehouse ? t('org.updated') : t('org.created'))
      setWarehouseForm(null)
      setEditingWarehouse(null)
      qc.invalidateQueries({ queryKey: ['warehouses'] })
    },
    onError: (e: Error) => setError(e.message),
  })

  return (
    <>
      <PageHeader
        title={t('org.title')}
        sub={t('org.sub')}
        actions={
          <>
            {can('branches.write') ? (
              <Button
                onClick={() => {
                  setError(null)
                  setEditingBranch(null)
                  setBranchForm({ code: '', name: '', address: '', phone: '', isActive: true })
                }}
              >
                <Plus /> {t('org.newBranch')}
              </Button>
            ) : null}
            {can('warehouses.write') ? (
              <Button
                variant="primary"
                onClick={() => {
                  setError(null)
                  setEditingWarehouse(null)
                  setWarehouseForm({
                    code: '',
                    name: '',
                    branchId: branches.data?.items[0]?.id ?? '',
                    isActive: true,
                  })
                }}
              >
                <Plus /> {t('org.newWarehouse')}
              </Button>
            ) : null}
          </>
        }
      />

      <div className="row" style={{ marginBottom: 16 }}>
        <Tabs
          tabs={[
            { id: 'branches' as Tab, label: t('org.tab.branches'), count: branches.data?.totalCount },
            { id: 'warehouses' as Tab, label: t('org.tab.warehouses'), count: warehouses.data?.totalCount },
          ]}
          value={tab}
          onChange={setTab}
        />
      </div>

      {tab === 'branches' ? (
        branches.isLoading ? (
          <Card>
            <SkeletonRows rows={4} cols={5} />
          </Card>
        ) : branches.isError ? (
          <Card>
            <ErrorState error={branches.error} onRetry={() => branches.refetch()} />
          </Card>
        ) : branches.data && branches.data.items.length > 0 ? (
          <>
            <Card
              title={lang === 'ar' ? 'مواقع الفروع' : 'Branch locations'}
              sub={
                lang === 'ar'
                  ? 'اضغط على العلامة لقراءة الفرع، أو اقرأه من البطاقات تحتها'
                  : 'Tap a marker to read the branch, or read it from the cards below'
              }
              flush
            >
              <div style={{ padding: 14 }}>
                <BranchMap
                  branches={branches.data.items}
                  selectedId={pickedBranch}
                  onSelect={setPickedBranch}
                  emptyLabel={
                    lang === 'ar'
                      ? 'لا توجد إحداثيات مسجّلة لأي فرع بعد — تُعرض المواقع هنا بمجرد إضافتها.'
                      : 'No branch has coordinates yet — locations appear here once they are added.'
                  }
                />
              </div>
            </Card>

            <div className="branch-grid">
              {branches.data.items.map((b) => {
                const point = branchPoint(b)
                return (
                  <article
                    key={b.id}
                    className={`branch-card${pickedBranch === b.id ? ' branch-card--on' : ''}`}
                    onClick={() => setPickedBranch(b.id)}
                  >
                    <header className="branch-card__head">
                      <div>
                        <h3 className="branch-card__name">
                          <Bdi>{b.name}</Bdi>
                        </h3>
                        <div className="branch-card__code mono">{b.code}</div>
                      </div>
                      <Pill tone={b.isActive ? 'sage' : 'neutral'}>
                        {b.isActive ? t('common.active') : t('common.inactive')}
                      </Pill>
                    </header>
                    <dl className="branch-card__facts">
                      <dt>{t('org.address')}</dt>
                      <dd>{b.profile?.address ? <Bdi>{b.profile.address}</Bdi> : '—'}</dd>
                      <dt>{t('org.phone')}</dt>
                      <dd className="num">{b.profile?.phone ? <Bdi>{b.profile.phone}</Bdi> : '—'}</dd>
                      <dt>{lang === 'ar' ? 'ساعات العمل' : 'Working hours'}</dt>
                      <dd>{b.profile?.workingHours ? <Bdi>{b.profile.workingHours}</Bdi> : '—'}</dd>
                      <dt>{lang === 'ar' ? 'المسؤول' : 'Manager'}</dt>
                      <dd>{b.profile?.managerName ? <Bdi>{b.profile.managerName}</Bdi> : '—'}</dd>
                      <dt>{t('org.warehouses')}</dt>
                      <dd className="num">{num(b.warehouseCount)}</dd>
                      <dt>{t('org.employees')}</dt>
                      <dd className="num">{num(b.employeeCount)}</dd>
                    </dl>
                    <footer className="branch-card__foot">
                      {point ? (
                        <span className="branch-card__loc">
                          {lang === 'ar' ? 'على الخريطة' : 'On the map'} ·{' '}
                          <span className="mono">
                            {point[0].toFixed(3)}, {point[1].toFixed(3)}
                          </span>
                        </span>
                      ) : (
                        <span className="branch-card__noloc">
                          {lang === 'ar' ? 'لا توجد إحداثيات لهذا الفرع' : 'No coordinates for this branch'}
                        </span>
                      )}
                      {can('branches.write') ? (
                        <RowActions
                          onEdit={() => openBranchEdit(b)}
                          onDelete={() => branchGuard.request({ id: b.id, name: b.name })}
                          editLabel={t('common.edit')}
                          deleteLabel={t('common.delete')}
                        />
                      ) : null}
                    </footer>
                  </article>
                )
              })}
            </div>
          </>
        ) : (
          <Card>
            <EmptyState />
          </Card>
        )
      ) : (
        <Card flush>
          {warehouses.isLoading ? (
            <SkeletonRows rows={4} cols={4} />
          ) : warehouses.data && warehouses.data.items.length > 0 ? (
            <div className="table-wrap">
              <table className="table table--fit">
                <thead>
                  <tr>
                    <th className="col-opt">{t('org.code')}</th>
                    <th>{t('cus.name')}</th>
                    <th className="col-opt">{t('common.branch')}</th>
                    <th>{t('common.status')}</th>
                    <th className="col-actions" />
                  </tr>
                </thead>
                <tbody>
                  {warehouses.data.items.map((w) => (
                    <tr key={w.id}>
                      <td className="mono t-strong col-opt">{w.code}</td>
                      <td className="t-strong">
                        <Bdi>{w.name}</Bdi>
                        <div
                          className="only-narrow muted"
                          style={{ fontSize: 'var(--fs-2xs)', fontWeight: 400, marginTop: 2 }}
                        >
                          <span className="mono">{w.code}</span>
                          {' · '}
                          <Bdi>{w.branchName}</Bdi>
                          {can('warehouses.write') ? (
                            <div style={{ marginTop: 4 }}>
                              <RowActions
                                onEdit={() => openWarehouseEdit(w)}
                                onDelete={() => warehouseGuard.request({ id: w.id, name: w.name })}
                                editLabel={t('common.edit')}
                                deleteLabel={t('common.delete')}
                              />
                            </div>
                          ) : null}
                        </div>
                      </td>
                      <td className="muted col-opt">{w.branchName}</td>
                      <td>
                        <Pill tone={w.isActive ? 'sage' : 'neutral'}>
                          {w.isActive ? t('common.active') : t('common.inactive')}
                        </Pill>
                      </td>
                      <td className="t-actions col-actions">
                        {can('warehouses.write') ? (
                          <RowActions
                            onEdit={() => openWarehouseEdit(w)}
                            onDelete={() => warehouseGuard.request({ id: w.id, name: w.name })}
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

      <Drawer
        open={!!branchForm}
        onClose={() => {
          setBranchForm(null)
          setEditingBranch(null)
        }}
        title={editingBranch ? t('org.editBranch') : t('org.newBranch')}
        sub={editingBranch?.code}
        footer={
          <>
            <Button
              onClick={() => {
                setBranchForm(null)
                setEditingBranch(null)
              }}
            >
              {t('common.cancel')}
            </Button>
            <Button
              variant="primary"
              loading={createBranch.isPending}
              disabled={(!editingBranch && !branchForm?.code.trim()) || !branchForm?.name.trim()}
              onClick={() => {
                setError(null)
                createBranch.mutate()
              }}
            >
              {t('common.save')}
            </Button>
          </>
        }
      >
        {branchForm ? (
          <div className="form-grid">
            <Field label={t('org.code')}>
              <Input
                dir="ltr"
                value={branchForm.code}
                onChange={(e) => setBranchForm({ ...branchForm, code: e.target.value })}
                placeholder="GIZ"
                disabled={!!editingBranch}
              />
            </Field>
            <Field label={t('cus.name')}>
              <Input value={branchForm.name} onChange={(e) => setBranchForm({ ...branchForm, name: e.target.value })} />
            </Field>
            <Field label={t('org.address')} full>
              <Input
                value={branchForm.address}
                onChange={(e) => setBranchForm({ ...branchForm, address: e.target.value })}
              />
            </Field>
            <Field label={t('org.phone')} full>
              <Input
                dir="ltr"
                value={branchForm.phone}
                onChange={(e) => setBranchForm({ ...branchForm, phone: e.target.value })}
              />
            </Field>
            {editingBranch ? (
              <Field label={t('common.status')} full>
                <Select
                  value={branchForm.isActive ? '1' : '0'}
                  onChange={(e) => setBranchForm({ ...branchForm, isActive: e.target.value === '1' })}
                >
                  <option value="1">{t('common.active')}</option>
                  <option value="0">{t('common.inactive')}</option>
                </Select>
              </Field>
            ) : null}
          </div>
        ) : null}
        {error ? (
          <div className="notice notice--error" style={{ marginTop: 12 }}>
            <span>{error}</span>
          </div>
        ) : null}
      </Drawer>

      <Drawer
        open={!!warehouseForm}
        onClose={() => {
          setWarehouseForm(null)
          setEditingWarehouse(null)
        }}
        title={editingWarehouse ? t('org.editWarehouse') : t('org.newWarehouse')}
        sub={editingWarehouse?.code}
        footer={
          <>
            <Button
              onClick={() => {
                setWarehouseForm(null)
                setEditingWarehouse(null)
              }}
            >
              {t('common.cancel')}
            </Button>
            <Button
              variant="primary"
              loading={createWarehouse.isPending}
              disabled={
                (!editingWarehouse && !warehouseForm?.code.trim()) ||
                !warehouseForm?.name.trim() ||
                !warehouseForm?.branchId
              }
              onClick={() => {
                setError(null)
                createWarehouse.mutate()
              }}
            >
              {t('common.save')}
            </Button>
          </>
        }
      >
        {warehouseForm ? (
          <div className="form-grid">
            <Field label={t('org.code')}>
              <Input
                dir="ltr"
                value={warehouseForm.code}
                onChange={(e) => setWarehouseForm({ ...warehouseForm, code: e.target.value })}
                placeholder="GIZ-W1"
                disabled={!!editingWarehouse}
              />
            </Field>
            <Field label={t('cus.name')}>
              <Input
                value={warehouseForm.name}
                onChange={(e) => setWarehouseForm({ ...warehouseForm, name: e.target.value })}
              />
            </Field>
            <Field label={t('common.branch')} full>
              <Select
                value={warehouseForm.branchId}
                onChange={(e) => setWarehouseForm({ ...warehouseForm, branchId: e.target.value })}
              >
                {branches.data?.items.map((b) => (
                  <option key={b.id} value={b.id}>
                    {b.name}
                  </option>
                ))}
              </Select>
            </Field>
            {editingWarehouse ? (
              <Field label={t('common.status')} full>
                <Select
                  value={warehouseForm.isActive ? '1' : '0'}
                  onChange={(e) => setWarehouseForm({ ...warehouseForm, isActive: e.target.value === '1' })}
                >
                  <option value="1">{t('common.active')}</option>
                  <option value="0">{t('common.inactive')}</option>
                </Select>
              </Field>
            ) : null}
          </div>
        ) : null}
        {error ? (
          <div className="notice notice--error" style={{ marginTop: 12 }}>
            <span>{error}</span>
          </div>
        ) : null}
      </Drawer>

      {branchGuard.dialog}
      {warehouseGuard.dialog}
    </>
  )
}
