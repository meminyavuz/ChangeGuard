-- Writes the structure of a PostgreSQL database as JSON, for ChangeGuard.
-- It only reads names: tables, views, columns, foreign keys. It reads no data and changes nothing.
-- Any user that can connect to the database can run it. Needs PostgreSQL 12 or newer.
--
--   psql -XAtq -h HOST -U USER -d DATABASE -f changeguard-schema.sql -o schema.json

SET client_encoding TO 'UTF8';

WITH relations AS (
    SELECT c.oid, n.nspname AS schema, c.relname AS name,
           CASE WHEN c.relkind IN ('v', 'm') THEN 'View' ELSE 'Table' END AS type
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE c.relkind IN ('r', 'p', 'f', 'v', 'm')
      AND c.relpersistence <> 't'
      AND NOT c.relispartition -- Its partitioned table stands for it.
      AND n.nspname <> 'information_schema' AND n.nspname !~ '^pg_'
      AND NOT EXISTS ( -- Belongs to an extension.
          SELECT FROM pg_depend d
          WHERE d.classid = 'pg_class'::regclass AND d.objid = c.oid AND d.deptype = 'e')
),
used AS (
    -- A foreign key uses the columns that it points to.
    SELECT k.conrelid AS user_oid, k.confrelid AS used_oid, a.attname AS column_name, FALSE AS unknown
    FROM pg_constraint k
    CROSS JOIN LATERAL unnest(k.confkey) AS key (attnum)
    JOIN pg_attribute a ON a.attrelid = k.confrelid AND a.attnum = key.attnum
    WHERE k.contype = 'f'
    UNION ALL
    -- PostgreSQL remembers what a view reads. Without a column, or when the view reads whole rows
    -- ("varattno 0"), it does not say which columns matter.
    SELECT w.ev_class, COALESCE(pg_partition_root(d.refobjid::regclass)::oid, d.refobjid), a.attname,
           d.refobjsubid = 0 OR w.ev_action::text LIKE '%:varattno 0 %'
    FROM pg_rewrite w
    JOIN pg_depend d ON d.classid = 'pg_rewrite'::regclass AND d.objid = w.oid
                    AND d.refclassid = 'pg_class'::regclass AND d.refobjid <> w.ev_class
    LEFT JOIN pg_attribute a ON a.attrelid = d.refobjid AND a.attnum = d.refobjsubid AND d.refobjsubid <> 0
    WHERE w.ev_type = '1'
),
usages AS (
    SELECT u.schema, u.name, t.schema AS uses_schema, t.name AS uses_name,
           CASE WHEN NOT bool_or(used.unknown) THEN json_agg(DISTINCT used.column_name) END AS columns
    FROM used
    JOIN relations u ON u.oid = used.user_oid
    JOIN relations t ON t.oid = used.used_oid
    WHERE u.oid <> t.oid
    GROUP BY u.schema, u.name, t.schema, t.name
)
SELECT json_build_object(
    'database', current_database(),
    'relations', COALESCE((
        SELECT json_agg(json_build_object(
            'schema', r.schema, 'name', r.name, 'type', r.type,
            'columns', COALESCE((
                SELECT json_agg(json_build_object(
                    'name', a.attname, 'dataType', format_type(a.atttypid, a.atttypmod)) ORDER BY a.attnum)
                FROM pg_attribute a
                WHERE a.attrelid = r.oid AND a.attnum > 0 AND NOT a.attisdropped), '[]'))
            ORDER BY r.schema, r.name)
        FROM relations r), '[]'),
    'usages', COALESCE((
        SELECT json_agg(json_build_object(
            'schema', g.schema, 'name', g.name, 'usesSchema', g.uses_schema, 'usesName', g.uses_name,
            'columns', g.columns)
            ORDER BY g.schema, g.name, g.uses_schema, g.uses_name)
        FROM usages g), '[]'));
