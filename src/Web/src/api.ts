export class ApiError extends Error {
  /** 0 when the server could not be reached. */
  readonly status: number
  /** What the server refused, for example "PasswordTooShort". Empty when it did not say. */
  readonly fields: string[]

  constructor(status: number, message: string, fields: string[] = []) {
    super(message)
    this.status = status
    this.fields = fields
  }
}

function describe(status: number): string {
  switch (status) {
    case 400: return 'Girilen bilgiler geçerli değil.'
    case 401: return 'Oturumun süresi doldu. Yeniden giriş yap.'
    case 403: return 'Bu işlem için yetkin yok.'
    case 404: return 'Kayıt bulunamadı.'
    case 409: return 'Kayıt bu işleme uygun değil veya az önce değişti. Sayfayı yenileyip tekrar dene.'
    case 429: return 'Çok fazla istek gönderildi. Bir dakika sonra tekrar dene.'
    case 502:
    case 503:
    case 504: return 'Servis şu anda cevap veremiyor. Biraz sonra tekrar dene.'
    default: return 'Beklenmeyen bir hata oluştu.'
  }
}

export type RequestOptions = { method?: string; body?: unknown; token?: string; signal?: AbortSignal }

export async function send<T>(path: string, { method, body, token, signal }: RequestOptions = {}): Promise<T> {
  const headers = new Headers()
  if (token) headers.set('Authorization', `Bearer ${token}`)
  if (body !== undefined) headers.set('Content-Type', 'application/json')

  let response: Response
  try {
    response = await fetch(path, {
      method: method ?? 'GET',
      headers,
      body: body === undefined ? undefined : JSON.stringify(body),
      signal,
    })
  } catch (error) {
    if (signal?.aborted) throw error
    throw new ApiError(0, 'Sunucuya ulaşılamıyor. Bağlantını kontrol edip tekrar dene.')
  }

  if (!response.ok) {
    const problem = await response.json().catch(() => null)
    throw new ApiError(response.status, describe(response.status), Object.keys(problem?.errors ?? {}))
  }
  return (response.status === 204 ? undefined : await response.json()) as T
}

export type AssetReference = { id: string; name: string; type: string }

export type Asset = AssetReference & {
  ownerTeam: string
  /** The pipeline that keeps it up to date. */
  managedByClientId?: string | null
}

/** The columns of a table or view, with everything that is known to use each of them. */
export type AssetColumns = {
  columns: { name: string; dataType: string; usedBy: ColumnUser[] }[]
  /** They use the table, but nobody knows which columns. */
  unknownUsers: { id: string; name: string }[]
  /** The period of the newest query statistics. Null when the queries of the database were never read. */
  queriesSince?: string | null
  queriesUntil?: string | null
}

/** Without a date the structure of the database says that it uses the column, otherwise a query did. */
export type ColumnUser = { id: string; name: string; lastSeenAt?: string | null }

/** Which database user uses what, as postgres-queries.sql writes it. */
export type QueryFile = {
  database: string
  since: string | null
  takenAt: string
  /** How often rare queries were thrown away. */
  evictions: number
  /** Queries that the user who ran the script was not allowed to see. */
  hiddenQueries: number
  usages: { user: string; schema: string; name: string; columns: string[]; unknown: boolean }[]
}

export type ObservedUser = {
  name: string
  isDecided: boolean
  /** Null when it was decided that this is not a service. */
  service: { id: string; name: string } | null
  suggestion: { id: string; name: string } | null
  tables: { assetId: string; name: string; columns: string[]; unknown: boolean }[]
}

export type UsagePreview = { databases: string[]; users: ObservedUser[]; missingTables: string[] }

/** Without an asset and a new service the user is not a service. */
export type UserDecision = { name: string; assetId?: string; newService?: { name: string; ownerTeam: string } }

export type UsageImport = { addedDependencies: number; addedColumns: number; services: { id: string; name: string }[] }

export type ImportedRelation = {
  schema: string
  name: string
  type: string
  columns: { name: string; dataType: string }[]
  ownerTeam?: string
}

/** The structure of a database, as postgres-schema.sql writes it. */
export type SchemaFile = {
  database: string
  relations: ImportedRelation[]
  /** Columns are null when they are not known. */
  usages: { schema: string; name: string; usesSchema: string; usesName: string; columns: string[] | null }[]
}

