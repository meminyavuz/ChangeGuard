export const requestStatusNames = { Draft: 'Taslak', Submitted: 'Gönderildi', Cancelled: 'İptal edildi' }

export const approvalStatusNames = { Pending: 'Onay bekliyor', Approved: 'Onaylandı', Rejected: 'Reddedildi' }

export const riskNames = { Low: 'Düşük risk', Medium: 'Orta risk', High: 'Yüksek risk', Unknown: 'Risk bilinmiyor' }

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
