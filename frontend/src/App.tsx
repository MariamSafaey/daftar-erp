import { Navigate, Route, Routes, useLocation } from 'react-router-dom'
import { AuthProvider, useAuth } from './lib/auth'
import { permissionForPath } from './lib/route-access'
import { useI18n } from './lib/i18n'
import { I18nProvider } from './lib/i18n'
import { EmptyState, ToastProvider } from './ui/primitives'
import Shell from './layout/Shell'
import Login from './pages/Login'
import Dashboard from './pages/Dashboard'
import Catalogue from './pages/Catalogue'
import Stock from './pages/Stock'
import Orders from './pages/Orders'
import OrderDetail from './pages/OrderDetail'
import Customers from './pages/Customers'
import Approvals from './pages/Approvals'
import Audit from './pages/Audit'
import Reports from './pages/Reports'
import Users from './pages/Users'
import Roles from './pages/Roles'
import Ceilings from './pages/Ceilings'
import Org from './pages/Org'
import Employees from './pages/Employees'

function RequireAuth({ children }: { children: React.ReactNode }) {
  const { signedIn } = useAuth()
  if (!signedIn) return <Navigate to="/login" replace />
  return <>{children}</>
}

/** A screen this account cannot open says so on its own: no page title, no
 *  subtitle, nothing that reads as a page that half loaded. */
function Gate({ children }: { children: React.ReactNode }) {
  const { can } = useAuth()
  const { t } = useI18n()
  const permission = permissionForPath(useLocation().pathname)
  if (permission && !can(permission)) {
    return <EmptyState title={t('common.error.denied')} body={t('common.error.forbidden')} />
  }
  return <>{children}</>
}

export default function App() {
  return (
    <I18nProvider>
      <AuthProvider>
        <ToastProvider>
          <Routes>
            <Route path="/login" element={<Login />} />
            <Route
              element={
                <RequireAuth>
                  <Shell />
                </RequireAuth>
              }
            >
              <Route path="/" element={<Dashboard />} />
              <Route path="/orders" element={<Gate><Orders /></Gate>} />
              {/* Creating an order is a dialog on the list; /orders/new is a link
                  people (and old bookmarks) still type, so it must not be read as
                  an order whose id is "new". */}
              <Route path="/orders/new" element={<Navigate to="/orders" replace />} />
              <Route path="/orders/:id" element={<Gate><OrderDetail /></Gate>} />
              <Route path="/customers" element={<Gate><Customers /></Gate>} />
              <Route path="/catalogue" element={<Gate><Catalogue /></Gate>} />
              <Route path="/stock" element={<Gate><Stock /></Gate>} />
              <Route path="/approvals" element={<Gate><Approvals /></Gate>} />
              <Route path="/audit" element={<Gate><Audit /></Gate>} />
              <Route path="/reports" element={<Gate><Reports /></Gate>} />
              <Route path="/org" element={<Gate><Org /></Gate>} />
              <Route path="/employees" element={<Gate><Employees /></Gate>} />
              <Route path="/users" element={<Gate><Users /></Gate>} />
              <Route path="/roles" element={<Gate><Roles /></Gate>} />
              <Route path="/ceilings" element={<Gate><Ceilings /></Gate>} />
            </Route>
            <Route path="*" element={<Navigate to="/" replace />} />
          </Routes>
        </ToastProvider>
      </AuthProvider>
    </I18nProvider>
  )
}
