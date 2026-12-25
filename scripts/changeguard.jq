# Used by changeguard.sh: finds changed tables and columns in PostgreSQL scripts, and writes the comment.
# The scripts are read here, on the build machine. Only names leave it.
# A command that cannot be read is always reported, never skipped silently.

### Reading SQL

# Tokens: "w" is a plain word in lower case, "q" a quoted name, "s" a text, "body" the content of $$...$$,
# ";" ends a statement and "o" is anything else. Comments and the data of COPY are left out.
def tokens:
  match(
    "--[^\\n]*"
    + "|(?<comment>/\\*(?>[^*/]+|\\*(?!/)|/(?!\\*)|\\g<comment>)*\\*/)"
    + "|(?<tag>\\$(?:[\\p{L}_][\\p{L}\\p{N}_]*)?\\$)[\\s\\S]*?\\k<tag>"
    + "|(?i:copy)\\b[^;]*\\b(?i:from\\s+stdin)\\b[^;]*;[\\s\\S]*?\\n\\\\\\.(?=\\s|$)"
    + "|[eE]'(?>[^'\\\\]+|\\\\[\\s\\S]|'')*'"
    + "|'(?>[^']+|'')*'"
    + "|\"(?>[^\"]+|\"\")+\""
    + "|[\\p{L}_][\\p{L}\\p{N}_$]*"
    + "|[^\\s]"; "g")
  | .string
  | if startswith("--") or startswith("/*") then empty
    elif . == ";" then {t: ";", v: "."}
    elif length > 1 and (startswith("'") or test("^[eE]'")) then {t: "s", v: "'…'"}
    elif length > 1 and startswith("\"") then {t: "q", v: (.[1:-1] | gsub("\"\""; "\""))}
    elif length > 1 and startswith("$") then
      (match("^\\$[^$]*\\$").length) as $tag | {t: "body", v: "$…$", sql: .[$tag:-$tag]}
    elif length > 1 and endswith("\\.") then empty
    elif test("^[\\p{L}_]") then {t: "w", v: ascii_downcase}
    else {t: "o", v: .} end;

# Every statement as a list of tokens, also those in the body of DO and of functions.
def statements:
  [tokens] as $all
  | ([-1] + [range($all | length) | select($all[.].t == ";")] + [$all | length]) as $ends
  | (range($ends | length - 1) | $all[$ends[.] + 1 : $ends[. + 1]] | select(length > 0)),
    ($all[] | select(.t == "body") | .sql | statements);

def is_name: .t == "w" or .t == "q";
def is_sign($sign): .t == "o" and .v == $sign;
def starts($words): [.[: $words | length][] | select(.t == "w").v] == $words;
def without($words): if starts($words) then .[$words | length :] else . end;

# "name", "schema.name" or "database.schema.name" at the start. Null when there is none.
def qualified:
  if length == 0 or (.[0] | is_name | not) then null
  elif length > 1 and (.[1] | is_sign(".")) then
    .[0].v as $first | (.[2:] | qualified)
    | if . == null then null elif .schema == null then .schema = $first else . end
  else {schema: null, name: .[0].v, rest: .[1:]} end;

# Splits at commas that are not in parentheses.
def parts:
  [foreach .[] as $token ({depth: 0, part: 0, comma: false};
    .comma = (.depth == 0 and ($token | is_sign(",")))
    | if .comma then .part += 1
      elif $token | is_sign("(") or is_sign("[") then .depth += 1
      elif $token | is_sign(")") or is_sign("]") then .depth -= 1
      else . end;
    {part, comma, token: $token})]
  | group_by(.part)[] | map(select(.comma | not).token);

def unread: {unread: (map(.v) | .[:14] | join(" "))};
def whole($table; $how): {change: {schema: $table.schema, name: $table.name, whole: $how}};
def column($table; $kind; $name; $new):
  {change: {schema: $table.schema, name: $table.name, column: {name: $name, kind: $kind, newName: $new}}};
def new_column($table; $name): {newColumn: {schema: $table.schema, table: $table.name, name: $name}};

# One action of ALTER TABLE.
def action($table; $statement):
  if starts(["drop", "constraint"]) or starts(["rename", "constraint"]) or starts(["alter", "constraint"]) then empty
  elif starts(["drop"]) then
    .[1:] | without(["column"]) | without(["if", "exists"])
    | if .[0] | is_name then column($table; "Delete"; .[0].v; null) else $statement | unread end
  elif starts(["rename", "to"]) and (.[2] | is_name) then
    whole($table; "Rename"), {newTable: {schema: $table.schema, name: .[2].v}}
  elif starts(["set", "schema"]) and (.[2] | is_name) then
    whole($table; "Move"), {newTable: {schema: .[2].v, name: $table.name}}
  elif starts(["rename"]) then
    .[1:] | without(["column"])
    | if (.[0] | is_name) and (.[1:] | starts(["to"])) and (.[2] | is_name)
      then column($table; "Rename"; .[0].v; .[2].v), new_column($table; .[2].v)
      else $statement | unread end
  elif starts(["alter"]) then
    .[1:] | without(["column"])
    | if .[0] | is_name | not then $statement | unread
      elif .[1:] | without(["set", "data"]) | starts(["type"]) then column($table; "ChangeType"; .[0].v; null)
      else empty end
  elif starts(["add"]) then
    .[1:]
    | if .[0].t == "w" and (.[0].v | IN("constraint", "primary", "unique", "check", "foreign", "exclude")) then empty
      else without(["column"]) | without(["if", "not", "exists"])
        | if .[0] | is_name then new_column($table; .[0].v) else $statement | unread end end
  # These leave the tables and the names of the columns as they are.
  elif .[0].t == "w" and (.[0].v | IN("validate", "enable", "disable", "set", "reset", "owner", "cluster", "replica",
    "force", "no", "inherit", "attach", "detach", "not", "of")) then empty
  else $statement | unread end;

