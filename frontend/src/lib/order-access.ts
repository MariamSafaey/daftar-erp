/* How far this account's order rights reach, mirroring OrderAccessPolicy on the
   server. A permission says "you may write orders"; it never says whose, so the
   order page has to ask the same question the server asks before it offers a
   button: the caller's roles, the order's branch and who raised it.

   The server decides from role names, so this does too, and the two must stay in
   step: admins and the general manager anywhere, a branch manager inside the
   branch on their employee record, everyone else only their own. */

import { useQuery } from '@tanstack/react-query'
import { api, type Paged } from './api'
import { useAuth } from './auth'
import type { Employee, Order } from './types'

export type OrderScope = 'any' | 'branch' | 'own' | 'none'

export function orderScope(roles: string[]): OrderScope {
  const has = (role: string) => roles.some((r) => r.toLowerCase() === role.toLowerCase())
  if (has('SuperAdmin') || has('Admin') || has('GeneralManager')) return 'any'
  if (has('BranchManager')) return 'branch'
  return roles.length > 0 ? 'own' : 'none'
}

export function useOrderAccess() {
  const { user, can } = useAuth()
  const scope = orderScope(user?.roles ?? [])

  /* A branch manager's branch lives on their employee record. Only that scope
     needs it, and the branch manager holds employees.read. */
  const mine = useQuery({
    queryKey: ['employees', 'me', user?.id],
    queryFn: () => api.get<Paged<Employee>>('/employees', { pageSize: 200 }),
    enabled: scope === 'branch' && can('employees.read'),
  })

  /* The session carries the branch now; the employee record stays as the
     fallback for a session minted before the field existed. */
  const branchId =
    scope === 'branch'
      ? (user?.branchId ?? mine.data?.items.find((e: Employee) => e.userId === user?.id && e.isActive)?.branchId ?? null)
      : null

  /* Until the order carries who raised it, "own" cannot be answered, so the
     answer is no: better a missing button than a button that answers 403. */
  const mayModify = (order: Pick<Order, 'branchId' | 'createdBy'>): boolean => {
    if (scope === 'any') return true
    const own = !!order.createdBy && order.createdBy === user?.id
    if (scope === 'branch') return own || (!!branchId && order.branchId === branchId)
    if (scope === 'own') return own
    return false
  }

  return { scope, branchId, mayModify, loading: scope === 'branch' && mine.isLoading }
}
