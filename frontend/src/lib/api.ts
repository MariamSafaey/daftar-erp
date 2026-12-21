/* Thin API client over the real ERP API. No mock layer: every screen reads these. */

/* Same-origin by default (the dev server proxies /api to the API). A split
   deployment sets VITE_API_BASE at build time, for example
   https://daftar-erp.runasp.net/api/v1 - there is no runtime switch. */
export const API_BASE = import.meta.env.VITE_API_BASE?.replace(/\/+$/, '') || '/api/v1'

export type Paged<T> = {
  items: T[]
  page: number
  pageSize: number
  totalCount: number
  totalPages: number
  hasNext: boolean
  hasPrevious: boolean
}

/** The caller's own rung, computed by the API for the signed-in user only. */
export type ApprovalCeiling = {
  maxDiscountPercent: number | null
  maxOrderTotal: number | null
  approvalLevel: number | null
  roleName: string | null
}

export type AuthResponse = {
  userId: string
  email: string
  fullName: string
  accessToken: string
  accessTokenExpiresAtUtc: string
  refreshToken: string
  refreshTokenExpiresAtUtc: string
  roles: string[]
  permissions: string[]
  approvalCeiling?: ApprovalCeiling | null
}

export type Me = {
  id: string
  email: string
  fullName: string
  phoneNumber: string | null
  isActive: boolean
  isLockedOut: boolean
  lastLoginAtUtc: string | null
  createdAt: string
  roles: string[]
  permissions: string[]
  approvalCeiling?: ApprovalCeiling | null
  /** The branch this person runs, from their employee record. Null when they run none. */
  branchId?: string | null
}

export class ApiError extends Error {
  status: number
  title: string
  detail?: string
  code?: string
  errors?: Record<string, string[]>
  traceId?: string

  constructor(status: number, title: string, detail?: string, code?: string, errors?: Record<string, string[]>, traceId?: string) {
    super(detail || title)
    this.status = status
    this.title = title
    this.detail = detail
    this.code = code
    this.errors = errors
    this.traceId = traceId
  }

  /** A single line worth showing in a toast or a form banner. */
  get message() {
    if (this.errors) {
      const first = Object.entries(this.errors)[0]
      if (first) return first[1]?.[0] ?? this.detail ?? this.title
    }
    return this.detail || this.title
  }
}

/* ---------- session ---------- */
const STORAGE_KEY = 'daftar.session'

export type Session = {
  accessToken: string
  refreshToken: string
  expiresAt: number
  user: {
    id: string
    email: string
    fullName: string
    roles: string[]
    permissions: string[]
    approvalCeiling?: ApprovalCeiling | null
    branchId?: string | null
  }
}

let session: Session | null = readSession()
const listeners = new Set<(s: Session | null) => void>()

function readSession(): Session | null {
  try {
    const raw = localStorage.getItem(STORAGE_KEY)
    if (!raw) return null
    const parsed = JSON.parse(raw) as Session
    if (!parsed.accessToken || !parsed.refreshToken) return null
    return parsed
  } catch {
    return null
  }
}

export const getSession = () => session

export const setSession = (next: Session | null) => {
  session = next
  try {
    if (next) localStorage.setItem(STORAGE_KEY, JSON.stringify(next))
    else localStorage.removeItem(STORAGE_KEY)
  } catch {
    /* storage can be unavailable; the in-memory copy still works */
  }
  listeners.forEach((l) => l(next))
}

export const onSessionChange = (fn: (s: Session | null) => void) => {
  listeners.add(fn)
  return () => listeners.delete(fn)
}

export const sessionFromAuth = (auth: AuthResponse): Session => ({
  accessToken: auth.accessToken,
  refreshToken: auth.refreshToken,
  expiresAt: new Date(auth.accessTokenExpiresAtUtc).getTime(),
  user: {
    id: auth.userId,
    email: auth.email,
    fullName: auth.fullName,
    roles: auth.roles,
    permissions: auth.permissions,
    approvalCeiling: auth.approvalCeiling ?? null,
  },
})

/* ---------- request plumbing ---------- */
type Params = Record<string, string | number | boolean | null | undefined>

type RequestOptions = {
  method?: 'GET' | 'POST' | 'PUT' | 'DELETE'
  body?: unknown
  params?: Params
  auth?: boolean
  raw?: boolean
}

const buildUrl = (path: string, params?: Params) => {
  const url = `${API_BASE}${path}`
  if (!params) return url
  const search = new URLSearchParams()
  for (const [k, v] of Object.entries(params)) {
    if (v === undefined || v === null || v === '') continue
    search.append(k, String(v))
  }
  const qs = search.toString()
  return qs ? `${url}?${qs}` : url
}