# A command can stand anywhere in a statement, for example behind "IF ... THEN".
def command:
  . as $statement
  | if starts(["alter"]) then
      .[1:] | without(["foreign"]) | without(["materialized"])
      | if starts(["table"]) or starts(["view"]) then
          (.[1:] | without(["if", "exists"]) | without(["only"]) | qualified) as $table
          | if $table == null then $statement | unread
            else $table.rest | if .[0] | is_sign("*") then .[1:] else . end
              | if length == 0 then $statement | unread else parts | action($table; $statement) end end
        elif starts(["schema"]) and any(.[]; .t == "w" and .v == "rename") then $statement | unread
        else empty end
    elif starts(["drop"]) then
      .[1:] | without(["foreign"]) | without(["materialized"])
      | if starts(["table"]) or starts(["view"]) then
          .[1:] | without(["if", "exists"])
          | if length == 0 then $statement | unread
            else parts | qualified as $table | if $table == null then $statement | unread else whole($table; "Drop") end end
        elif starts(["schema"]) or starts(["database"]) or starts(["owned"]) then $statement | unread
        else empty end
    elif starts(["create"]) then
      .[1:] | until(length == 0 or (.[0].t != "w") or (.[0].v | IN("or", "replace", "global", "local", "temp",
        "temporary", "unlogged", "foreign", "materialized", "recursive") | not); .[1:])
      | if starts(["table"]) or starts(["view"]) then
          .[1:] | without(["if", "not", "exists"]) | qualified | values | {newTable: {schema, name}}
        else empty end
    # The text of a command that is put together while it runs is not known.
    elif starts(["execute"]) and (.[1].t == "w" and (.[1].v | IN("on", "function", "procedure")) | not) then unread
    else empty end;

# Input: the text of one file. A list, because a file can say many things.
def read_sql($file):
  [ statements
    | . as $statement
    | range(length)
    | select($statement[.].t == "w" and ($statement[.].v | IN("alter", "drop", "create", "execute")))
    | $statement[.:]
    | command
    | if has("unread") then {unread: {file: $file, text: .unread}} else . end ]
  | unique;

# Input: everything that was found in all the files.
def combine:
  flatten
  | { changes: ([.[] | .change | values] | group_by([.schema, .name]) | map({
        schema: .[0].schema,
        name: .[0].name,
        whole: ([.[] | .whole | values] | unique),
        columns: ([.[] | .column | values] | unique)})),
      newTables: [.[] | .newTable | values],
      newColumns: [.[] | .newColumn | values],
      unread: ([.[] | .unread | values] | unique) };

### Asking ChangeGuard

def question($database):
  {$database, tables: (.changes | map({
    schema, name, columns: (if .whole == [] then .columns | map({name, kind}) else [] end)}))};

def same_schema($a; $b): $a == $b or $a == null or $b == null;

# Leaves out what the catalog does not know because the same files create it.
# Input: what was found. $check: the answer of ChangeGuard for all of it.
def without_new($check):
  .newTables as $newTables | .newColumns as $newColumns
  | .changes = [
      .changes | to_entries[] | .key as $index | .value as $change
      | $check.tables[$index].assets as $assets
      | any($newTables[]; .name == $change.name and same_schema(.schema; $change.schema)) as $isNew
      | if $assets == [] then select($isNew | not) | $change
        elif $change.whole != [] then $change
        else
          [$change.columns[] | . as $column
            | select(
                ($isNew or any($newColumns[];
                  .name == $column.name and .table == $change.name and same_schema(.schema; $change.schema)))
                and all($assets[]; .id as $id
                  | any($check.impact.missingColumns[]; .assetId == $id and .name == $column.name))
                | not)] as $columns
          | select($columns != []) | $change | .columns = $columns
        end];

### Writing the comment

# As code nothing in a name has a meaning: no links, no HTML, and nobody is notified.
def code: "`" + (gsub("[`\\s]+"; " ") | if length > 120 then .[:120] + "…" else . end) + "`";
def day: "\(.[8:10]).\(.[5:7]).\(.[:4])";
def listed($max; $what): .[:$max][], (if length > $max then "- ve \(length - $max) \($what) daha" else empty end);
def table_name: (if .schema == null then .name else "\(.schema).\(.name)" end) | code;

