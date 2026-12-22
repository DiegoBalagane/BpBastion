#!/usr/bin/env bash
# One check of the running stack, meant for cron every 5 minutes (ADR 0042). Reports to a dead man's switch: silence
# (server down, cron dead) raises the alert there. Messages hold service and queue names and counts only.
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"

problems=()

states=$(compose ps -a --format '{{.Service}} {{.State}} {{.Health}}' 2>/dev/null | tr -d '\r') || states=''
for service in $(compose config --services 2>/dev/null | tr -d '\r'); do
  case $service in db-init | migrate) continue ;; esac
  read -r _ state health <<<"$(grep -m1 "^$service " <<<"$states" || echo "$service missing")"
  if [[ $state != running || (-n ${health:-} && $health != healthy) ]]; then
    problems+=("service $service is $state ${health:-}")
  fi
done

if queues=$(compose exec -T rabbitmq rabbitmqctl -q list_queues name messages --no-table-headers </dev/null | tr -d '\r'); then
  while read -r queue count; do
    if [[ $queue =~ _(error|skipped)$ && ${count:-0} -gt 0 ]]; then problems+=("queue $queue holds $count"); fi
  done <<<"$queues"
else
  problems+=("queues cannot be listed")
fi

if [[ -n ${PROBE_URL:-} ]] && ! curl -fsS -m 15 "$PROBE_URL" >/dev/null; then
  problems+=("probe of the public address failed")
fi

disk_max=${DISK_MAX_PERCENT:-85}
docker_root=$(docker info -f '{{.DockerRootDir}}' 2>/dev/null || true)
for path in "$BP_STATE_DIR" "$docker_root"; do
  [[ -d $path ]] || continue
  used=$(df -P "$path" | awk 'NR == 2 { sub("%", "", $5); print $5 }')
  if ((used >= disk_max)); then problems+=("disk of $path is ${used}% full"); fi
done

# The backup job reports its own failures; this catches a job that stopped running.
last=$(state_read last-backup-success)
age_limit=$((${BACKUP_MAX_AGE_HOURS:-26} * 3600))
if [[ -z $last ]] || (($(date -u +%s) - last > age_limit)); then
  problems+=("no successful backup within ${BACKUP_MAX_AGE_HOURS:-26} h")
fi

if ((${#problems[@]})); then
  report=$(printf '%s\n' "${problems[@]}")
  log "Problems:"
  printf '%s\n' "$report" >&2
  ping_heartbeat "${HEARTBEAT_MONITOR_URL:-}" fail "$report"
  exit 1
fi
ping_heartbeat "${HEARTBEAT_MONITOR_URL:-}" ok ok
log "All checks passed."