let refreshing: Promise<boolean> | null = null

async function refreshSession(): Promise<boolean> {
  const current = getSession()
  if (!current?.refreshToken) return false
  if (refreshing) return refreshing

  refreshing = (async () => {
    try {
      const res = await fetch(`${API_BASE}/auth/refresh`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ refreshToken: current.refreshToken }),
      })
      if (!res.ok) return false
      const auth = (await res.json()) as AuthResponse
      setSession(sessionFromAuth(auth))
      return true
    } catch {
      return false
    } finally {
      refreshing = null
    }
  })()

  return refreshing
}

async function request<T>(path: string, options: RequestOptions = {}): Promise<T> {
  const { method = 'GET', body, params, auth = true } = options
  const url = buildUrl(path, params)

  const send = async (): Promise<Response> => {
    const headers: Record<string, string> = { Accept: 'application/json' }
    if (body !== undefined) headers['Content-Type'] = 'application/json'
    const current = getSession()
    if (auth && current?.accessToken) headers.Authorization = `Bearer ${current.accessToken}`
    return fetch(url, {
      method,
      headers,
      body: body === undefined ? undefined : JSON.stringify(body),
    })
  }

  let res = await send()

  if (res.status === 401 && auth && getSession()?.refreshToken) {
    const ok = await refreshSession()
    if (ok) res = await send()
    else {
      setSession(null)
      throw new ApiError(401, 'Session expired', 'انتهت الجلسة. سجّل الدخول من جديد.')
    }
  }

  if (res.status === 204) return undefined as T

  const text = await res.text()
  const payload = text ? safeJson(text) : null

  if (!res.ok) {
    const p = (payload ?? {}) as Record<string, unknown>
    throw new ApiError(
      res.status,
      String(p.title ?? res.statusText ?? 'Request failed'),
      typeof p.detail === 'string' ? p.detail : undefined,
      typeof p.code === 'string' ? p.code : undefined,
      p.errors as Record<string, string[]> | undefined,
      typeof p.traceId === 'string' ? p.traceId : undefined,
    )
  }

  return payload as T
}

const safeJson = (text: string): unknown => {
  try {
    return JSON.parse(text)
  } catch {
    return { detail: text }
  }
}

export const api = {
  get: <T>(path: string, params?: Params) => request<T>(path, { params }),
  post: <T>(path: string, body?: unknown, params?: Params) => request<T>(path, { method: 'POST', body, params }),
  put: <T>(path: string, body?: unknown) => request<T>(path, { method: 'PUT', body }),
  del: <T>(path: string) => request<T>(path, { method: 'DELETE' }),
  /** A file response (xlsx, csv): the bytes plus the name the server chose for it. */
  download: async (path: string, params?: Params): Promise<{ blob: Blob; filename: string }> => {
    const send = async () => {
      const current = getSession()
      return fetch(buildUrl(path, params), {
        headers: current?.accessToken ? { Authorization: `Bearer ${current.accessToken}` } : {},
      })
    }
    let res = await send()
    if (res.status === 401 && getSession()?.refreshToken && (await refreshSession())) res = await send()
    if (!res.ok) {
      const p = safeJson(await res.text()) as Record<string, unknown>
      throw new ApiError(
        res.status,
        String(p.title ?? 'Request failed'),
        typeof p.detail === 'string' ? p.detail : undefined,
        typeof p.code === 'string' ? p.code : undefined,
      )
    }
    const disposition = res.headers.get('content-disposition') ?? ''
    const match = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(disposition)
    return { blob: await res.blob(), filename: match ? decodeURIComponent(match[1]) : 'export.xlsx' }
  },
  /** POST that also reports the HTTP status, for 201-vs-202 flows. */
  postWithStatus: async <T>(path: string, body?: unknown): Promise<{ status: number; data: T }> => {
    const current = getSession()
    const res = await fetch(`${API_BASE}${path}`, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        Accept: 'application/json',
        ...(current?.accessToken ? { Authorization: `Bearer ${current.accessToken}` } : {}),
      },
      body: body === undefined ? undefined : JSON.stringify(body),
    })
    const text = await res.text()
    const payload = text ? safeJson(text) : null
    if (!res.ok) {
      const p = (payload ?? {}) as Record<string, unknown>
      throw new ApiError(
        res.status,
        String(p.title ?? 'Request failed'),
        typeof p.detail === 'string' ? p.detail : undefined,
        typeof p.code === 'string' ? p.code : undefined,
        p.errors as Record<string, string[]> | undefined,
      )
    }
    return { status: res.status, data: payload as T }
  },
}
