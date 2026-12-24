#!/usr/bin/env bash
# Connects a build pipeline to ChangeGuard. Needs bash, curl and jq.
#
#   changeguard.sh sync [file]               sends the assets in the file (changeguard.json) to the catalog
#   changeguard.sh check <change request id> succeeds only when the change request is approved
#
# Settings: CHANGEGUARD_URL, CHANGEGUARD_CLIENT_ID and CHANGEGUARD_CLIENT_SECRET.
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

case "${1:-}:$#" in
  sync:1 | sync:2) sync "${2:-changeguard.json}" ;;
  check:2) check "$2" ;;
  *) fail "Usage: changeguard.sh sync [file] | changeguard.sh check <change request id>" ;;
esac
