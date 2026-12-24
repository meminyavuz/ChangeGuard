import { Link, Navigate, NavLink, Route, Routes } from 'react-router'
import { ChangeRequestsPage } from './pages/ChangeRequestsPage'
import { SignInPage } from './pages/SignInPage'
import { useSession } from './session'

export function App() {
  const { user, signOut } = useSession()
  // The address stays the same, so the user continues there after signing in.
  if (!user) return <SignInPage />

  return (
    <>
      <header className="top">
        <Link to="/" className="brand">ChangeGuard</Link>
        <nav>
          <NavLink to="/change-requests">Değişiklik talepleri</NavLink>
        </nav>
        <span className="user">{user.email}</span>
        <button type="button" onClick={signOut}>Çıkış yap</button>
      </header>
      <main>
        <Routes>
          <Route path="/" element={<Navigate to="/change-requests" replace />} />
          <Route path="/change-requests" element={<ChangeRequestsPage />} />
          <Route path="*" element={<NotFound />} />
        </Routes>
      </main>
    </>
  )
}

function NotFound() {
  return (
    <>
      <h1>Sayfa bulunamadı</h1>
      <p><Link to="/">Taleplere dön</Link></p>
    </>
  )
}
