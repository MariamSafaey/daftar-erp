import { api, type Paged } from './api'

type Params = Record<string, string | number | boolean | null | undefined>

/**
 * Reads every page of a paged endpoint, up to a ceiling.
 *
 * The API caps pageSize at 100, so a chart that needs "all orders in the range"
 * has to walk pages. The ceiling keeps one screen from turning into fifty
 * requests; when it is hit the caller gets `truncated: true` and can say so
 * instead of drawing a chart that silently covers half the period.
 */
export async function fetchAllPages<T>(
  path: string,
  params: Params = {},
  maxPages = 8,
): Promise<{ items: T[]; total: number; truncated: boolean }> {
  const first = await api.get<Paged<T>>(path, { ...params, page: 1, pageSize: 100 })
  const items = [...first.items]
  const pages = Math.min(first.totalPages || 1, maxPages)

  for (let page = 2; page <= pages; page++) {
    const next = await api.get<Paged<T>>(path, { ...params, page, pageSize: 100 })
    items.push(...next.items)
  }

  return { items, total: first.totalCount, truncated: (first.totalPages || 1) > pages }
}

/** Cairo-local day start/end as UTC instants, for endpoints that filter on timestamps. */
export const dayStartUtc = (day: string) => new Date(`${day}T00:00:00`).toISOString()
export const dayEndUtc = (day: string) => new Date(`${day}T23:59:59.999`).toISOString()
