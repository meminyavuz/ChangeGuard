import type { Page } from '../api'

export function Pager({ list, onPage }: { list: Page<unknown>; onPage: (page: number) => void }) {
  const lastPage = Math.ceil(list.totalCount / list.pageSize)
  if (lastPage <= 1) return null

  return (
    <div className="pages">
      <button type="button" disabled={list.page <= 1} onClick={() => onPage(list.page - 1)}>Önceki</button>
      <span>Sayfa {list.page} / {lastPage}</span>
      <button type="button" disabled={list.page >= lastPage} onClick={() => onPage(list.page + 1)}>Sonraki</button>
    </div>
  )
}
