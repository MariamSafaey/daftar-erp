/* Which permission a screen needs, keyed by the path the sidebar uses.
   The sidebar reads the same list from its own items; this map exists so a
   screen opened by URL can be refused before it renders anything, instead of
   showing a page title over an error. */

export const ROUTE_PERMISSIONS: Record<string, string> = {
  '/orders': 'orders.read',
  '/customers': 'orders.read',
  '/catalogue': 'products.read',
  '/stock': 'stock.read',
  '/approvals': 'approvals.read',
  '/audit': 'audit.read',
  '/reports': 'reports.read',
  '/org': 'branches.read',
  '/employees': 'employees.read',
  '/users': 'users.read',
  '/roles': 'roles.read',
  '/ceilings': 'roles.read',
}

/** The permission a path needs, including the detail screens under a list. */
export function permissionForPath(pathname: string): string | undefined {
  if (ROUTE_PERMISSIONS[pathname]) return ROUTE_PERMISSIONS[pathname]
  const parent = Object.keys(ROUTE_PERMISSIONS)
    .filter((path) => pathname.startsWith(`${path}/`))
    .sort((a, b) => b.length - a.length)[0]
  return parent ? ROUTE_PERMISSIONS[parent] : undefined
}
