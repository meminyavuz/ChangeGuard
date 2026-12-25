import { ApiError, type Approval, type ChangeRequest, type ColumnChange, type Impact, type Notification } from './api'

export const requestStatusNames = { Draft: 'Taslak', Submitted: 'Gönderildi', Cancelled: 'İptal edildi' }

export const approvalStatusNames = { Pending: 'Onay bekliyor', Approved: 'Onaylandı', Rejected: 'Reddedildi' }

export type RequestState = {
  key: 'draft' | 'submitted' | 'pending' | 'approved' | 'rejected' | 'cancelled'
  label: string
}

/** Combines a request with its approval. Null means that there is none, undefined that it is not known. */
export function requestState(request: ChangeRequest, approval?: Pick<Approval, 'status'> | null): RequestState {
  if (request.status === 'Draft') return { key: 'draft', label: requestStatusNames.Draft }
  // An approval does not count anymore after the request was cancelled.
  if (request.status === 'Cancelled') return { key: 'cancelled', label: requestStatusNames.Cancelled }
  if (!approval) return { key: 'submitted', label: approval === null ? 'Onay başlatılmadı' : requestStatusNames.Submitted }
  return {
    key: ({ Pending: 'pending', Approved: 'approved', Rejected: 'rejected' } as const)[approval.status],
    label: approvalStatusNames[approval.status],
  }
}

export const riskNames = { Low: 'Düşük risk', Medium: 'Orta risk', High: 'Yüksek risk', Unknown: 'Risk bilinmiyor' }

/** For example "70/100, Yüksek risk". */
export const riskText = ({ risk, score }: Pick<Impact, 'risk' | 'score'>) =>
  typeof score === 'number' ? `${score}/100, ${riskNames[risk]}` : riskNames[risk]

export const neededApprovals = (risk: Impact['risk']) =>
  risk === 'Low' || risk === 'Medium' ? 'Bir onay yeterli.' : 'İki onay gerekir.'

/** Why there are points. A newer reason than this page knows is still shown, so that the points add up. */
export function describeReason(kind: string, count: number | null) {
  switch (kind) {
    case 'AffectedTeams': return `${count} ekip etkileniyor`
    case 'AffectedAssets': return `${count} varlık etkileniyor`
    case 'WholeAsset': return 'Bir varlığın bütünü değişiyor'
    case 'ColumnRemoved': return 'Bir kolon siliniyor veya adı değişiyor'
    case 'ColumnTypeChanged': return 'Bir kolonun türü değişiyor'
    case 'UnknownColumns': return `${count} varlığın hangi kolonları kullandığı belirsiz`
    default: return 'Başka bir neden'
  }
}

export const roleNames: Record<string, string> = { Admin: 'Yönetici', Approver: 'Onaylayıcı', User: 'Kullanıcı' }

export const clientPermissions: Record<string, { name: string; detail: string }> = {
  'catalog:sync': { name: 'Kataloğu güncelleme', detail: 'Kendi varlıklarını ve neleri kullandıklarını bildirir.' },
  'impact:read': { name: 'Etkiyi sorma', detail: 'Tablo ve kolon adıyla neyin etkileneceğini sorar. Etkilenen varlıkların ve ekiplerin adlarını görür.' },
  'approvals:read': { name: 'Onay durumunu okuma', detail: 'Yayından önce talebin onaylanıp onaylanmadığını sorar.' },
}

const assetTypeNames: Record<string, string> = {
  Service: 'Servis',
  Database: 'Veritabanı',
  Table: 'Tablo',
  View: 'View',
  Report: 'Rapor',
  Queue: 'Kuyruk',
  ExternalApi: 'Dış API',
  Application: 'Uygulama',
  File: 'Dosya',
}

export const assetTypes = Object.entries(assetTypeNames)

export const assetTypeName = (type: string) => assetTypeNames[type] ?? type

export const changeKinds = { Delete: 'Sil', Rename: 'Adını değiştir', ChangeType: 'Türünü değiştir' }

/** For example "Email → EmailAddress". */
export function describeChange({ name, dataType, kind, newValue }: ColumnChange) {
  if (kind === 'Delete') return `${name} silinecek`
  return kind === 'Rename' ? `${name} → ${newValue}` : `${name}: ${dataType} → ${newValue}`
}

/** Explains why an asset could not be saved. */
export const assetProblem = (reason: unknown) => reason instanceof ApiError && reason.status === 409
  ? 'Aynı türde ve adda bir varlık zaten var.'
  : (reason as Error).message

const dateFormat = new Intl.DateTimeFormat('tr-TR', { dateStyle: 'medium', timeStyle: 'short' })

export const formatDate = (value: string) => dateFormat.format(new Date(value))

const shortDayFormat = new Intl.DateTimeFormat('tr-TR', { dateStyle: 'medium' })

export const formatShortDay = (value: string) => shortDayFormat.format(new Date(value))

const timeFormat = new Intl.DateTimeFormat('tr-TR', { timeStyle: 'short' })

export const formatTime = (value: string) => timeFormat.format(new Date(value))

const dayFormat = new Intl.DateTimeFormat('tr-TR', { dateStyle: 'full' })

/** "Bugün", "Dün" or the whole date. */
export function formatDay(value: string) {
  const day = new Date(value).toDateString()
  const yesterday = new Date()
  yesterday.setDate(yesterday.getDate() - 1)
  if (day === new Date().toDateString()) return 'Bugün'
  if (day === yesterday.toDateString()) return 'Dün'
  return dayFormat.format(new Date(value))
}

const listFormat = new Intl.ListFormat('tr-TR')

export function notificationText({ type, teams }: Notification) {
  if (teams.length === 0) {
    return { ApprovalStarted: 'Talep onaya sunuldu', ChangeApproved: 'Talebin onaylandı', ChangeRejected: 'Talebin reddedildi' }[type]
  }
  const affected = `${listFormat.format(teams)} ${teams.length > 1 ? 'ekiplerini' : 'ekibini'}`
  return {
    ApprovalStarted: `${affected} etkiliyor, onaya sunuldu`,
    ChangeApproved: `${affected} etkileyen talep onaylandı`,
    ChangeRejected: `${affected} etkileyen talep reddedildi`,
  }[type]
}

const ageFormat = new Intl.RelativeTimeFormat('tr-TR', { numeric: 'auto' })

/** For example "dün" or "3 saat önce". */
export function formatAge(value: string, now = Date.now()) {
  const minutes = Math.min(0, Math.round((new Date(value).getTime() - now) / 60_000))
  if (minutes === 0) return 'az önce'
  if (minutes > -60) return ageFormat.format(minutes, 'minute')
  if (minutes > -60 * 24) return ageFormat.format(Math.round(minutes / 60), 'hour')
  return ageFormat.format(Math.round(minutes / 60 / 24), 'day')
}
