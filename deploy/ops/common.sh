#!/usr/bin/env bash
# Shared by the operation scripts (ADR 0042). Source it, do not run it.
set -Eeuo pipefail
umask 077

# Git Bash on a workstation must not rewrite container paths; a Linux server ignores this.
export MSYS_NO_PATHCONV=1

OPS_DIR=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
DEPLOY_DIR=$(dirname "$OPS_DIR")
REPO_DIR=$(dirname "$DEPLOY_DIR")

BP_OPS_ENV=${BP_OPS_ENV:-/etc/bpbastion/ops.env}
if [[ -f $BP_OPS_ENV ]]; then
  set -a
  # shellcheck disable=SC1090
  source "$BP_OPS_ENV"
  set +a
fi

BP_ENV_FILE=${BP_ENV_FILE:-$DEPLOY_DIR/.env}
BP_COMPOSE_FILES=${BP_COMPOSE_FILES:-docker-compose.prod.yml}
BP_STATE_DIR=${BP_STATE_DIR:-/var/lib/bpbastion-ops}
BP_RCLONE_IMAGE=${BP_RCLONE_IMAGE:-rclone/rclone:1.76.1}
BP_DB_NAME=BpBastion

log() { printf '%s %s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$*" >&2; }
die() { log "ERROR: $*"; exit 1; }

[[ -f $BP_ENV_FILE ]] || die "Missing $BP_ENV_FILE (set BP_ENV_FILE)."
mkdir -p "$BP_STATE_DIR"

# docker.exe needs Windows paths; on Linux the path is used as it is.
host_path() { if command -v cygpath >/dev/null 2>&1; then cygpath -m "$1"; else printf '%s' "$1"; fi; }

# The process environment wins over the env file, as it does for docker compose.
setting() {
  local name=$1 fallback=${2:-} value=${!1:-}
  if [[ -z $value ]]; then
    value=$(sed -n "s/^[[:space:]]*$name=//p" "$BP_ENV_FILE" | tail -n 1 | tr -d '\r')
  fi
  printf '%s' "${value:-$fallback}"
}

state_read() { if [[ -f $BP_STATE_DIR/$1 ]]; then cat "$BP_STATE_DIR/$1"; fi; }
state_write() { printf '%s\n' "$2" >"$BP_STATE_DIR/$1"; }

# The deployed version lives in the state folder, so that every later command uses the same images.
if [[ -z ${BP_IMAGE_TAG:-} && -n $(state_read current-tag) ]]; then
  BP_IMAGE_TAG=$(state_read current-tag)
  export BP_IMAGE_TAG
fi

compose() {
  local args=() file
  for file in $BP_COMPOSE_FILES; do args+=(-f "$(host_path "$DEPLOY_DIR/$file")"); done
  docker compose "${args[@]}" --env-file "$(host_path "$BP_ENV_FILE")" "$@"
}

image_of() { printf '%s/%s:%s' "$(setting BP_IMAGE_PREFIX bpbastion)" "$1" "${BP_IMAGE_TAG:-$(setting BP_IMAGE_TAG prod)}"; }

project_name() { compose config 2>/dev/null | sed -n 's/^name: //p'; }

report_volume() {
  local project volume
  project=$(project_name)
  volume=$(docker volume ls -q --filter "label=com.docker.compose.project=$project" \
    --filter label=com.docker.compose.volume=report-data)
  [[ -n $volume ]] || die "No report volume for compose project '$project'."
  printf '%s' "$volume"
}

# Runs a query as sa inside the SQL Server container; the password never leaves the container.
sql() {
  # shellcheck disable=SC2016
  compose exec -T mssql bash -c \
    'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -C -b -I -S localhost -U sa -h -1 -W -Q "SET NOCOUNT ON; $1"' \
    _ "$1" </dev/null | tr -d '\r'
}

applied_migrations() {
  sql "IF OBJECT_ID(N'$BP_DB_NAME.bp.__EFMigrationsHistory') IS NOT NULL
         SELECT MigrationId FROM $BP_DB_NAME.bp.__EFMigrationsHistory ORDER BY MigrationId"
}

mssql_is_running() { [[ -n $(compose ps -q --status running mssql 2>/dev/null) ]]; }

# Encrypted off-site storage. RCLONE_CONFIG_FILE holds the crypt remote; BP_RCLONE_VOLUME is an optional extra mount
# (used when the "remote" is a local disk, as in a restore drill).
rclone_run() {
  local config=${RCLONE_CONFIG_FILE:-/etc/bpbastion/rclone.conf} extra=()
  [[ -f $config ]] || die "Missing rclone configuration $config (see deploy/ops/rclone.conf.example)."
  if [[ -n ${BP_RCLONE_VOLUME:-} ]]; then extra=(-v "$BP_RCLONE_VOLUME"); fi
  docker run --rm -i -v "$(host_path "$config"):/config/rclone/rclone.conf:ro" "${extra[@]}" "$BP_RCLONE_IMAGE" "$@"
}

# Healthchecks.io style: GET/POST the URL on success, URL/fail on failure. An empty URL disables the ping.
ping_heartbeat() {
  local url=$1 result=$2 message=${3:-}
  [[ -n $url ]] || return 0
  if [[ $result != ok ]]; then url="$url/fail"; fi
  curl -fsS -m 10 --retry 3 --data-raw "$message" "$url" >/dev/null || log "Heartbeat could not be sent."
}

# One state-changing operation at a time. Nested scripts inherit the lock.
acquire_lock() {
  [[ -z ${BP_LOCK_HELD:-} ]] || return 0
  local lock=$BP_STATE_DIR/lock holder
  if ! mkdir "$lock" 2>/dev/null; then
    holder=$(cat "$lock/pid" 2>/dev/null || true)
    if [[ -n $holder ]] && kill -0 "$holder" 2>/dev/null; then die "Another operation is running (pid $holder)."; fi
    log "Removing a stale lock."
    rm -rf "$lock"
    mkdir "$lock"
  fi
  echo $$ >"$lock/pid"
  export BP_LOCK_HELD=1
  LOCK_OWNED=$lock
}

WORK_DIR=''
LOCK_OWNED=''
cleanup() {
  if [[ -n $WORK_DIR ]]; then rm -rf "$WORK_DIR"; fi
  if [[ -n $LOCK_OWNED ]]; then rm -rf "$LOCK_OWNED"; fi
}
trap cleanup EXIT

new_work_dir() { WORK_DIR=$(mktemp -d "$BP_STATE_DIR/tmp.XXXXXX"); }
