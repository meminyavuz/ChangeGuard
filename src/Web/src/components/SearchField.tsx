import { useEffect, useState } from 'react'
import { useDebounced } from '../hooks'
import { Icon } from './Icon'

/** Searches after a pause in typing. The value comes from the address of the page. */
export function SearchField({ label, value, onSearch }: { label: string; value: string; onSearch: (text: string) => void }) {
  const [text, setText] = useState(value)
  const settled = useDebounced(text.trim())

  useEffect(() => {
    if (settled !== value) onSearch(settled)
    // Only when the user typed something, not when the address changes.
  }, [settled])

  // The address changed without this field, for example through the menu.
  useEffect(() => {
    if (value !== settled) setText(value)
  }, [value])

  return (
    <div className="search-line">
      <Icon name="search" />
      <input type="search" aria-label={label} placeholder={label} maxLength={200} value={text}
        onChange={(event) => setText(event.target.value)} />
    </div>
  )
}
