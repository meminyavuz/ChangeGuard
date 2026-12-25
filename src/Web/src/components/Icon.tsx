// Drawn on a 24 x 24 grid with one stroke width, so that they look like one family.
const paths = {
  home: 'M4 11 12 4l8 7M6 9.5V20h12V9.5M10 20v-5h4v5',
  requests: 'M7 4h10a1 1 0 0 1 1 1v15H6V5a1 1 0 0 1 1-1M9 9h6M9 13h6M9 17h3',
  approvals: 'M12 3 5 6v5c0 4.5 3 7.7 7 9 4-1.3 7-4.5 7-9V6zM9 12l2.2 2.2L15 10',
  asset: 'M12 3 4.5 7v10L12 21l7.5-4V7zM4.5 7 12 11l7.5-4M12 11v10',
  search: 'M11 5a6 6 0 1 0 0 12 6 6 0 0 0 0-12M15.5 15.5 20 20',
  plus: 'M12 5v14M5 12h14',
  menu: 'M4 7h16M4 12h16M4 17h16',
  signOut: 'M14 4H6v16h8M10 12h10M17 9l3 3-3 3',
  arrow: 'M5 12h14M13 6l6 6-6 6',
}

export type IconName = keyof typeof paths

/** Only decoration: the text next to it, or the label of the button, says what it means. */
export function Icon({ name }: { name: IconName }) {
  return (
    <svg className="icon" viewBox="0 0 24 24" aria-hidden="true">
      <path d={paths[name]} />
    </svg>
  )
}
