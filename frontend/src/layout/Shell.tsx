import { useEffect, useRef, useState } from 'react'
import { NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { AnimatePresence, motion } from 'motion/react'
import {
  BarChart3,
  Bell,
  BookOpen,
  Boxes,
  Building2,
  ChevronsUpDown,
  Gauge,
  LayoutDashboard,
  LogOut,
  Menu,
  ReceiptText,
  ScrollText,
  ShieldCheck,
  UserCog,
  Users,
  UsersRound,
} from 'lucide-react'
import { api, type Paged } from '../lib/api'
import { useAuth } from '../lib/auth'
import { ScrollTrigger } from '../lib/gsap'
import { scrollToTop, useSmoothScroll } from '../lib/smooth-scroll'
import { useSectionReveal } from '../lib/reveal'
import { useRealtime } from '../lib/realtime'
import { hasDictKey, useEnumLabel, useI18n, type DictKey } from '../lib/i18n'
import { initials, relative } from '../lib/format'
import type { Notification } from '../lib/types'

type NavItem = { to: string; label: DictKey; icon: typeof LayoutDashboard; permission?: string; end?: boolean }
type NavGroup = { label: DictKey; items: NavItem[] }

const groups: NavGroup[] = [
  {
    label: 'nav.group.operations',
    items: [
      { to: '/', label: 'nav.dashboard', icon: LayoutDashboard, end: true },
      { to: '/orders', label: 'nav.orders', icon: ReceiptText, permission: 'orders.read' },
      { to: '/customers', label: 'nav.customers', icon: UsersRound, permission: 'orders.read' },
      { to: '/catalogue', label: 'nav.catalogue', icon: BookOpen, permission: 'products.read' },
      { to: '/stock', label: 'nav.stock', icon: Boxes, permission: 'stock.read' },
    ],
  },
  {
    label: 'nav.group.governance',
    items: [
      { to: '/approvals', label: 'nav.approvals', icon: ShieldCheck, permission: 'approvals.read' },
      { to: '/audit', label: 'nav.audit', icon: ScrollText, permission: 'audit.read' },
      { to: '/reports', label: 'nav.reports', icon: BarChart3, permission: 'reports.read' },
    ],
  },
  {
    label: 'nav.group.admin',
    items: [
      { to: '/org', label: 'nav.org', icon: Building2, permission: 'branches.read' },
      { to: '/employees', label: 'nav.employees', icon: Users, permission: 'employees.read' },
      { to: '/users', label: 'nav.users', icon: UserCog, permission: 'users.read' },
      { to: '/roles', label: 'nav.roles', icon: ShieldCheck, permission: 'roles.read' },
      { to: '/ceilings', label: 'nav.ceilings', icon: Gauge, permission: 'roles.read' },
    ],
  },
]

const titles: Record<string, DictKey> = {
  '/': 'nav.dashboard',
  '/orders': 'nav.orders',
  '/customers': 'nav.customers',
  '/catalogue': 'nav.catalogue',
  '/stock': 'nav.stock',
  '/approvals': 'nav.approvals',
  '/audit': 'nav.audit',
  '/reports': 'nav.reports',
  '/org': 'nav.org',
  '/employees': 'nav.employees',
  '/users': 'nav.users',
  '/roles': 'nav.roles',
}

const FOCUSABLE =
  'a[href], button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])'

/** Everything inside the sheet a keyboard can land on, in DOM order. */
function focusablesIn(root: HTMLElement | null): HTMLElement[] {
  if (!root) return []
  return Array.from(root.querySelectorAll<HTMLElement>(FOCUSABLE)).filter((el) => el.offsetParent !== null)
}

function Brand() {
  const { t } = useI18n()
  return (
    <div className="brand">
      <span className="brand__mark">
        <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7">
          <path d="M5 4.5h10.5A2.5 2.5 0 0 1 18 7v13H7.5A2.5 2.5 0 0 1 5 17.5V4.5Z" />
          <path d="M8.5 9h6M8.5 12.5h6M8.5 16h3.5" strokeWidth="1.4" />
        </svg>
      </span>
      <div>
        <div className="brand__name">{t('app.name')}</div>
        <div className="brand__meta">DAFTAR · ERP</div>
      </div>
    </div>
  )
}

function NotificationBell() {
  const { t, lang } = useI18n()
  const label = useEnumLabel()
  const [open, setOpen] = useState(false)
  const ref = useRef<HTMLDivElement>(null)
  const qc = useQueryClient()

  const { data } = useQuery({
    queryKey: ['notifications', 'bell'],
    queryFn: () => api.get<Paged<Notification>>('/notifications', { pageSize: 8 }),
    refetchInterval: 60_000,
  })

  useEffect(() => {
    const onClick = (e: MouseEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node)) setOpen(false)
    }
    document.addEventListener('mousedown', onClick)
    return () => document.removeEventListener('mousedown', onClick)
  }, [])

  /* A notification carries a reason code and its facts now, so the inbox reads
     in Arabic instead of showing the server's English sentence. Rows written
     before the code existed keep their stored text. */
  const notifTitle = (n: Notification) => {
    // A decision has to say what the decision was. The API sends the outcome as
    // a fact when it carries one; until it does, the title stays generic rather
    // than being guessed from the stored English wording.
    const decision = n.details?.decision
    if (decision && hasDictKey(`notif.decision.${decision}`)) {
      return t(`notif.decision.${decision}` as never)
    }
    return hasDictKey(`notif.type.${n.type}`) ? t(`notif.type.${n.type}` as never) : n.title
  }

  const isolate = (text: string) =>
    text.replace(/-?[A-Za-z0-9][A-Za-z0-9.\-]*/g, (m) => `\u2068${m}\u2069`)

  const notifBody = (n: Notification) => {
    const code = n.reasonCode ?? null
    const details = n.details ?? {}
    const reason = (() => {
      if (!code) return null
      const key = `notifications.${code}`
      if (!hasDictKey(key)) return null
      const vars: Record<string, string> = {}
      for (const [k, v] of Object.entries(details)) {
        vars[k] = k === 'roleName' || k === 'orderStatus' || k === 'movementType' ? label(v) : v
      }
      return isolate(t(key as never, vars).replace(/\{\{(\w+)\}\}/g, '—'))
    })()

    if (!reason) return n.body

    // A decision says what was decided and what it was about, in one line. The
    // reviewer's name is data: printed as stored, and left out when absent.
    const decision = details.decision
    if (decision && hasDictKey(`notif.decided.${decision}`)) {
      const line = t(`notif.decided.${decision}` as never, { reason })
      const by = details.decidedBy?.trim()
      return by ? `${line}${t('notif.decided.by', { name: isolate(by) })}` : line
    }
    return reason
  }

  const unread = data?.items.filter((n) => !n.isRead).length ?? 0

  const markRead = async (id: string) => {
    await api.post(`/notifications/${id}/read`)
    qc.invalidateQueries({ queryKey: ['notifications'] })
  }

  const markAll = async () => {
    await api.post('/notifications/read-all')
    qc.invalidateQueries({ queryKey: ['notifications'] })
  }

  return (
    <div ref={ref} style={{ position: 'relative' }}>
      <button className="iconbtn" onClick={() => setOpen((v) => !v)} aria-label={t('nav.notifications')}>
        <Bell />
        {unread > 0 ? <span className="iconbtn__dot">{unread}</span> : null}
      </button>
      <AnimatePresence>
        {open ? (
          <motion.div
            className="popover"
            initial={{ opacity: 0, y: -6, scale: 0.98 }}
            animate={{ opacity: 1, y: 0, scale: 1 }}
            exit={{ opacity: 0, y: -6, scale: 0.98 }}
            transition={{ duration: 0.16, ease: [0.23, 1, 0.32, 1] }}
          >
            <div className="popover__head">
              <span style={{ fontSize: 'var(--fs-sm)', fontWeight: 500 }}>{t('nav.notifications')}</span>
              {unread > 0 ? (
                <button className="linkish" style={{ fontSize: 'var(--fs-2xs)' }} onClick={markAll}>
                  {lang === 'ar' ? 'تعليم الكل كمقروء' : 'Mark all read'}
                </button>
              ) : null}
            </div>
            <div className="popover__list">
              {data && data.items.length > 0 ? (
                data.items.map((n) => (
                  <button
                    key={n.id}
                    className={`notif${n.isRead ? '' : ' notif--unread'}`}
                    style={{ width: '100%', textAlign: 'start' }}
                    onClick={() => !n.isRead && markRead(n.id)}
                  >
                    <div>
                      <div className="notif__title">{notifTitle(n)}</div>
                      <div className="notif__body">{notifBody(n)}</div>
                      <div className="notif__time">{relative(n.createdAt, lang)}</div>
                    </div>
                  </button>
                ))
              ) : (
                <div className="empty" style={{ padding: '32px 16px' }}>
                  <div className="empty__body">{lang === 'ar' ? 'لا توجد إشعارات' : 'No notifications'}</div>
                </div>
              )}
            </div>
          </motion.div>
        ) : null}
      </AnimatePresence>
    </div>
  )
}

