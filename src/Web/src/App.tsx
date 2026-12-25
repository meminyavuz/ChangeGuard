import { Link, Navigate, NavLink, Route, Routes } from 'react-router'
import { ChangeRequestPage } from './pages/ChangeRequestPage'
import { ChangeRequestsPage } from './pages/ChangeRequestsPage'
import { ForgotPasswordPage, RegisterPage } from './pages/EmailCodePage'
import { NewChangeRequestPage } from './pages/NewChangeRequestPage'
import { SignInPage } from './pages/SignInPage'
import { useSession } from './session'

export function App() {
  const { user, signOut } = useSession()
  if (!user) {
    return (
      <Routes>
        <Route path="/register" element={<RegisterPage />} />
        <Route path="/forgot-password" element={<ForgotPasswordPage />} />
        {/* The address stays the same, so the user continues there after signing in. */}
        <Route path="*" element={<SignInPage />} />
      </Routes>
    )
  }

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
          <Route path="/register" element={<Navigate to="/" replace />} />
          <Route path="/forgot-password" element={<Navigate to="/" replace />} />
          <Route path="/change-requests" element={<ChangeRequestsPage />} />
          <Route path="/change-requests/new" element={<NewChangeRequestPage />} />
          <Route path="/change-requests/:id" element={<ChangeRequestPage />} />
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
