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
  bell: 'M6 16V11a6 6 0 0 1 12 0v5l1.5 2h-15zM10 20.5h4',
  check: 'M5 12.5 10 17 19 7.5',
  close: 'M6 6l12 12M18 6 6 18',
  users: 'M9 5a3.5 3.5 0 1 0 0 7 3.5 3.5 0 0 0 0-7M3 20c0-3.5 2.5-5.5 6-5.5s6 2 6 5.5M16 5.5a3.2 3.2 0 0 1 0 6M17.5 15c2.2.6 3.5 2.4 3.5 5',
  machine: 'M5 8h14v11H5zM12 8V4M9.5 12.5v1.5M14.5 12.5v1.5M2.5 12v3M21.5 12v3',
  audit: 'M12 4a8 8 0 1 0 0 16 8 8 0 0 0 0-16M12 8v4.5l3 2',
  arrow: 'M5 12h14M13 6l6 6-6 6',
  service: 'M4 5h16v5H4zM4 14h16v5H4zM7.5 7.5h.01M7.5 16.5h.01',
  database: 'M5 6c0-1.7 3.1-3 7-3s7 1.3 7 3-3.1 3-7 3-7-1.3-7-3M5 6v12c0 1.7 3.1 3 7 3s7-1.3 7-3V6M5 12c0 1.7 3.1 3 7 3s7-1.3 7-3',
  table: 'M4 5h16v14H4zM4 10h16M10 10v9M4 14.5h16',
  view: 'M3 12c2.5-4.5 5.5-6.5 9-6.5s6.5 2 9 6.5c-2.5 4.5-5.5 6.5-9 6.5s-6.5-2-9-6.5M12 9.3a2.7 2.7 0 1 0 0 5.4 2.7 2.7 0 0 0 0-5.4',
  report: 'M4 20h16M7 16v-5M12 16V5M17 16v-8',
  queue: 'M4 7h9M4 12h9M4 17h9M16 9l4 3-4 3',
  externalApi: 'M12 4a8 8 0 1 0 0 16 8 8 0 0 0 0-16M4 12h16M12 4c5 4.5 5 11.5 0 16M12 4c-5 4.5-5 11.5 0 16',
  application: 'M4 5h16v14H4zM4 9h16M7 7h.01M10 7h.01',
  file: 'M7 3h7l4 4v14H7zM14 3v4h4',
}

export type IconName = keyof typeof paths

const assetIcons: Record<string, IconName> = {
  Service: 'service', Database: 'database', Table: 'table', View: 'view', Report: 'report',
  Queue: 'queue', ExternalApi: 'externalApi', Application: 'application', File: 'file',
}

export const AssetIcon = ({ type }: { type: string }) => <Icon name={assetIcons[type] ?? 'asset'} />

/** Only decoration: the text next to it, or the label of the button, says what it means. */
export function Icon({ name }: { name: IconName }) {
  return (
    <svg className="icon" viewBox="0 0 24 24" aria-hidden="true">
      <path d={paths[name]} />
    </svg>
  )
}