export default function Shell() {
  useRealtime()
  const { t, lang, setLang } = useI18n()
  const { user, logout, can } = useAuth()
  const location = useLocation()
  const navigate = useNavigate()
  useSmoothScroll()
  useSectionReveal(location.pathname)

  /* mobile navigation drawer */
  const label = useEnumLabel()
  const [navOpen, setNavOpen] = useState(false)
  const navRef = useRef<HTMLDivElement>(null)
  const menuBtnRef = useRef<HTMLButtonElement>(null)
  const restoreFocus = useRef(false)

  /* The sheet covers the page, so closing it with Escape or a backdrop tap hands
     the keyboard back to the button that opened it; a route change closes it
     without moving focus, since the reader has just arrived somewhere new. */
  const closeNav = () => {
    restoreFocus.current = true
    setNavOpen(false)
  }

  useEffect(() => {
    restoreFocus.current = false
    setNavOpen(false)
  }, [location.pathname])
  useEffect(() => {
    if (!navOpen) return
    // Focus goes into the sheet on open, Tab stays inside it, and the controls
    // behind it (language toggle, bell, page) never take focus while it is up.
    const first = navRef.current?.querySelector<HTMLElement>('.nav a[href]')
    ;(first ?? focusablesIn(navRef.current)[0])?.focus({ preventScroll: true })
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        closeNav()
        return
      }
      if (e.key !== 'Tab') return
      const items = focusablesIn(navRef.current)
      if (items.length === 0) return
      const firstItem = items[0]
      const lastItem = items[items.length - 1]
      const active = document.activeElement as HTMLElement | null
      if (!active || !navRef.current?.contains(active)) {
        e.preventDefault()
        ;(e.shiftKey ? lastItem : firstItem).focus()
        return
      }
      if (e.shiftKey && active === firstItem) {
        e.preventDefault()
        lastItem.focus()
      } else if (!e.shiftKey && active === lastItem) {
        e.preventDefault()
        firstItem.focus()
      }
    }
    document.addEventListener('keydown', onKey)
    document.body.style.overflow = 'hidden'
    return () => {
      document.removeEventListener('keydown', onKey)
      document.body.style.overflow = ''
    }
  }, [navOpen])
  useEffect(() => {
    if (navOpen || !restoreFocus.current) return
    restoreFocus.current = false
    menuBtnRef.current?.focus({ preventScroll: true })
  }, [navOpen])
  useEffect(() => {
    scrollToTop()
    const id = window.setTimeout(() => ScrollTrigger.refresh(), 340)
    return () => window.clearTimeout(id)
  }, [location.pathname])
  const { data: pending } = useQuery({
    queryKey: ['approvals', 'pending-count'],
    queryFn: () => api.get<Paged<unknown>>('/approvals', { status: 'Pending', pageSize: 1 }),
    enabled: can('approvals.read'),
    refetchInterval: 60_000,
  })

  const title = (() => {
    if (titles[location.pathname]) return titles[location.pathname]
    const match = Object.keys(titles)
      .filter((k) => k !== '/' && location.pathname.startsWith(k))
      .sort((a, b) => b.length - a.length)[0]
    return match ? titles[match] : 'nav.dashboard'
  })()

  const onSignOut = async () => {
    await logout()
    navigate('/login', { replace: true })
  }

  return (
    <div className={`shell${navOpen ? ' shell--nav-open' : ''}`}>
      <button
        type="button"
        className="navscrim"
        aria-label={lang === 'ar' ? 'إغلاق القائمة' : 'Close menu'}
        tabIndex={navOpen ? 0 : -1}
        // The backdrop closes the sheet but must not take focus itself: it becomes
        // unfocusable as the sheet closes, which would strand focus on the body
        // instead of the menu button the reader came from.
        onMouseDown={(e) => e.preventDefault()}
        onClick={closeNav}
      />
      <div className="navdrawer" ref={navRef}>
        <aside className="sidebar" id="app-nav">
        <Brand />

        <button className="workspace">
          <span className="workspace__avatar">{initials(user?.fullName)}</span>
          <div style={{ minWidth: 0 }}>
            <div className="workspace__name">{lang === 'ar' ? 'شركة دفتر' : 'Daftar Trading'}</div>
            <div className="workspace__role">{user?.roles.map((r) => label(r)).join(' · ')}</div>
          </div>
          <ChevronsUpDown size={14} style={{ marginInlineStart: 'auto', color: 'var(--ink-300)' }} />
        </button>

        <nav className="nav" data-lenis-prevent>
          {groups.map((group) => {
            const visible = group.items.filter((item) => !item.permission || can(item.permission))
            if (visible.length === 0) return null
            return (
              <div className="nav__group" key={group.label}>
                <div className="nav__label">{t(group.label)}</div>
                {visible.map((item) => {
                  const Icon = item.icon
                  const isActive = item.end
                    ? location.pathname === item.to
                    : location.pathname === item.to || location.pathname.startsWith(`${item.to}/`)
                  return (
                    <NavLink
                      key={item.to}
                      to={item.to}
                      end={item.end}
                      className={`nav__item${isActive ? ' nav__item--active' : ''}`}
                      // Choosing the page you are already on changes no pathname, so
                      // the close that rides on a route change never fires; close the
                      // sheet here instead, and hand the keyboard back to the menu.
                      onClick={() => {
                        if (location.pathname === item.to) closeNav()
                      }}
                    >
                      <Icon />
                      <span>{t(item.label)}</span>
                      {item.to === '/approvals' && pending && pending.totalCount > 0 ? (
                        <span className="nav__badge num">{pending.totalCount}</span>
                      ) : null}
                    </NavLink>
                  )
                })}
              </div>
            )
          })}
        </nav>

        <div className="sidebar__foot">
          <div className="userchip">
            <span className="avatar">{initials(user?.fullName)}</span>
            <div style={{ minWidth: 0 }}>
              <div className="userchip__name">{user?.fullName}</div>
              <div className="userchip__role">{user?.email}</div>
            </div>
            <button className="userchip__out" onClick={onSignOut} title={t('nav.signout')}>
              <LogOut size={15} />
            </button>
          </div>
        </div>
      </aside>
      </div>

      <div className="main">
        <header className="topbar">
          <button
            type="button"
            className="topbar__menu"
            ref={menuBtnRef}
            aria-label={lang === 'ar' ? 'القائمة' : 'Menu'}
            aria-expanded={navOpen}
            aria-controls="app-nav"
            onClick={() => setNavOpen(true)}
          >
            <Menu size={18} />
          </button>
          <div>
            <div className="topbar__crumb">{t('app.tagline')}</div>
            <div className="topbar__title">{t(title)}</div>
          </div>
          <div className="topbar__actions">
            <div className="langtoggle">
              <button aria-pressed={lang === 'ar'} onClick={() => setLang('ar')}>
                ع
              </button>
              <button aria-pressed={lang === 'en'} onClick={() => setLang('en')}>
                EN
              </button>
            </div>
            <NotificationBell />
          </div>
        </header>

        <AnimatePresence mode="wait">
          <motion.main
            className="page"
            key={location.pathname}
            initial={{ opacity: 0, y: 8 }}
            animate={{ opacity: 1, y: 0 }}
            exit={{ opacity: 0, y: -4 }}
            transition={{ duration: 0.22, ease: [0.23, 1, 0.32, 1] }}
          >
            <Outlet />
          </motion.main>
        </AnimatePresence>
      </div>
    </div>
  )
}
