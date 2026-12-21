import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowUp, Lock, ShieldCheck } from 'lucide-react'
import { ApiError, api } from '../lib/api'
import { useAuth } from '../lib/auth'
import { useEnumLabel, useI18n } from '../lib/i18n'
import { money, num } from '../lib/format'
import type { ApprovalChainStep, Role } from '../lib/types'
import {
  Button,
  Card,
  EmptyState,
  ErrorState,
  Input,
  PageHeader,
  Pill,
  SkeletonRows,
  useToast,
} from '../ui/primitives'

type Draft = { level: string; discount: string; total: string }

/** A ceiling in digits, grouped while it is not being edited: a manager should
 *  not have to count zeros to know whether the limit is 50 thousand or 500. */
function CeilingInput({
  value,
  onChange,
  disabled,
  placeholder,
  ariaLabel,
  style,
  inputMode,
}: {
  value: string
  onChange: (next: string) => void
  disabled?: boolean
  placeholder?: string
  ariaLabel: string
  style?: React.CSSProperties
  inputMode?: 'numeric' | 'decimal'
}) {
  const [focused, setFocused] = useState(false)
  const grouped =
    !focused && value.trim() !== '' && !Number.isNaN(Number(value)) ? num(Number(value)) : value
  return (
    <Input
      value={grouped}
      inputMode={inputMode}
      disabled={disabled}
      placeholder={placeholder}
      aria-label={ariaLabel}
      style={style}
      onFocus={() => setFocused(true)}
      onBlur={() => setFocused(false)}
      onChange={(e) => onChange(e.target.value.replace(/[\s,٬]/g, ''))}
    />
  )
}

/** The ceilings drawn to scale. A log axis is the only honest way to show
 *  5,000 and 1,000,000 on one line; the gaps between rungs are the point, and
 *  every tick keeps its number so the chart can be read without a tooltip. */
function CeilingScale({ steps, lang }: { steps: ApprovalChainStep[]; lang: 'ar' | 'en' }) {
  const values = steps
    .map((s) => s.maxOrderTotal)
    .filter((v): v is number => v != null && v > 0)
    .sort((a, b) => a - b)
  const openEnd = steps.some((s) => s.maxOrderTotal == null)

  if (values.length === 0 && !openEnd) return null

  const lo = values.length > 0 ? Math.log10(Math.min(...values) / 5) : 3
  const hi = values.length > 0 ? Math.log10(Math.max(...values) * 5) : 5
  const span = hi - lo || 1
  const at = (v: number) => ((Math.log10(v) - lo) / span) * 100

  return (
    <div className="ceiscale" dir="ltr">
      <div className="ceiscale__axis">
        <div className="ceiscale__track" />
        {values.map((v) => (
          <div className="ceiscale__tick" key={v} style={{ insetInlineStart: `${at(v)}%` }}>
            <span className="ceiscale__val num">{num(v)}</span>
            <span className="ceiscale__stem" />
          </div>
        ))}
        {openEnd ? (
          <div className="ceiscale__open" style={{ insetInlineStart: '100%' }}>
            <span className="ceiscale__val">{lang === 'ar' ? 'بلا سقف' : 'no ceiling'}</span>
            <span className="ceiscale__dash" />
          </div>
        ) : null}
      </div>
      <div className="ceiscale__foot">
        {lang === 'ar'
          ? 'سقف قيمة الأوردر لكل رتبة، على مقياس لوغاريتمي — المسافات هي الفرق بين السقوف.'
          : 'Order-value ceiling per rung on a log scale; the gaps are the difference between ceilings.'}
      </div>
    </div>
  )
}

const stepRoleId = (s: ApprovalChainStep) => s.roleId ?? s.id ?? ''
const stepRoleName = (s: ApprovalChainStep) => s.roleName ?? s.name ?? ''

const toDraft = (s?: ApprovalChainStep, r?: Role): Draft => ({
  level: String(s?.approvalLevel ?? r?.approvalLevel ?? 0),
  discount: (s?.maxDiscountPercent ?? r?.maxDiscountPercent) != null
    ? String(s?.maxDiscountPercent ?? r?.maxDiscountPercent)
    : '',
  total: (s?.maxOrderTotal ?? r?.maxOrderTotal) != null ? String(s?.maxOrderTotal ?? r?.maxOrderTotal) : '',
})

/** Empty input means no ceiling, which the API takes as null. */
const toNumber = (v: string) => (v.trim() === '' ? null : Number(v))

