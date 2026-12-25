#!/usr/bin/env bash
# Connects a build pipeline to ChangeGuard. Needs bash, curl and jq.
#
#   changeguard.sh sync [file]               sends the assets in the file (changeguard.json) to the catalog
#   changeguard.sh check <change request id> succeeds only when the change request is approved
#   changeguard.sh comment <database> [file...]
#       reads the changed SQL files of a pull request and writes on it what they affect. Needs changeguard.jq
#       next to this file, and GITHUB_TOKEN. Fails only when it could not find that out, not because of the risk.
#
# Settings: CHANGEGUARD_URL, CHANGEGUARD_CLIENT_ID and CHANGEGUARD_CLIENT_SECRET.
# CHANGEGUARD_SHOW_NAMES=true writes the names of the affected assets also in a public repository.
# CHANGEGUARD_ALLOW_HTTP=true allows an address without encryption. Only for a local test.
set -euo pipefail

fail() {
  echo "ChangeGuard: $*" >&2
  exit 1
}

# Sends stdin as JSON when there is a body. Sets STATUS and BODY.
# The token is passed through a pipe, because other users of the machine can see arguments.
call() {
  local method=$1 path=$2 response
  shift 2
  response=$(curl --silent --show-error --proto '=http,https' --max-time 30 \
    --retry 2 --retry-max-time 90 --write-out '\n%{http_code}' \
    --request "$method" --header 'Content-Type: application/json' \
    --header @<(printf 'Authorization: Bearer %s' "${TOKEN:-}") \
    "$@" "${CHANGEGUARD_URL%/}$path") || fail "Could not reach $CHANGEGUARD_URL."
  STATUS=${response##*$'\n'}
  BODY=${response%$'\n'*}
}

# The reason that ChangeGuard gives, on one line.
reason() {
  jq -r '(.detail // .title // empty), (.errors // empty | tojson)' <<<"$BODY" 2>/dev/null | tr '\r\n' '  ' || true
}

sign_in() {
  local name
  for name in CHANGEGUARD_URL CHANGEGUARD_CLIENT_ID CHANGEGUARD_CLIENT_SECRET; do
    [[ -n ${!name:-} ]] || fail "The setting $name is missing."
  done
  export CHANGEGUARD_CLIENT_ID CHANGEGUARD_CLIENT_SECRET
  [[ $CHANGEGUARD_URL == https://* || ${CHANGEGUARD_ALLOW_HTTP:-} == true ]] ||
    fail "CHANGEGUARD_URL must start with https://, because the secret is sent there."

  call POST /api/auth/token --data-binary @- \
    < <(jq -n '{clientId: env.CHANGEGUARD_CLIENT_ID, clientSecret: env.CHANGEGUARD_CLIENT_SECRET}')
  [[ $STATUS == 200 ]] || fail "Could not sign in ($STATUS). $(reason)"
  TOKEN=$(jq -er .accessToken <<<"$BODY") || fail "Could not sign in: the answer has no token."
}

# Sends one asset. Sets MISSING to the used assets that the catalog does not know, one per line.
send() {
  local asset=$1 name
  name=$(jq -c .name <<<"$asset")
  MISSING=
  call PUT /api/catalog-sync --data-binary @- <<<"$asset"
  if [[ $STATUS != 200 ]]; then
    echo "ChangeGuard: $name was refused ($STATUS). $(reason)" >&2
    FAILED=true
    return
  fi
  MISSING=$(jq -r '.missing[] | "\(.type) \(.name | tojson)"' <<<"$BODY")
  jq -r --argjson name "$name" '"\($name | tojson): \(.added) added, \(.removed) removed"' <<<"$BODY"
}

sync() {
  local file=$1 assets asset line
  local -a incomplete=()
  [[ -f $file ]] || fail "The file $file does not exist."
  assets=$(jq -ces 'if length == 1 and (.[0] | type == "array" and length > 0 and all(type == "object"))
    then .[0][] else error("not a list") end' "$file" 2>/dev/null) || fail "$file must be a JSON list of assets."
  sign_in

  FAILED=false
  while IFS= read -r asset; do
    send "$asset"
    [[ -z $MISSING ]] || incomplete+=("$asset")
  done <<<"$assets"

  # An asset may use one that comes later in the file. By now that one exists.
  for asset in ${incomplete[@]+"${incomplete[@]}"}; do
    send "$asset"
    [[ -n $MISSING ]] || continue
    while IFS= read -r line; do
      echo "ChangeGuard: warning: $line is not in the catalog yet, used by $(jq -c .name <<<"$asset")." >&2
    done <<<"$MISSING"
  done

  [[ $FAILED == false ]] || fail "Not every asset was saved."
}

check() {
  local id=$1 status
  [[ $id =~ ^[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}$ ]] || fail "This is not the id of a change request."
  sign_in

  call GET "/api/change-requests/$id/approval/status"
  [[ $STATUS == 200 ]] || fail "Could not read the approval ($STATUS). $(reason)"
  status=$(jq -r .status <<<"$BODY" 2>/dev/null) || status=unknown
  [[ $status == Approved ]] || fail "The change request is not approved. Its status is $status."
  echo "ChangeGuard: the change request is approved."
}

# Like call, but asks GitHub. "call" sees these variables instead of the global ones.
github() {
  local CHANGEGUARD_URL=${GITHUB_API_URL:-https://api.github.com} TOKEN=$GITHUB_TOKEN
  call "$@"
}

sql() {
  jq -L "$(dirname "${BASH_SOURCE[0]}")" "$@"
}

ask() {
  call POST /api/impact-checks --data-binary @- < <(sql -c --arg database "$1" 'include "changeguard"; question($database)' <<<"$FOUND")
  [[ $STATUS == 200 ]] || fail "Could not check the impact ($STATUS). $(reason)"
  jq -e '.impact and .tables' <<<"$BODY" >/dev/null 2>&1 || fail "Could not check the impact: the answer is not readable."
}

# Reads the files into FOUND.
read_files() {
  local file found all=
  for file in "$@"; do
    [[ -f $file ]] || fail "The file $file does not exist."
    if ! tr -d '\0' <"$file" | cmp --silent - "$file"; then
      # UTF-16 and other files that are not plain text.
      found=$(jq -nc --arg file "$file" '[{unread: {file: $file, text: "(UTF-8 değil)"}}]')
    else
      found=$(sql -Rsc --arg file "$file" 'include "changeguard"; read_sql($file)' "$file") || fail "Could not read $file."
    fi
    all+=$found$'\n'
  done
  FOUND=$(sql -sc 'include "changeguard"; combine' <<<"$all") || fail "Could not read the files."
}

# Sets COMMENT to the id of the comment that this script wrote earlier, if there is one.
find_comment() {
  local path=$1 marker=$2 page=1
  COMMENT=
  while [[ -z $COMMENT ]]; do
    github GET "$path?per_page=100&page=$page"
    [[ $STATUS == 200 ]] || fail "Could not read the comments of the pull request ($STATUS)."
    # Anybody can write the marker, but only the workflow writes as this user.
    COMMENT=$(jq -r --arg marker "$marker" \
      '[.[] | select(.user.login == "github-actions[bot]" and (.body // "" | startswith($marker))).id][0] // empty' <<<"$BODY")
    [[ $(jq length <<<"$BODY") == 100 ]] || break
    page=$((page + 1))
  done
}

comment() {
  local database=$1 check=null event names marker text repository
  shift
  [[ -n $database ]] || fail "The name of the database is missing."
  [[ -n ${GITHUB_TOKEN:-} ]] || fail "The setting GITHUB_TOKEN is missing."
  event=$(jq -ec '{number: .pull_request.number, commit: .pull_request.head.sha, repository: .repository.full_name,
    isPrivate: (.repository.private == true)} | select(.number and .commit and .repository)' \
    "${GITHUB_EVENT_PATH:-/dev/null}" 2>/dev/null) || fail "This only works in a workflow for pull requests."
  names=$(jq --arg show "${CHANGEGUARD_SHOW_NAMES:-}" '.isPrivate or $show == "true"' <<<"$event")

  read_files "$@"
  if jq -e '.changes != []' <<<"$FOUND" >/dev/null; then
    sign_in
    ask "$database"
    check=$BODY
    # What these files create themselves is not in the catalog yet. That is no reason for a warning.
    text=$(sql -c --slurpfile check <(printf %s "$check") \
      'include "changeguard"; without_new($check[0])' <<<"$FOUND") || fail "Could not read the answer."
    if [[ $text != "$FOUND" ]]; then
      FOUND=$text
      check=null
      if jq -e '.changes != []' <<<"$FOUND" >/dev/null; then
        ask "$database"
        check=$BODY
      fi
    fi
  fi

  marker="<!-- changeguard:$(jq -rn --arg database "$database" '$database | @base64') -->"
  text=$(sql -r --slurpfile check <(printf %s "$check") --arg database "$database" --argjson event "$event" \
    --argjson names "$names" --arg url "${CHANGEGUARD_URL:-}" 'include "changeguard";
      comment($check[0]; $database; $event.commit; $names; $url | rtrimstr("/"))' <<<"$FOUND") ||
    fail "Could not write the comment."

  repository=/repos/$(jq -r .repository <<<"$event")
  find_comment "$repository/issues/$(jq -r .number <<<"$event")/comments" "$marker"
  if [[ -n $COMMENT ]]; then
    github PATCH "$repository/issues/comments/$COMMENT" --data-binary @- \
      < <(jq -Rs --arg marker "$marker" '{body: ($marker + "\n" + .)}' <<<"$text")
  elif jq -e '.changes != [] or .unread != []' <<<"$FOUND" >/dev/null; then
    github POST "$repository/issues/$(jq -r .number <<<"$event")/comments" --data-binary @- \
      < <(jq -Rs --arg marker "$marker" '{body: ($marker + "\n" + .)}' <<<"$text")
  else
    echo "ChangeGuard: no table or column is deleted or changed."
    return
  fi
  [[ $STATUS == 20[01] ]] || fail "Could not write the comment ($STATUS). $(jq -r '.message // empty' <<<"$BODY" 2>/dev/null)"
  echo "ChangeGuard: the comment on the pull request is up to date."
}

case "${1:-}:$#" in
  sync:1 | sync:2) sync "${2:-changeguard.json}" ;;
  check:2) check "$2" ;;
  comment:1) fail "Usage: changeguard.sh comment <database> [file...]" ;;
  comment:*) comment "${@:2}" ;;
  *) fail "Usage: changeguard.sh sync [file] | check <change request id> | comment <database> [file...]" ;;
esac
