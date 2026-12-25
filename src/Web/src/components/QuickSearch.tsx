import { useEffect, useRef, useState, type KeyboardEvent } from 'react'
import { useNavigate } from 'react-router'
import type { Asset, ChangeRequest, Page } from '../api'
import { useDebounced, useLoad } from '../hooks'
import { assetTypeName, requestStatusNames } from '../labels'
import { useSession } from '../session'
import { ErrorMessage } from './ErrorMessage'
import { Icon, type IconName } from './Icon'

type Item = { key: string; icon: IconName; title: string; detail: string; to: string }

const lower = (text: string) => text.toLocaleLowerCase('tr')

/** Finds pages, change requests and assets from everywhere, also without a mouse. */
export function QuickSearch({ onClose }: { onClose: () => void }) {
  const { user } = useSession()
  const navigate = useNavigate()
  const dialog = useRef<HTMLDialogElement>(null)
  const [text, setText] = useState('')
  const [active, setActive] = useState(0)
  const search = useDebounced(text.trim())

  useEffect(() => { dialog.current!.showModal() }, [])

  const query = search && new URLSearchParams({ pageSize: '5', search })
  const requests = useLoad<Page<ChangeRequest>>(query && `/api/change-requests?${query}`)
  const assets = useLoad<Page<Asset>>(query && `/api/assets?${query}`)
  const error = requests.error ?? assets.error
  const loading = text.trim() !== search || (search !== '' && !error && (!requests.data || !assets.data))

  const pages: Item[] = [
    { key: 'home', icon: 'home', title: 'Ana sayfa', detail: 'Etki sorgula, işlerini gör', to: '/' },
    { key: 'new', icon: 'plus', title: 'Yeni talep', detail: 'Değişiklik talebi aç', to: '/change-requests/new' },
    { key: 'requests', icon: 'requests', title: 'Talepler', detail: 'Bütün değişiklik talepleri', to: '/change-requests' },
    { key: 'catalog', icon: 'asset', title: 'Katalog', detail: 'Bütün varlıklar', to: '/catalog' },
    { key: 'notifications', icon: 'bell', title: 'Bildirimler', detail: 'Bildirimler ve takip ettiğin ekipler', to: '/notifications' },
  ]
  if (user!.roles.includes('Approver')) {
    pages.push({ key: 'approvals', icon: 'approvals', title: 'Onayını bekleyenler', detail: 'Kararını bekleyen talepler', to: '/approvals' })
  }
  if (user!.roles.includes('Admin')) {
    pages.push(
      { key: 'users', icon: 'users', title: 'Kullanıcılar', detail: 'Rol ver veya geri al', to: '/admin/users' },
      { key: 'clients', icon: 'machine', title: 'Makine hesapları', detail: 'CI bağlantıları', to: '/admin/clients' },
      { key: 'audit', icon: 'audit', title: 'Denetim kayıtları', detail: 'Kim, neyi, ne zaman yaptı', to: '/admin/audit' })
  }
  const items: Item[] = [
    ...pages.filter((page) => lower(page.title).includes(lower(text.trim()))),
    ...(requests.data?.items ?? []).map((item): Item => ({
      key: item.id, icon: 'requests', title: item.title, detail: `Talep, ${requestStatusNames[item.status]}`,
      to: `/change-requests/${item.id}`,
    })),
    ...(assets.data?.items ?? []).map((asset): Item => ({
      key: asset.id, icon: 'asset', title: asset.name, detail: `${assetTypeName(asset.type)}, ${asset.ownerTeam}`,
      to: `/catalog/${asset.id}`,
    })),
  ]
  const current = Math.min(active, items.length - 1)

  function go(item: Item | undefined) {
    if (!item) return
    onClose()
    navigate(item.to)
  }

  function onKeyDown(event: KeyboardEvent) {
    const step = { ArrowDown: 1, ArrowUp: -1 }[event.key]
    if (step && items.length > 0) {
      event.preventDefault()
      setActive((current + step + items.length) % items.length)
    } else if (event.key === 'Enter') {
      event.preventDefault()
      go(items[current])
    }
  }

  return (
    <dialog ref={dialog} className="quick-search" aria-label="Hızlı arama" onClose={onClose}
      // A click on the dialog itself, and not on something in it, is a click next to the box.
      onClick={(event) => { if (event.target === dialog.current) onClose() }}>
      <div>
        <div className="search-line">
          <Icon name="search" />
          <input type="search" role="combobox" aria-label="Talep, varlık veya sayfa ara" aria-expanded="true" aria-controls="found"
            aria-activedescendant={items[current] && `found-${items[current].key}`} autoFocus maxLength={200}
            placeholder="Talep, varlık veya sayfa ara" value={text} onKeyDown={onKeyDown}
            onChange={(event) => { setText(event.target.value); setActive(0) }} />
          <kbd>Esc</kbd>
        </div>
        {error && <ErrorMessage message={error.message} />}
        <ul id="found" role="listbox" aria-label="Sonuçlar">
          {items.map((item, index) => (
            <li key={item.key} id={`found-${item.key}`} role="option" aria-selected={index === current}
              onMouseMove={() => setActive(index)} onClick={() => go(item)}>
              <Icon name={item.icon} />
              <span><strong>{item.title}</strong> <span className="muted">{item.detail}</span></span>
            </li>
          ))}
        </ul>
        <p role="status" className="muted">{loading ? 'Aranıyor…' : !error && items.length === 0 ? 'Sonuç yok.' : ''}</p>
      </div>
    </dialog>
  )
}
