import type { AuditEntry, ChangedAsset } from './api'
import { approvalStatusNames, assetTypeName, describeChange, roleNames } from './labels'

type Sentence = { text: string; more?: string; to?: string }
type Details = Record<string, any>

const role = (details: Details) => roleNames[details.role] ?? details.role
const asset = (details: Details, what: string): Sentence =>
  ({ text: `${details.name} varlığını ${what}`, to: `/catalog/${details.assetId}` })
const request = (details: Details, what: string): Sentence =>
  ({ text: `“${details.title}” ${what}`, to: `/change-requests/${details.changeRequestId}` })
const dependency = (details: Details, what: string): Sentence =>
  ({ text: `${details.assetName} → ${details.dependsOnName} bağlantısını ${what}`, to: `/catalog/${details.assetId}` })

function assetChanges(details: Details) {
  const { previous } = details
  const change = (label: string, before: string, after: string) => before === after ? [] : [`${label}: ${before} → ${after}`]
  return [
    ...change('Ad', previous.name, details.name),
    ...change('Tür', assetTypeName(previous.type), assetTypeName(details.type)),
    ...change('Ekip', previous.ownerTeam, details.ownerTeam),
  ].join(', ')
}

/** Every type of event: its name in the filter, and what the person or program did. */
const events: Record<string, [name: string, describe: (details: Details) => Sentence]> = {
  'role.granted': ['Rol verildi', (d) => ({ text: `${d.userEmail} kullanıcısına ${role(d)} rolünü verdi` })],
  'role.revoked': ['Rol geri alındı', (d) => ({ text: `${d.userEmail} kullanıcısından ${role(d)} rolünü geri aldı` })],
  'password.reset': ['Şifre yenilendi', () => ({ text: 'Şifresini e-postayla gelen kodla yeniledi' })],
  'client.created': ['Makine hesabı açıldı', (d) => ({ text: `${d.clientName} makine hesabını açtı` })],
  'client.secret-renewed': ['Gizli anahtar yenilendi', (d) => ({ text: `${d.clientName} hesabının gizli anahtarını yeniledi` })],
  'client.deleted': ['Makine hesabı silindi', (d) => ({ text: `${d.clientName} makine hesabını sildi` })],
  'asset.created': ['Varlık eklendi', (d) => asset(d, 'ekledi')],
  'asset.updated': ['Varlık değişti', (d) => ({ ...asset(d, 'değiştirdi'), more: assetChanges(d) })],
  'asset.deleted': ['Varlık silindi', (d) => ({ text: `${d.name} varlığını sildi` })],
  'asset.imported': ['Veritabanı alındı', (d) => ({
    text: `${d.database} veritabanının tablolarını kataloğa aldı`,
    more: `${d.created.length} yeni, ${d.changed.length} değişen, ${d.addedDependencies} yeni bağlantı`,
    to: `/catalog?search=${encodeURIComponent(`${d.database}.`)}`,
  })],
  'asset.client-changed': ['Varlık devredildi', (d) => asset(d, d.clientId ? 'bir makine hesabına devretti' : 'makine hesabından geri aldı')],
  'dependency.added': ['Bağlantı eklendi', (d) => dependency(d, 'ekledi')],
  'dependency.imported': ['Sorgular alındı', (d) => ({
    text: `${d.database} veritabanında hangi servisin ne kullandığını sorgulardan aldı`,
    more: `${d.addedDependencies} yeni bağlantı, ${d.addedColumns} yeni kolon kullanımı. ${d.users
      .map((user: Details) => `${user.name}: ${user.assetName ?? 'servis değil'}`).join(', ')}`,
  })],
  'dependency.removed': ['Bağlantı kaldırıldı', (d) => dependency(d, 'kaldırdı')],
  'change-request.submitted': ['Talep gönderildi', (d) => ({
    ...request(d, 'talebini gönderdi'),
    more: d.assets.map((changed: ChangedAsset) => [changed.name, changed.columnChanges?.map(describeChange).join(', ')]
      .filter(Boolean).join(': ')).join(' · '),
  })],
  'change-request.cancelled': ['Talep iptal edildi', (d) => request(d, 'talebini iptal etti')],
  'approval.started': ['Onay başlatıldı', (d) => request(d, 'talebinin onayını başlattı')],
  'approval.decided': ['Karar verildi', (d) => (
    { ...request(d, d.outcome === 'Approved' ? 'talebini onayladı' : 'talebini reddetti'), more: d.comment ?? undefined })],
  'approval.completed': ['Onay sonuçlandı', (d) => ({
    ...request(d, 'talebinin onayı onun kararıyla sonuçlandı'),
    more: `Sonuç: ${approvalStatusNames[d.status as keyof typeof approvalStatusNames] ?? d.status}`,
  })],
}

export const auditTypes = Object.entries(events).map(([type, [name]]) => [type, name] as const)

export function describeEntry({ type, details }: AuditEntry): Sentence {
  try {
    return events[type]![1](details)
  } catch {
    // A type that is newer than this page, or an entry in an older format. Its raw details can be opened.
    return { text: events[type]?.[0] ?? type }
  }
}