def describe_change:
  "- \(table_name): " + (
    if .whole != [] then
      .whole | map({Drop: "siliniyor", Rename: "adı değişiyor", Move: "başka şemaya taşınıyor"}[.]) | join(", ")
    else
      .columns | map(
        if .kind == "Delete" then "\(.name | code) siliniyor"
        elif .kind == "Rename" then "\(.name | code) → \(.newName | code)"
        else "\(.name | code) kolonunun türü değişiyor" end)
      | (if length > 20 then .[:20] + ["ve \(length - 20) kolon daha"] else . end) | join(", ")
    end);

def describe_reason:
  { AffectedTeams: "\(.count) ekip etkileniyor",
    AffectedAssets: "\(.count) varlık etkileniyor",
    WholeAsset: "Bir varlığın bütünü değişiyor",
    ColumnRemoved: "Bir kolon siliniyor veya adı değişiyor",
    ColumnTypeChanged: "Bir kolonun türü değişiyor",
    UnknownColumns: "\(.count) varlığın hangi kolonları kullandığı belirsiz" }[.kind] // "Başka bir neden";

def describe_affected($names):
  (.columnUsages | map(.columns[]) | group_by(.name)
    | map((.[0].name | code) + (map(.lastSeenAt | values) | max
        | if . == null then "" else " (son görülme \(day))" end))) as $columns
  | "- \(.name | code) (\(.ownerTeam | code)): " + (
      [ (if $columns != [] then "\($columns | .[:10] | join(", ")) kolonunu kullanıyor" else empty end),
        (if any(.columnUsages[]; .unknown) then (if $columns == [] then "hangi" else "başka hangi" end) + " kolonları kullandığı belirsiz" else empty end) ]
      | join(", "))
    + (if .columnUsages != [] then ""
       elif .level == 1 then "doğrudan kullanıyor"
       else "\(.uses | map($names[.] // empty | code) | .[:3] | join(", ")) üzerinden" end);

# Input: what was found. $check: the answer of ChangeGuard, or null when nothing had to be asked.
def comment($check; $database; $commit; $showNames; $url):
  . as $found
  | ($check.impact // {risk: "Low", score: 0, reasons: [], affectedAssets: [], missingColumns: [], affectedAssetCount: 0, affectedTeamCount: 0}) as $impact
  # The result is not complete when a command could not be read.
  | (if .unread == [] then $impact.risk elif $impact.risk == "High" then "High" else "Unknown" end) as $risk
  | (if .unread == [] then $impact.score else null end) as $score
  | ([$check.tables // [] | .[].assets[], $impact.affectedAssets[] | {key: .id, value: .name}] | from_entries) as $names
  | [ $check.tables // [] | .[] | select(.assets == []) | table_name ] as $unknownTables
  | [ $impact.missingColumns[] | "\(.assetName | code) içinde \(.name | code)" ] as $unknownColumns
  | (.changes == [] and .unread == []) as $nothing
  | [ "### ChangeGuard: " + (
        if $nothing then "tablo veya kolon silen ya da değiştiren bir komut yok"
        else (if $score == null then "" else "\($score)/100, " end)
          + {Low: "düşük risk", Medium: "orta risk", High: "yüksek risk", Unknown: "risk bilinmiyor"}[$risk] end),
      "",
      (if .changes == [] then empty else
        "\($database | code) veritabanında değişenler:", "", (.changes | map(describe_change) | listed(50; "tablo")), "" end),
      (if $nothing then empty
       elif $impact.affectedAssetCount == 0 then "**Bilinen etkilenen yok.**", ""
       else
        "**\($impact.affectedAssetCount) varlık ve \($impact.affectedTeamCount) ekip etkileniyor.**", "",
        (if $showNames then ($impact.affectedAssets | map(describe_affected($names)) | listed(50; "varlık"))
         else "Repo herkese açık olduğu için adları burada yazılmaz." end), "" end),
      (if $score == null or $impact.reasons == [] then empty else
        "Puanın nedenleri:", "", ($impact.reasons[] | "- \(describe_reason): \(.points) puan"), "" end),
      (if $unknownTables == [] then empty else
        "**Katalogda bulunamayan tablolar**, kimin kullandığı bilinmiyor: \($unknownTables | .[:50] | join(", "))", "" end),
      (if $unknownColumns == [] then empty
       elif $showNames then
        "**Katalogda bulunamayan kolonlar**, kimin kullandığı bilinmiyor: \($unknownColumns | .[:50] | join(", "))", ""
       else "**Katalogda \($unknownColumns | length) kolon bulunamadı**, kimin kullandığı bilinmiyor.", "" end),
      (if .unread == [] then empty else
        "**Okunamayan komutlar**, etkisini elle kontrol edin:", "",
        (.unread | map("- \(.file | code): \(.text | code)") | listed(20; "komut")), "" end),
      (if $nothing then empty
       else (if $risk | IN("High", "Unknown") then "İki onay gerekir." else "Bir onay yeterli." end)
        + (if $showNames then " [Değişiklik talebi aç](\($url)/change-requests/new)" else "" end), "" end),
      "<sub>\($commit[:7]) için hesaplandı. Yalnızca SQL dosyalarına bakılır.</sub>" ]
  | join("\n");
