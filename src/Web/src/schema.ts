import type { ImportedRelation, SchemaFile } from './api'

export const keyOf = ({ schema, name }: { schema: string; name: string }) => `${schema}.${name}`

/** Tables that belong to a migration tool. They say nothing about the business, so they are not chosen at first. */
export const isToolTable = (table: string) =>
  /^(__EFMigrationsHistory|schema_migrations|ar_internal_metadata|flyway_schema_history|databasechangelog(lock)?|alembic_version|knex_migrations(_lock)?|_prisma_migrations|django_migrations)$/i.test(table)

/** Reads the file that the SQL script wrote. Throws an explanation when it is something else. */
export async function readSchema(file: File): Promise<SchemaFile> {
  let content: Partial<SchemaFile> | null = null
  try {
    content = JSON.parse(await file.text())
  } catch {
    // Explained below.
  }
  if (typeof content?.database !== 'string' || !Array.isArray(content.relations) || !Array.isArray(content.usages)) {
    throw new Error('Bu dosya betiğin yazdığı dosya değil veya yarım kalmış. Komutu yeniden çalıştırıp çıkan dosyayı seç.')
  }
  if (content.relations.length === 0) throw new Error(`${content.database} veritabanında tablo bulunamadı. Doğru veritabanını seçtiğine emin ol.`)
  return content as SchemaFile
}

type Choices = {
  database: string
  skipped: Set<string>
  /** The team of a schema, and of single tables that belong to somebody else. */
  schemaTeams: Record<string, string>
  tableTeams: Record<string, string>
}

export const teamOf = (relation: { schema: string; name: string }, { schemaTeams, tableTeams }: Pick<Choices, 'schemaTeams' | 'tableTeams'>) =>
  tableTeams[keyOf(relation)]?.trim() || schemaTeams[relation.schema]?.trim() || undefined

export function toRequest(file: SchemaFile, choices: Choices): SchemaFile {
  const isChosen = (schema: string, name: string) => !choices.skipped.has(keyOf({ schema, name }))
  return {
    database: choices.database,
    relations: file.relations
      .filter((relation) => isChosen(relation.schema, relation.name))
      .map((relation): ImportedRelation => ({ ...relation, ownerTeam: teamOf(relation, choices) })),
    usages: file.usages.filter((usage) => isChosen(usage.schema, usage.name) && isChosen(usage.usesSchema, usage.usesName)),
  }
}
