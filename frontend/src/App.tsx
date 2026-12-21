import { Navigate, Route, Routes } from 'react-router-dom'
import { AuthProvider, useAuth } from './lib/auth'
import { I18nProvider } from './lib/i18n'
import { ToastProvider } from './ui/primitives'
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
              <Route path="/orders" element={<Orders />} />
              {/* Creating an order is a dialog on the list; /orders/new is a link
                  people (and old bookmarks) still type, so it must not be read as
                  an order whose id is "new". */}
              <Route path="/orders/new" element={<Navigate to="/orders" replace />} />
              <Route path="/orders/:id" element={<OrderDetail />} />
              <Route path="/customers" element={<Customers />} />
              <Route path="/catalogue" element={<Catalogue />} />
              <Route path="/stock" element={<Stock />} />
              <Route path="/approvals" element={<Approvals />} />
              <Route path="/audit" element={<Audit />} />
              <Route path="/reports" element={<Reports />} />
              <Route path="/org" element={<Org />} />
              <Route path="/employees" element={<Employees />} />
              <Route path="/users" element={<Users />} />
              <Route path="/roles" element={<Roles />} />
              <Route path="/ceilings" element={<Ceilings />} />
            </Route>
            <Route path="*" element={<Navigate to="/" replace />} />
          </Routes>
        </ToastProvider>
      </AuthProvider>
    </I18nProvider>
  )
}
