#!/usr/bin/env bash
# Deploys one version of the images and remembers the previous one (ADR 0042).
#   deploy.sh                 build the checked-out commit and deploy it
#   deploy.sh <tag> --pull    deploy images built elsewhere
#   deploy.sh --build-only    build only (for a restore on an empty server)
# --skip-backup is for the first deployment or a drill.
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"

tag='' pull='' build_only='' skip_backup=''
for argument in "$@"; do
  case $argument in
    --pull) pull=1 ;;
    --build-only) build_only=1 ;;
    --skip-backup) skip_backup=1 ;;
    -*) die "Unknown option $argument." ;;
    *) tag=$argument ;;
  esac
done

if [[ -z $tag ]]; then
  changes=$(git -C "$(host_path "$REPO_DIR")" status --porcelain) || die "git status failed; name a tag."
  [[ -z $changes ]] || die "The working tree is not clean; commit, or name a tag."
  tag=$(git -C "$(host_path "$REPO_DIR")" rev-parse --short=12 HEAD)
fi
[[ $tag =~ ^[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}$ ]] || die "Not a valid image tag: $tag"

acquire_lock
previous=$(state_read current-tag)
export BP_IMAGE_TAG=$tag

have_images() {
  local service
  for service in api worker web; do
    docker image inspect "$(image_of "$service")" >/dev/null 2>&1 || return 1
  done
}

# A tag is built once: the same tag always means the same images.
if have_images; then
  log "Images of $tag are present."
elif [[ -n $pull ]]; then
  compose pull api worker web >&2
else
  compose build api worker web >&2
fi
have_images || die "Images of $tag are missing."
[[ -z $build_only ]] || exit 0

backup='' before=''
if mssql_is_running; then
  before=$(applied_migrations)
  if [[ -z $skip_backup ]]; then
    log "Backup before the deployment."
    backup=$(BP_IMAGE_TAG=${previous:-$tag} "$OPS_DIR/backup.sh")
  fi
elif [[ -n $previous && -z $skip_backup ]]; then
  die "SQL Server is not running, so no backup can be taken. Start it, or pass --skip-backup."
fi

start() {
  # Nothing may run against a schema that is being changed (ADR 0041).
  compose stop worker api >&2
  compose up -d --wait --no-build >&2
}

if ! start; then
  log "Deployment of $tag FAILED."
  if [[ -n $previous && -n $before && $(applied_migrations) == "$before" ]]; then
    log "The schema did not change: going back to $previous."
    BP_IMAGE_TAG=$previous start || die "The previous version does not start either."
    die "Rolled back to $previous."
  fi
  die "Not rolled back automatically (first deployment or changed schema). Backup: ${backup:-none}. See docs/operations.md."
fi

state_write current-tag "$tag"
if [[ -n $previous && $previous != "$tag" ]]; then
  state_write previous-tag "$previous"
  state_write pre-deploy-migrations "$before"
  state_write pre-deploy-backup "$backup"
fi
echo "$(date -u +%Y-%m-%dT%H:%M:%SZ) deploy $tag (previous: ${previous:-none}, backup: ${backup:-none})" \
  >>"$BP_STATE_DIR/history"
log "Deployed $tag."
