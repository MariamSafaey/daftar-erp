import { Fragment, useMemo, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { ChevronDown, ChevronUp } from 'lucide-react'
import { api, type Paged } from '../lib/api'
import { enumLabelFor, hasEnumLabel, useEnumLabel, useI18n } from '../lib/i18n'
import { dateTime, relative } from '../lib/format'
import type { AuditFieldCatalogue, AuditLog } from '../lib/types'
import {
  Card,
  EmptyState,
  ErrorState,
  PageHeader,
  Pager,
  Pill,
  SearchInput,
  Select,
  SkeletonRows,
} from '../ui/primitives'

const entities = ['Order', 'StockItem', 'Product', 'Payment', 'ApprovalRequest', 'User', 'Role', 'Branch', 'Warehouse', 'Employee', 'Customer', 'Category']

type Change = { field: string; before: string; after: string }

const parse = (json: string | null): Record<string, unknown> | null => {
  if (!json) return null
  try {
    return JSON.parse(json) as Record<string, unknown>
  } catch {
    return null
  }
}

const fmt = (v: unknown) => {
  if (v === null || v === undefined) return '—'
  if (typeof v === 'object') return JSON.stringify(v)
  return String(v)
}

const diff = (row: AuditLog): Change[] => {
  // The API sends a structured changes array now; the JSON columns are the
  // fallback for rows written before it existed.
  if (row.changes && row.changes.length > 0) {
    return row.changes.map((c) => ({
      field: c.field,
      before: fmt(c.oldValue),
      after: fmt(c.newValue),
    }))
  }
  const before = parse(row.oldValuesJson)
  const after = parse(row.newValuesJson)
  if (!before || !after) return []
  const keys = new Set([...Object.keys(before), ...Object.keys(after)])
  const out: Change[] = []
  keys.forEach((k) => {
    const b = fmt(before[k])
    const a = fmt(after[k])
    if (b !== a) out.push({ field: k, before: b, after: a })
  })
  return out
}

export default function Audit() {
  const { t, lang } = useI18n()
  const label = useEnumLabel()

  const [entity, setEntity] = useState('')
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const [expanded, setExpanded] = useState<string | null>(null)

  /* An action or entity the dictionary has never seen must not reach an Arabic
     screen as an English token: it falls back to a plain Arabic word and keeps
     the raw value in the expanded detail, where a developer can still read it. */
  const actionText = (value: string) =>
    lang === 'ar' && !hasEnumLabel(value) ? t('aud.actionOther') : label(value)
  const entityText = (value: string) =>
    lang === 'ar' && !hasEnumLabel(value) ? t('aud.entityOther') : label(value)

  // The API's own catalogue of auditable fields: it tells us which keys are
  // real, so a key we have no Arabic for is at least known to be a field and
  // not a leaked token. English labels come from here; Arabic never does.
  const catalogue = useQuery({
    queryKey: ['audit', 'fields'],
    queryFn: () => api.get<AuditFieldCatalogue[]>('/audit-logs/fields'),
    staleTime: 30 * 60 * 1000,
    retry: false,
  })
  const knownFields = useMemo(() => {
    const map = new Map<string, string>()
    for (const group of catalogue.data ?? []) {
      for (const f of group.fields) map.set(`${group.entity}.${f.key}`.toLowerCase(), f.label)
      for (const f of group.fields) map.set(f.key.toLowerCase(), f.label)
    }
    return map
  }, [catalogue.data])

  /** Arabic from the dictionary, English from the catalogue, and never a raw
   *  token in Arabic: an unknown field reads as «حقل آخر» with its key beside it. */
  const fieldText = (entity: string, key: string) => {
    const ar = enumLabelFor(key, lang)
    if (ar) return { text: ar, raw: null as string | null }
    if (lang === 'en') {
      const en = knownFields.get(`${entity}.${key}`.toLowerCase()) ?? knownFields.get(key.toLowerCase())
      if (en) return { text: en, raw: null as string | null }
    }
    return { text: t('aud.fieldOther'), raw: key }
  }

  const logs = useQuery({
    queryKey: ['audit', 'list', entity, page],
    queryFn: () =>
      api.get<Paged<AuditLog>>('/audit-logs', {
        page,
        pageSize: 20,
        entityName: entity || undefined,
      }),
  })

  const visible = useMemo(() => {
    if (!logs.data || !search.trim()) return logs.data
    const q = search.trim().toLowerCase()
    return {
      ...logs.data,
      items: logs.data.items.filter(
        (r) =>
          (r.entityId ?? '').toLowerCase().includes(q) ||
          r.action.toLowerCase().includes(q) ||
          r.entityName.toLowerCase().includes(q),
      ),
    }
  }, [logs.data, search])

  return (
    <>
      <PageHeader title={t('aud.title')} sub={t('aud.sub')} />

      <div className="row gap-2" style={{ justifyContent: 'flex-end', marginBottom: 14, flexWrap: 'wrap' }}>
        <SearchInput value={search} onChange={setSearch} placeholder={t('aud.search')} />
        <Select
          value={entity}
          onChange={(e) => {
            setEntity(e.target.value)
            setPage(1)
          }}
          style={{ width: 180 }}
        >
          <option value="">{t('common.all')}</option>
          {entities.map((e) => (
            <option key={e} value={e}>
              {label(e)}
            </option>
          ))}
        </Select>
      </div>

      <Card flush>
        {logs.isLoading ? (
          <SkeletonRows rows={10} cols={5} />
        ) : logs.isError ? (
          <ErrorState error={logs.error} onRetry={() => logs.refetch()} />
        ) : visible && visible.items.length > 0 ? (
          <>
            <div className="table-wrap">
              <table className="table table--fit audit-table">
                <thead>
                  <tr>
                    <th style={{ width: 34 }} />
                    <th>{t('aud.when')}</th>
                    <th>{t('aud.action')}</th>
                    <th className="col-opt">{t('aud.entity')}</th>
                    <th className="col-opt">{t('aud.user')}</th>
                    <th className="col-opt">{t('aud.ip')}</th>
                  </tr>
                </thead>
                <tbody>
                  {visible.items.map((row) => {
                    const changes = diff(row)
                    const open = expanded === row.id
                    return (
                      <Fragment key={row.id}>
                        <tr
                          className="table--clickable"
                          onClick={() => setExpanded(open ? null : row.id)}
                          style={{ cursor: 'pointer' }}
                        >
                          <td style={{ color: 'var(--ink-300)' }}>
                            {open ? <ChevronUp size={14} /> : <ChevronDown size={14} />}
                          </td>
                          <td className="num muted" style={{ whiteSpace: 'nowrap' }}>
                            {dateTime(row.timestamp, lang)}
                          </td>
                          <td>
                            <Pill tone={row.action === 'Create' ? 'sage' : row.action === 'Delete' ? 'clay' : 'neutral'}>
                              {actionText(row.action)}
                            </Pill>
                          </td>
                          <td className="col-opt">
                            <span className="t-strong">{entityText(row.entityName)}</span>
                            {row.entityId ? (
                              <span className="mono muted" style={{ fontSize: 'var(--fs-2xs)' }}>
                                {' '}
                                {row.entityId.slice(0, 8)}
                              </span>
                            ) : null}
                          </td>
                          <td className="mono muted col-opt" style={{ fontSize: 'var(--fs-2xs)' }}>
                            {row.userId ? row.userId.slice(0, 8) : '—'}
                          </td>
                          <td className="mono muted col-opt" style={{ fontSize: 'var(--fs-2xs)' }}>
                            {row.ipAddress ?? '—'}
                          </td>
                        </tr>
                        {open ? (
                          <tr key={`${row.id}-detail`}>
                            <td colSpan={6} style={{ background: 'var(--surface-2)', padding: 0 }}>
                              <div style={{ padding: '14px 18px' }}>
                                <div className="audit-meta">
                                  <div className="row gap-2" style={{ alignItems: 'baseline' }}>
                                    <span className="eyebrow">{t('aud.changes')}</span>
                                    <span className="greet__dot" />
                                    <span className="muted" style={{ fontSize: 'var(--fs-2xs)' }}>
                                      {relative(row.timestamp, lang)}
                                    </span>
                                  </div>
                                  {row.traceId ? (
                                    <div className="audit-meta__trace">
                                      <span className="muted">{t('aud.traceLine')}</span>
                                      <span className="mono">{row.traceId}</span>
                                    </div>
                                  ) : null}
                                </div>
                                <div
                                  className="only-narrow"
                                  style={{ marginBottom: 12, fontSize: 'var(--fs-2xs)' }}
                                >
                                  <div className="muted">
                                    {t('aud.entity')}:{' '}
                                    <span className="t-strong">{entityText(row.entityName)}</span>
                                    {row.entityId ? (
                                      <span className="mono"> {row.entityId.slice(0, 8)}</span>
                                    ) : null}
                                  </div>
                                  <div className="muted">
                                    {t('aud.user')}:{' '}
                                    <span className="mono">{row.userId ? row.userId.slice(0, 8) : '—'}</span>
                                  </div>
                                  <div className="muted">
                                    {t('aud.ip')}: <span className="mono">{row.ipAddress ?? '—'}</span>
                                  </div>
                                </div>
                                {changes.length > 0 ? (
                                  <div className="table-wrap">
                                  <table
                                    className="table table--fit audit-diff"
                                    style={{ background: 'var(--surface)' }}
                                  >
                                    <thead>
                                      <tr>
                                        <th>{t('aud.field')}</th>
                                        <th>{t('aud.before')}</th>
                                        <th>{t('aud.after')}</th>
                                      </tr>
                                    </thead>
                                    <tbody>
                                      {changes.slice(0, 12).map((c) => (
                                        <tr key={c.field}>
                                          <td
                                            className="audit-field"
                                            style={{ whiteSpace: 'normal', overflowWrap: 'anywhere' }}
                                          >
                                            {(() => {
                                              const f = fieldText(row.entityName, c.field)
                                              return f.raw ? (
                                                <>
                                                  <span>{f.text}</span>
                                                  <span className="mono muted"> ({f.raw})</span>
                                                </>
                                              ) : (
                                                f.text
                                              )
                                            })()}
                                          </td>
                                          <td
                                            className="mono"
                                            style={{ color: 'var(--coral-600)', whiteSpace: 'normal', overflowWrap: 'anywhere' }}
                                          >
                                            <span className="only-narrow muted audit-diff__label">
                                              {t('aud.before')}:
                                            </span>
                                            <span className="audit-diff__val" dir="ltr">
                                              {c.before}
                                            </span>
                                          </td>
                                          <td
                                            className="mono"
                                            style={{ color: 'var(--teal-600)', whiteSpace: 'normal', overflowWrap: 'anywhere' }}
                                          >
                                            <span className="only-narrow muted audit-diff__label">
                                              {t('aud.after')}:
                                            </span>
                                            <span className="audit-diff__val" dir="ltr">
                                              {c.after}
                                            </span>
                                          </td>
                                        </tr>
                                      ))}
                                    </tbody>
                                  </table>
                                  </div>
                                ) : (
                                  <p className="muted" style={{ fontSize: 'var(--fs-sm)' }}>
                                    {lang === 'ar'
                                      ? 'لا توجد فروق محفوظة لهذا السجل.'
                                      : 'No stored value diff for this entry.'}
                                  </p>
                                )}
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
          <EmptyState title={t('aud.empty')} body={t('aud.sub')} />
        )}
      </Card>
    </>
  )
}
