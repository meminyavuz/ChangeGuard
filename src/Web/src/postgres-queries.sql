-- Writes which database user uses which tables and columns as JSON, for ChangeGuard.
-- It reads the statistics of pg_stat_statements. The queries themselves are not written to the file,
-- only the names of users, tables and columns. It changes nothing.
-- Needs PostgreSQL 14 or newer, the extension pg_stat_statements in this database, and a user that
-- can see the queries of others: GRANT pg_read_all_stats TO ...
--
--   psql -XAtq -h HOST -U USER -d DATABASE -f changeguard-queries.sql -o queries.json

SET client_encoding TO 'UTF8';

WITH relations AS (
    SELECT c.oid, COALESCE(pg_partition_root(c.oid)::oid, c.oid) AS root, c.relname AS name
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE c.relkind IN ('r', 'p', 'f', 'v', 'm') AND c.relpersistence <> 't'
      AND n.nspname <> 'information_schema' AND n.nspname !~ '^pg_'
      AND NOT EXISTS (
          SELECT FROM pg_depend d
          WHERE d.classid = 'pg_class'::regclass AND d.objid = c.oid AND d.deptype = 'e')
),
statements AS MATERIALIZED (
    SELECT row_number() OVER () AS id, s.userid, s.query,
           s.query = '<insufficient privilege>' AS hidden
    FROM pg_stat_statements s
    WHERE s.dbid = (SELECT oid FROM pg_database WHERE datname = current_database())
),
words AS MATERIALIZED (
    -- Comments and texts are recognized, so that a quote in them does not hide what follows.
    -- PostgreSQL turns names without quotes into small letters.
    SELECT s.id, w.position, COALESCE(replace(w.m[1], '""', '"'), lower(w.m[2] COLLATE "C")) AS word
    FROM statements s
    CROSS JOIN LATERAL regexp_matches(s.query,
        '/\*(?:[^*]|\*+[^*/])*\*+/|--[^\n]*|''(?:[^'']|'''')*''|"((?:[^"]|"")+)"|([A-Za-z_\u0080-\uFFFF][A-Za-z0-9_$\u0080-\uFFFF]*)',
        'g') WITH ORDINALITY AS w (m, position)
    WHERE NOT s.hidden AND COALESCE(w.m[1], w.m[2]) IS NOT NULL
),
first_words AS (
    SELECT DISTINCT ON (id) id, word FROM words ORDER BY id, position
),
queries AS (
    SELECT s.id, s.userid,
           -- The query reads or writes columns that it does not name.
           regexp_replace(s.query, '\(\s*\*\s*\)', '', 'g')
               ~* '(\m(select|distinct|all|returning)|,|\.)\s*\*|\*\s*(,|\)|;|$|\m(from|into|union|where)\M)'
           OR s.query ~* '\m(natural|row_to_json|to_jsonb?|jsonb?_agg|array_agg|xmlforest|query_to_xml|row)\M'
           OR s.query ~* '\minsert\s+into\s+(("[^"]+"|[^\s."(]+)\s*\.\s*)?("[^"]+"|[^\s."(]+)\s*\(?\s*(\mas\M|\mvalues\M|\mselect\M|\mwith\M|\mtable\M|\moverriding\M)'
           OR f.word IN ('copy', 'table', 'merge') AS unknown
    FROM statements s
    JOIN first_words f ON f.id = s.id
    -- Changing the structure is not using it.
    WHERE f.word NOT IN ('create', 'alter', 'drop', 'grant', 'revoke', 'comment', 'vacuum', 'analyze',
                         'reindex', 'cluster', 'refresh', 'security', 'reassign')
),
distinct_words AS (SELECT DISTINCT id, word FROM words),
used AS (
    -- A name counts wherever it stands in a query. That can say too much, but it does not hide a use.
    SELECT DISTINCT q.id, q.userid, q.unknown, r.root
    FROM queries q
    JOIN distinct_words w ON w.id = q.id
    JOIN relations r ON r.name = w.word
),
usages AS (
    SELECT u.userid, u.root, bool_or(u.unknown) AS unknown,
           COALESCE(json_agg(DISTINCT a.attname) FILTER (WHERE a.attname IS NOT NULL), '[]') AS columns
    FROM used u
    LEFT JOIN (distinct_words w JOIN pg_attribute a ON a.attname = w.word AND a.attnum > 0 AND NOT a.attisdropped)
        ON w.id = u.id AND a.attrelid = u.root
    GROUP BY u.userid, u.root
)
SELECT json_build_object(
    'database', current_database(),
    'since', (SELECT stats_reset FROM pg_stat_statements_info),
    'takenAt', now(),
    -- How often the least used queries were thrown away, because there was no room for them.
    'evictions', (SELECT dealloc FROM pg_stat_statements_info),
    'hiddenQueries', (SELECT count(*) FROM statements WHERE hidden),
    'usages', COALESCE((
        SELECT json_agg(json_build_object(
            'user', pg_get_userbyid(u.userid), 'schema', n.nspname, 'name', c.relname,
            'columns', u.columns, 'unknown', u.unknown)
            ORDER BY pg_get_userbyid(u.userid), n.nspname, c.relname)
        FROM usages u
        JOIN pg_class c ON c.oid = u.root
        JOIN pg_namespace n ON n.oid = c.relnamespace), '[]'));