export default function Ceilings() {
  const { t, lang } = useI18n()
  const { can, user } = useAuth()
  const toast = useToast()
  const label = useEnumLabel()
  const qc = useQueryClient()

  const [drafts, setDrafts] = useState<Record<string, Draft>>({})
  const [fieldErrors, setFieldErrors] = useState<Record<string, { field: keyof Draft; message: string }>>({})

  const roles = useQuery({ queryKey: ['roles'], queryFn: () => api.get<Role[]>('/roles') })
  const chain = useQuery({
    queryKey: ['roles', 'approval-chain'],
    queryFn: () => api.get<ApprovalChainStep[]>('/roles/approval-chain'),
    retry: false,
  })

  const canWrite = can('roles.write')
  // Reading the ladder is its own permission. A manager who can decide approvals
  // but not manage roles sees their own ceiling and a plain line, not a red error.
  const canRead = can('roles.read')

  const steps = useMemo(
    () => [...(chain.data ?? [])].sort((a, b) => a.approvalLevel - b.approvalLevel),
    [chain.data],
  )

  const byRole = useMemo(() => {
    const map = new Map<string, ApprovalChainStep>()
    for (const s of chain.data ?? []) {
      const id = stepRoleId(s)
      if (id) map.set(id, s)
      const name = stepRoleName(s)
      if (name) map.set(`name:${name.toLowerCase()}`, s)
    }
    return map
  }, [chain.data])

  const stepFor = (r: Role) => byRole.get(r.id) ?? byRole.get(`name:${r.name.toLowerCase()}`)

  const draftFor = (r: Role): Draft => drafts[r.id] ?? toDraft(stepFor(r), r)

  // A draft starts from the row's current values, so editing one field never
  // blanks the other two when the form is saved.
  const setField = (roleId: string, field: keyof Draft, value: string, base: Draft) =>
    setDrafts((prev) => ({
      ...prev,
      [roleId]: { ...(prev[roleId] ?? base), [field]: value },
    }))

  const save = useMutation({
    mutationFn: (role: Role) => {
      const d = draftFor(role)
      return api.put(`/roles/${role.id}/ceiling`, {
        approvalLevel: toNumber(d.level),
        maxDiscountPercent: toNumber(d.discount),
        maxOrderTotal: toNumber(d.total),
      })
    },
    onSuccess: (_data, role) => {
      toast(t('cei.saved'))
      setDrafts((prev) => {
        const next = { ...prev }
        delete next[role.id]
        return next
      })
      setFieldErrors((prev) => {
        const next = { ...prev }
        delete next[role.id]
        return next
      })
      qc.invalidateQueries({ queryKey: ['roles'] })
    },
    onError: (e: unknown, role) => {
      const apiErr = e instanceof ApiError ? e : undefined
      // The ceiling rules answer with a problem code; a plain validation failure
      // arrives as an errors map keyed by field, so both land on the right input
      // and neither reaches the screen as raw English.
      const firstKey = apiErr?.errors ? Object.keys(apiErr.errors)[0]?.toLowerCase() ?? '' : ''
      const field: keyof Draft = apiErr?.code === 'invalid_discount_ceiling' || firstKey.includes('discount')
        ? 'discount'
        : apiErr?.code === 'invalid_order_total_ceiling' || firstKey.includes('total')
          ? 'total'
          : 'level'
      const message =
        field === 'discount'
          ? t('cei.err.discount')
          : field === 'total'
            ? t('cei.err.total')
            : t('cei.err.level')
      setFieldErrors((prev) => ({ ...prev, [role.id]: { field, message } }))
    },
  })

  const ceilingLine = (s: ApprovalChainStep) => {
    // Unlimited on both dimensions is one fact, not two: say it once.
    if (s.maxDiscountPercent == null && s.maxOrderTotal == null) return t('cei.noCeilingBoth')
    const parts: string[] = []
    parts.push(
      s.maxDiscountPercent == null
        ? t('cei.noCeiling')
        : `${num(s.maxDiscountPercent, 1)}${lang === 'ar' ? '٪' : '%'}`,
    )
    parts.push(s.maxOrderTotal == null ? t('cei.noCeiling') : money(s.maxOrderTotal, lang))
    return parts.join(' · ')
  }

  return (
    <>
      <PageHeader title={t('cei.title')} sub={t('cei.sub')} />

      {!canWrite ? (
        <div className="notice" style={{ marginBottom: 16 }}>
          <Lock size={14} />
          <span>{t('cei.readonly')}</span>
        </div>
      ) : null}

      {user?.approvalCeiling ? (
        <div className="ownceil" style={{ marginBottom: 16 }}>
          <span className="ownceil__label">{t('cei.own')}</span>
          <span className="ownceil__value">
            {user.approvalCeiling.maxDiscountPercent == null
              ? t('cei.noCeiling')
              : `${num(user.approvalCeiling.maxDiscountPercent, 1)}${lang === 'ar' ? '٪' : '%'}`}
            <span className="greet__dot" />
            {user.approvalCeiling.maxOrderTotal == null
              ? t('cei.noCeiling')
              : money(user.approvalCeiling.maxOrderTotal, lang)}
          </span>
          {user.approvalCeiling.roleName ? (
            <Pill tone="neutral">{label(user.approvalCeiling.roleName)}</Pill>
          ) : null}
        </div>
      ) : null}

      <Card
        className="chart-card--gap"
        title={t('cei.ladder')}
        sub={t('cei.ladder.sub')}
        action={
          <Pill tone="brass">
            <ShieldCheck size={12} /> {steps.length}
          </Pill>
        }
      >
        {chain.isLoading ? (
          <SkeletonRows rows={4} cols={2} />
        ) : !canRead ? (
          <div className="notice">
            <Lock size={14} />
            <span>{t('cei.noLadder')}</span>
          </div>
        ) : chain.isError ? (
          <ErrorState error={chain.error} onRetry={() => chain.refetch()} />
        ) : steps.length === 0 ? (
          <EmptyState title={t('cei.ladder')} body={t('cei.empty')} />
        ) : (
          <ol className="ladder">
            {steps.map((s) => (
              <li className="ladder__step" key={`${stepRoleId(s)}-${s.approvalLevel}`}>
                <span className="ladder__level num">{num(s.approvalLevel)}</span>
                <div className="ladder__body">
                  <div className="ladder__name">{label(stepRoleName(s))}</div>
                  <div className="ladder__meta">{ceilingLine(s)}</div>
                </div>
                <Pill tone={s.canDecide ? 'sage' : 'neutral'}>
                  {s.canDecide ? t('cei.canDecide') : t('cei.cannotDecide')}
                </Pill>
              </li>
            ))}
          </ol>
        )}
        {steps.length > 0 ? <CeilingScale steps={steps} lang={lang} /> : null}
      </Card>

      {canRead ? (
      <Card title={t('cei.roles')} sub={t('cei.roles.sub')} flush>
        {roles.isLoading ? (
          <SkeletonRows rows={6} cols={4} />
        ) : roles.isError ? (
          <ErrorState error={roles.error} onRetry={() => roles.refetch()} />
        ) : !roles.data || roles.data.length === 0 ? (
          <EmptyState title={t('cei.roles')} body={t('cei.empty')} />
        ) : (
          <>
          <div className="table-wrap ceil-table">
            <table className="table table--fit">
              <thead>
                <tr>
                  <th>{t('rol.title')}</th>
                  <th className="t-num">{t('cei.level')}</th>
                  <th className="t-num">{t('cei.discount')}</th>
                  <th className="t-num">{`${t('cei.total')} (${lang === 'ar' ? 'ج.م' : 'EGP'})`}</th>
                  <th className="col-actions" />
                </tr>
              </thead>
              <tbody>
                {roles.data.map((r) => {
                  const s = stepFor(r)
                  const locked = r.name.toLowerCase() === 'superadmin'
                  const d = draftFor(r)
                  const err = fieldErrors[r.id]
                  const base = toDraft(s, r)
                  const dirty = d.level !== base.level || d.discount !== base.discount || d.total !== base.total
                  return (
                    <tr key={r.id}>
                      <td>
                        <div className="t-strong">{label(r.name)}</div>
                        {/* The level has its own column; repeating it here made the
                            row read "40" twice. Only the lock note stays. */}
                        {locked ? (
                          <div className="muted" style={{ fontSize: 'var(--fs-2xs)' }}>
                            {t('cei.locked')}
                          </div>
                        ) : null}
                      </td>
                      <td className="t-num">
                        {locked ? (
                          <span className="row gap-2 muted">
                            <Lock size={12} /> {num(s?.approvalLevel ?? 0)}
                          </span>
                        ) : (
                          <CeilingInput
                            value={d.level}
                            inputMode="numeric"
                            disabled={!canWrite}
                            onChange={(next) => setField(r.id, 'level', next, toDraft(s, r))}
                            style={{ width: 80, textAlign: 'end' }}
                            ariaLabel={`${r.name} ${t('cei.level')}`}
                          />
                        )}
                        {err?.field === 'level' ? <div className="field-error">{err.message}</div> : null}
                      </td>
                      <td className="t-num">
                        {locked ? (
                          <span className="muted">{t('cei.noCeiling')}</span>
                        ) : (
                          <CeilingInput
                            value={d.discount}
                            inputMode="decimal"
                            disabled={!canWrite}
                            placeholder={t('cei.noCeiling')}
                            onChange={(next) => setField(r.id, 'discount', next, toDraft(s, r))}
                            style={{ width: 110, textAlign: 'end' }}
                            ariaLabel={`${r.name} ${t('cei.discount')}`}
                          />
                        )}
                        {err?.field === 'discount' ? <div className="field-error">{err.message}</div> : null}
                      </td>
                      <td className="t-num">
                        {locked ? (
                          <span className="muted">{t('cei.noCeiling')}</span>
                        ) : (
                          <CeilingInput
                            value={d.total}
                            inputMode="decimal"
                            disabled={!canWrite}
                            placeholder={t('cei.noCeiling')}
                            onChange={(next) => setField(r.id, 'total', next, toDraft(s, r))}
                            style={{ width: 140, textAlign: 'end' }}
                            ariaLabel={`${r.name} ${t('cei.total')}`}
                          />
                        )}
                        {err?.field === 'total' ? <div className="field-error">{err.message}</div> : null}
                      </td>
                      <td className="col-actions">
                        {canWrite && !locked ? (
                          <Button
                            size="sm"
                            variant={dirty ? 'primary' : 'default'}
                            disabled={!dirty || save.isPending}
                            onClick={() => {
                              setFieldErrors((prev) => {
                                const next = { ...prev }
                                delete next[r.id]
                                return next
                              })
                              save.mutate(r)
                            }}
                          >
                            <ArrowUp size={13} /> {t('cei.save')}
                          </Button>
                        ) : null}
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>

          {/* Phones: the same fields as stacked cards, so the total and the save
              button are not pushed off the edge of the table. */}
          <div className="ceil-cards">
            {roles.data.map((r) => {
              const s2 = stepFor(r)
              const locked = r.name.toLowerCase() === 'superadmin'
              const d = draftFor(r)
              const err = fieldErrors[r.id]
              const base = toDraft(s2, r)
              const dirty = d.level !== base.level || d.discount !== base.discount || d.total !== base.total
              return (
                <div className="ceil-card" key={r.id}>
                  <div className="row" style={{ justifyContent: 'space-between', marginBottom: 10 }}>
                    <div>
                      <div className="t-strong">{label(r.name)}</div>
                      {locked ? (
                        <div className="muted" style={{ fontSize: 'var(--fs-2xs)' }}>
                          {t('cei.locked')}
                        </div>
                      ) : null}
                    </div>
                    {locked ? <Lock size={14} /> : null}
                  </div>
                  {locked ? null : (
                    <div className="stack gap-3">
                      <label className="ceil-field">
                        <span>{t('cei.level')}</span>
                        <CeilingInput
                          value={d.level}
                          inputMode="numeric"
                          disabled={!canWrite}
                          onChange={(next) => setField(r.id, 'level', next, toDraft(s2, r))}
                          ariaLabel={`${r.name} ${t('cei.level')}`}
                        />
                      </label>
                      <label className="ceil-field">
                        <span>{t('cei.discount')}</span>
                        <CeilingInput
                          value={d.discount}
                          inputMode="decimal"
                          disabled={!canWrite}
                          placeholder={t('cei.noCeiling')}
                          onChange={(next) => setField(r.id, 'discount', next, toDraft(s2, r))}
                          ariaLabel={`${r.name} ${t('cei.discount')}`}
                        />
                      </label>
                      <label className="ceil-field">
                        <span>{t('cei.total')}</span>
                        <CeilingInput
                          value={d.total}
                          inputMode="decimal"
                          disabled={!canWrite}
                          placeholder={t('cei.noCeiling')}
                          onChange={(next) => setField(r.id, 'total', next, toDraft(s2, r))}
                          ariaLabel={`${r.name} ${t('cei.total')}`}
                        />
                      </label>
                      {err ? <div className="field-error">{err.message}</div> : null}
                      {canWrite ? (
                        <Button
                          size="sm"
                          variant={dirty ? 'primary' : 'default'}
                          disabled={!dirty || save.isPending}
                          onClick={() => {
                            setFieldErrors((prev) => {
                              const next = { ...prev }
                              delete next[r.id]
                              return next
                            })
                            save.mutate(r)
                          }}
                        >
                          <ArrowUp size={13} /> {t('cei.save')}
                        </Button>
                      ) : null}
                    </div>
                  )}
                </div>
              )
            })}
          </div>
          </>
        )}
      </Card>
      ) : null}

      <div className="muted" style={{ fontSize: 'var(--fs-xs)', marginTop: 10 }}>
        {canWrite ? t('cei.hint') : null}
      </div>
    </>
  )
}
