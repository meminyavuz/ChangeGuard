import type { ReactNode } from 'react'

/** The page of a visitor: what ChangeGuard does on one side, the form on the other. */
export function AccountLayout({ title, children }: { title: string; children: ReactNode }) {
  return (
    <div className="account">
      <aside>
        <p className="brand">ChangeGuard</p>
        <p className="promise">Bir değişikliğin neyi etkileyeceğini yayına almadan önce gör.</p>
        <ol className="example" aria-hidden="true">
          <li><span className="changed">Stok tablosu</span></li>
          <li><span>Stok servisi</span></li>
          <li><span>Sepet servisi</span><span>Sipariş servisi</span></li>
          <li><span>Kargo servisi</span></li>
        </ol>
      </aside>
      <main>
        <h1>{title}</h1>
        {children}
      </main>
    </div>
  )
}
