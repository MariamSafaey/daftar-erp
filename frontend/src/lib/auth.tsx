import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import {
  api,
  getSession,
  onSessionChange,
  sessionFromAuth,
  setSession,
  type AuthResponse,
  type Me,
  type Session,
} from './api'

type AuthValue = {
  session: Session | null
  user: Session['user'] | null
  signedIn: boolean
  login: (email: string, password: string) => Promise<void>
  logout: () => Promise<void>
  can: (permission: string) => boolean
  canAny: (...permissions: string[]) => boolean
}

const AuthContext = createContext<AuthValue | null>(null)

export function AuthProvider({ children }: { children: ReactNode }) {
  const [session, setLocal] = useState<Session | null>(() => getSession())

  useEffect(() => {
    const off = onSessionChange(setLocal)
    return () => {
      off()
    }
  }, [])

  /* The ceiling and the permission list belong to the caller and can change
     while a session is open (a role edit, a ceiling change). /auth/me carries
     both, so one refresh after sign-in keeps the session honest without asking
     the person to sign out and back in. */
  const refreshMe = useCallback(async () => {
    const current = getSession()
    if (!current?.accessToken) return
    try {
      const me = await api.get<Me>('/auth/me')
      const next = getSession()
      if (!next) return
      setSession({
        ...next,
        user: {
          ...next.user,
          roles: me.roles ?? next.user.roles,
          permissions: me.permissions ?? next.user.permissions,
          approvalCeiling: me.approvalCeiling ?? null,
          branchId: me.branchId ?? next.user.branchId ?? null,
        },
      })
    } catch {
      /* offline or a rejected token: the stored session stays as it was */
    }
  }, [])

  useEffect(() => {
    if (!getSession()?.accessToken) return
    void refreshMe()
  }, [refreshMe])

  const login = useCallback(
    async (email: string, password: string) => {
      const auth = await api.post<AuthResponse>('/auth/login', { email, password })
      setSession(sessionFromAuth(auth))
      await refreshMe()
    },
    [refreshMe],
  )

  const logout = useCallback(async () => {
    const current = getSession()
    try {
      if (current?.refreshToken) await api.post('/auth/logout', { refreshToken: current.refreshToken })
    } catch {
      /* the local session is cleared either way */
    }
    setSession(null)
  }, [])

  const can = useCallback(
    (permission: string) => !!session?.user.permissions.includes(permission),
    [session],
  )

  const canAny = useCallback(
    (...permissions: string[]) => permissions.some((p) => session?.user.permissions.includes(p)),
    [session],
  )

  const value = useMemo<AuthValue>(
    () => ({
      session,
      user: session?.user ?? null,
      signedIn: !!session,
      login,
      logout,
      can,
      canAny,
    }),
    [session, login, logout, can, canAny],
  )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}

export function useAuth() {
  const ctx = useContext(AuthContext)
  if (!ctx) throw new Error('useAuth outside provider')
  return ctx
}
