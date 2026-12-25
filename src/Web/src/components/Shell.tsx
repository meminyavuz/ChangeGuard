import { useEffect, useState, type ReactNode } from 'react'
import { Link, NavLink, useLocation } from 'react-router'
import { roleNames } from '../labels'
import { useSession } from '../session'
import { Icon } from './Icon'
import { QuickSearch } from './QuickSearch'

/** The frame around every page of a signed-in user. */
export function Shell({ decisionCount, unreadCount, children }: { decisionCount: number; unreadCount: number; children: ReactNode }) {
  const { user, signOut } = useSession()
  const { pathname } = useLocation()
  const [searching, setSearching] = useState(false)
  // Remembers the page, so that the menu closes by itself when another one opens. Only used on small screens.
  const [menuOpenOn, setMenuOpenOn] = useState<string | null>(null)
  const menuOpen = menuOpenOn === pathname

  useEffect(() => {
    function onKeyDown(event: KeyboardEvent) {
      if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k') {
        event.preventDefault()
        setSearching(true)
      } else if (event.key === 'Escape') {
        setMenuOpenOn(null)
      }
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [])

  const { email, roles } = user!
  return (
    <div className="shell">
      <header className="bar">
        <button type="button" className="plain" aria-label="Menü" aria-expanded={menuOpen} aria-controls="menu"
          onClick={() => setMenuOpenOn(menuOpen ? null : pathname)}><Icon name="menu" /></button>
        <Link to="/" className="brand">ChangeGuard</Link>
        <button type="button" className="plain" aria-label="Hızlı arama" onClick={() => setSearching(true)}><Icon name="search" /></button>
      </header>
      {menuOpen && <div className="shade" onClick={() => setMenuOpenOn(null)} />}
      <div id="menu" className={menuOpen ? 'side open' : 'side'}>
        <Link to="/" className="brand">ChangeGuard</Link>
        <button type="button" className="quick" onClick={() => setSearching(true)}>
          <Icon name="search" /> <span>Ara veya git</span> <kbd>Ctrl K</kbd>
        </button>
        <nav aria-label="Ana menü">
          <NavLink to="/" end><Icon name="home" /> Ana sayfa</NavLink>
          <NavLink to="/change-requests"><Icon name="requests" /> Talepler</NavLink>
          <NavLink to="/catalog"><Icon name="asset" /> Katalog</NavLink>
          {roles.includes('Approver') && (
            <NavLink to="/approvals">
              <Icon name="approvals" /> Onayını bekleyenler
              {decisionCount > 0 && <span className="count">{decisionCount}</span>}
            </NavLink>
          )}
          <NavLink to="/notifications">
            <Icon name="bell" /> Bildirimler
            {unreadCount > 0 && <span className="count">{unreadCount}</span>}
          </NavLink>
        </nav>
        {roles.includes('Admin') && (
          <nav aria-labelledby="management">
            <small id="management">Yönetim</small>
            <NavLink to="/admin/users"><Icon name="users" /> Kullanıcılar</NavLink>
            <NavLink to="/admin/clients"><Icon name="machine" /> Makine hesapları</NavLink>
            <NavLink to="/admin/audit"><Icon name="audit" /> Denetim kayıtları</NavLink>
          </nav>
        )}
        <Link to="/change-requests/new" className="button bright"><Icon name="plus" /> Yeni talep</Link>
        <div className="person">
          <span className="avatar" aria-hidden="true">{email.charAt(0).toLocaleUpperCase('tr')}</span>
          <div>
            <span className="user" title={email}>{email}</span>
            <small>{roles.map((role) => roleNames[role] ?? role).join(', ')}</small>
          </div>
          <button type="button" className="plain" aria-label="Çıkış yap" title="Çıkış yap" onClick={signOut}><Icon name="signOut" /></button>
        </div>
      </div>
      <main>{children}</main>
      {searching && <QuickSearch onClose={() => setSearching(false)} />}
    </div>
  )
}
