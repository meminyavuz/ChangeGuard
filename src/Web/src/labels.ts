import type { Approval, ChangeRequest } from './api'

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

export const riskReasons = {
  Low: 'Bir onay yeterli.',
  Medium: 'Tek ekipte en fazla 5 varlık etkileniyor, bir onay yeterli.',
  High: 'Birden fazla ekip veya 5 varlıktan fazlası etkileniyor, iki onay gerekir.',
  Unknown: 'Silinmiş bir varlığın etkisi bilinemediği için iki onay gerekir.',
}

export const roleNames: Record<string, string> = { Admin: 'Yönetici', Approver: 'Onaylayıcı', User: 'Kullanıcı' }

const assetTypeNames: Record<string, string> = {
  Service: 'Servis',
  Database: 'Veritabanı',
  Table: 'Tablo',
  Report: 'Rapor',
  Queue: 'Kuyruk',
  ExternalApi: 'Dış API',
  Application: 'Uygulama',
  File: 'Dosya',
}

export const assetTypeName = (type: string) => assetTypeNames[type] ?? type

const dateFormat = new Intl.DateTimeFormat('tr-TR', { dateStyle: 'medium', timeStyle: 'short' })

export const formatDate = (value: string) => dateFormat.format(new Date(value))

const ageFormat = new Intl.RelativeTimeFormat('tr-TR', { numeric: 'auto' })

/** For example "dün" or "3 saat önce". */
export function formatAge(value: string, now = Date.now()) {
  const minutes = Math.min(0, Math.round((new Date(value).getTime() - now) / 60_000))
  if (minutes === 0) return 'az önce'
  if (minutes > -60) return ageFormat.format(minutes, 'minute')
  if (minutes > -60 * 24) return ageFormat.format(Math.round(minutes / 60), 'hour')
  return ageFormat.format(Math.round(minutes / 60 / 24), 'day')
}