export type ChangedRelation = {
  assetId: string
  name: string
  type: string
  typeChanged: boolean
  addedColumns: string[]
  removedColumns: string[]
  changedColumns: string[]
}

/** What an import would do, or did. */
export type SchemaImport = {
  created: { schema: string; table: string; name: string; type: string; columnCount: number }[]
  changed: ChangedRelation[]
  unchangedCount: number
  /** Imported earlier, but not in the database anymore. */
  missing: Asset[]
  addedDependencies: number
  updatedDependencies: number
  removedDependencies: number
}

export type AssetListItem = Asset & { dependentCount: number }

export type Team = { name: string; assetCount: number }

/** The name and the data type are the ones from before the change. */
export type ColumnChange = {
  name: string
  dataType: string
  kind: 'Delete' | 'Rename' | 'ChangeType'
  /** The new name or the new data type. */
  newValue: string | null
}

/** Without column changes the asset as a whole changes. */
export type ChangedAsset = AssetReference & { columnChanges?: ColumnChange[] }

export type ChangeRequest = {
  id: string
  title: string
  reason: string
  ownerId: string
  ownerEmail: string
  status: 'Draft' | 'Submitted' | 'Cancelled'
  createdAt: string
  updatedAt: string
  submittedAt: string | null
  cancelledAt: string | null
  assets: ChangedAsset[]
}

export type UserAccount = { id: string; email: string; roles: string[] }

/** The account of a program, for example of a pipeline. */
export type ApiClient = { id: string; name: string; permissions: string[]; createdAt: string }

export type AuditEntry = {
  id: string
  type: string
  /** Null when the system did it by itself. */
  actorId: string | null
  actorName: string
  occurredAt: string
  /** Different for every type. */
  details: Record<string, unknown>
}

export type TeamSubscription = { id: string; team: string }

export type Notification = {
  id: string
  type: 'ApprovalStarted' | 'ChangeApproved' | 'ChangeRejected'
  changeRequestId: string
  title: string
  /** The affected teams that the user follows. Empty when it is only about the user's own request. */
  teams: string[]
  createdAt: string
  readAt: string | null
}

export type NotificationPage = Page<Notification> & { unreadCount: number }

export type Page<T> = { items: T[]; page: number; pageSize: number; totalCount: number }

export type RiskReason = {
  kind: string
  /** How many teams or assets it is about. */
  count: number | null
  points: number
}

export type Impact = {
  risk: 'Low' | 'Medium' | 'High' | 'Unknown'
  /** Between 0 and 100. Missing when the catalog does not know everything, and in older approvals. */
  score?: number | null
  /** They add up to the score. */
  reasons?: RiskReason[] | null
  affectedAssetCount: number
  affectedTeamCount: number
  /** Level 1 uses a changed asset directly, level 2 uses one of level 1, and so on. */
  affectedAssets: (Asset & {
    level: number
    /** The changed and affected assets that it uses directly. Missing in older approvals. */
    uses?: string[] | null
    /** More about the used assets of which only some columns change. */
    columnUsages?: ColumnUsage[] | null
  })[]
  /** Changed assets that were deleted from the catalog. */
  missingAssets: AssetReference[]
  /** Changed columns that the catalog does not know anymore. */
  missingColumns?: { assetId: string; assetName: string; name: string }[] | null
}

export type ColumnUsage = {
  assetId: string
  /** Without a date the structure of the database says so, otherwise a query did. */
  columns: { name: string; lastSeenAt?: string | null }[]
  /** It may use all of the changed columns, because nobody knows all that it uses. */
  unknown: boolean
}

export type ApprovalSummary = {
  changeRequestId: string
  title: string
  requesterEmail: string
  risk: Impact['risk']
  score?: number | null
  requiredApprovals: number
  approvalCount: number
  status: Approval['status']
  startedAt: string
}

/** Contains the impact at the time when the approval was started. */
export type Approval = Impact & {
  status: 'Pending' | 'Approved' | 'Rejected'
  requiredApprovals: number
  approvalCount: number
  startedByEmail: string
  startedAt: string
  decisions: {
    approverId: string
    approverEmail: string
    outcome: 'Approved' | 'Rejected'
    comment: string | null
    decidedAt: string
  }[]
}
