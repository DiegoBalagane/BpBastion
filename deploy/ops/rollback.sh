#!/usr/bin/env bash
# Goes back to the previously deployed images (ADR 0042). Migrations are never reverted.
#   rollback.sh                 only if the last deployment added no migration
#   rollback.sh --keep-schema   old code on the new schema: you have checked that the new migrations only add things
# Otherwise restore the pre-deployment backup with restore.sh.
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"

keep_schema=''
case ${1:-} in
  '') ;;
  --keep-schema) keep_schema=1 ;;
  *) die "Usage: rollback.sh [--keep-schema]" ;;
esac

acquire_lock
current=$(state_read current-tag)
previous=$(state_read previous-tag)
[[ -n $previous ]] || die "No previous version is recorded."
mssql_is_running || die "SQL Server is not running, so the schema cannot be checked."

added=$(comm -13 <(state_read pre-deploy-migrations | sort) <(applied_migrations | sort))
if [[ -n $added && -z $keep_schema ]]; then
  log "The deployment of $current added migrations:"
  printf '%s\n' "$added" >&2
  backup=$(state_read pre-deploy-backup)
  die "Either rollback.sh --keep-schema, or restore.sh ${backup:-<archive>} --yes (loses everything written since)."
fi

export BP_IMAGE_TAG=$previous
for service in api worker web; do
  docker image inspect "$(image_of "$service")" >/dev/null 2>&1 || die "Image $(image_of "$service") is gone."
done

compose stop worker api >&2
compose up -d --wait --no-build >&2
state_write current-tag "$previous"
state_write previous-tag "$current"
state_write pre-deploy-migrations "$(applied_migrations)"
state_write pre-deploy-backup ''
echo "$(date -u +%Y-%m-%dT%H:%M:%SZ) rollback $current -> $previous" >>"$BP_STATE_DIR/history"
log "Rolled back to $previous."
