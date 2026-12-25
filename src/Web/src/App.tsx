import { useEffect, useRef } from 'react'
import { Link, Navigate, Route, Routes, useLocation } from 'react-router'
import { Shell } from './components/Shell'
import { useDecisions } from './hooks'
import { ApprovalsPage } from './pages/ApprovalsPage'
import { AssetPage } from './pages/AssetPage'
import { CatalogPage } from './pages/CatalogPage'
import { ChangeRequestPage } from './pages/ChangeRequestPage'
import { ChangeRequestsPage } from './pages/ChangeRequestsPage'
import { ForgotPasswordPage, RegisterPage } from './pages/EmailCodePage'
import { HomePage } from './pages/HomePage'
import { NewAssetPage } from './pages/NewAssetPage'
import { NewChangeRequestPage } from './pages/NewChangeRequestPage'
import { SignInPage } from './pages/SignInPage'
import { useSession } from './session'

export function App() {
  const { user } = useSession()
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

  return <SignedIn />
}

function SignedIn() {
  const { pathname } = useLocation()
  const decisions = useDecisions()
  const { reload } = decisions
  // Other people work at the same time, so the number in the menu is renewed with every page.
  const shown = useRef(pathname)
  useEffect(() => {
    if (shown.current !== pathname) reload()
    shown.current = pathname
  }, [reload, pathname])

  return (
    <Shell decisionCount={decisions.items?.length ?? 0}>
      <Routes>
        <Route path="/" element={<HomePage decisions={decisions} />} />
        <Route path="/register" element={<Navigate to="/" replace />} />
        <Route path="/forgot-password" element={<Navigate to="/" replace />} />
        <Route path="/approvals" element={<ApprovalsPage decisions={decisions} />} />
        <Route path="/change-requests" element={<ChangeRequestsPage />} />
        <Route path="/change-requests/new" element={<NewChangeRequestPage />} />
        <Route path="/change-requests/:id" element={<ChangeRequestPage onChange={reload} />} />
        <Route path="/catalog" element={<CatalogPage />} />
        <Route path="/catalog/new" element={<NewAssetPage />} />
        <Route path="/catalog/:id" element={<AssetPage />} />
        <Route path="*" element={<NotFound />} />
      </Routes>
    </Shell>
  )
}

function NotFound() {
  return (
    <>
      <h1>Sayfa bulunamadı</h1>
      <p><Link to="/">Ana sayfaya dön</Link></p>
    </>
  )
}
