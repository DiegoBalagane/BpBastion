#!/usr/bin/env bash
# Replaces the database and the report files with a backup, on this or on an empty server (ADR 0042).
#   restore.sh list
#   restore.sh latest --yes
#   restore.sh bpbastion-20261222T020000Z.tar.gz --yes
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"

remote=${BACKUP_REMOTE:-bpcrypt:}
wanted=${1:-}

list_backups() { rclone_run lsf "$remote" --files-only --include 'bpbastion-*.tar.gz' </dev/null | sort; }

[[ -n $wanted ]] || die "Usage: restore.sh list | restore.sh <archive|latest> --yes"
if [[ $wanted == list ]]; then list_backups; exit 0; fi
[[ ${2:-} == --yes ]] || die "This OVERWRITES the database and the report files. Add --yes."

acquire_lock
if [[ $wanted == latest ]]; then
  wanted=$(list_backups | tail -n 1)
  [[ -n $wanted ]] || die "No backup found."
fi

new_work_dir
mkdir "$WORK_DIR/content"
log "Downloading $wanted."
rclone_run cat "$remote$wanted" </dev/null >"$WORK_DIR/archive.tar.gz"
tar -C "$WORK_DIR/content" -xzf "$WORK_DIR/archive.tar.gz"
(cd "$WORK_DIR/content" && sha256sum -c SHA256SUMS >&2)

# Start the version that made the backup, if its images are here; otherwise the current one, which migrates forward.
backup_tag=$(sed -n 's/^image_tag=//p' "$WORK_DIR/content/manifest")
previous_tag=${BP_IMAGE_TAG:-}
export BP_IMAGE_TAG=$backup_tag
if ! docker image inspect "$(image_of api)" >/dev/null 2>&1; then
  if [[ -n $previous_tag ]]; then BP_IMAGE_TAG=$previous_tag; else unset BP_IMAGE_TAG; fi
  log "Images of version $backup_tag are missing; using $(image_of api)."
  docker image inspect "$(image_of api)" >/dev/null 2>&1 || die "No images. Run: deploy.sh --build-only"
fi

log "Stopping the applications."
compose stop caddy web worker api >&2
compose up -d --wait --no-build mssql >&2
compose run --rm --no-deps db-init >&2

log "Restoring the database."
bak=/var/opt/mssql/data/restore.bak
compose exec -T mssql bash -c "cat > $bak" <"$WORK_DIR/content/db.bak"
sql "IF DB_ID(N'$BP_DB_NAME') IS NOT NULL ALTER DATABASE [$BP_DB_NAME] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
     RESTORE DATABASE [$BP_DB_NAME] FROM DISK = N'$bak' WITH REPLACE, CHECKSUM;
     ALTER DATABASE [$BP_DB_NAME] SET MULTI_USER;" >&2
compose exec -T mssql rm -f "$bak" </dev/null
# Logins belong to the server, users to the database: link them again, a new server gave the logins new ids.
sql "USE [$BP_DB_NAME];
     ALTER USER bp_app WITH LOGIN = bp_app;
     ALTER USER bp_migrator WITH LOGIN = bp_migrator;" >&2
sql "DBCC CHECKDB ([$BP_DB_NAME]) WITH NO_INFOMSGS" >&2
# A backup brings back sessions and links that were revoked or used after it: end them all, people sign in again.
sql "DELETE FROM $BP_DB_NAME.auth.RefreshToken; DELETE FROM $BP_DB_NAME.auth.AccountToken;" >&2

log "Restoring the report files."
compose create --no-build api >&2
docker run --rm -i --user 0 -v "$(report_volume):/data" --entrypoint bash "$(image_of api)" -c \
  'set -e; find /data -mindepth 1 -delete; tar -xf - -C /data; chown -R app:app /data' <"$WORK_DIR/content/reports.tar"

log "Starting the stack."
compose up -d --wait --no-build >&2
state_write current-tag "${BP_IMAGE_TAG:-$(setting BP_IMAGE_TAG prod)}"
log "Restored $wanted. Read 'After a restore' in docs/operations.md."
