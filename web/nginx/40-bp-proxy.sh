#!/bin/sh
# Writes the proxy-dependent nginx settings to the tmpfs (the root filesystem is read-only). ADR 0041.
#   TRUSTED_PROXY  one address or CIDR of the TLS terminator or tunnel; only it may name the client.
#   HSTS_MAX_AGE   seconds; set only where nginx is the last hop that can add the header.
set -eu

dir=/tmp/bp-proxy
mkdir -p "$dir"
: > "$dir/realip.conf"
: > "$dir/trusted.geo"

if [ -n "${TRUSTED_PROXY:-}" ]; then
  case "$TRUSTED_PROXY" in
    *[!0-9a-fA-F.:/]*) echo "TRUSTED_PROXY must be one IP address or CIDR." >&2; exit 1 ;;
  esac
  printf 'set_real_ip_from %s;\nreal_ip_header X-Forwarded-For;\n' "$TRUSTED_PROXY" > "$dir/realip.conf"
  printf '%s 1;\n' "$TRUSTED_PROXY" > "$dir/trusted.geo"
fi

hsts=""
if [ -n "${HSTS_MAX_AGE:-}" ]; then
  case "$HSTS_MAX_AGE" in
    *[!0-9]*) echo "HSTS_MAX_AGE must be a number of seconds." >&2; exit 1 ;;
  esac
  hsts="max-age=$HSTS_MAX_AGE"
fi
printf 'map $host $bp_hsts { default "%s"; }\n' "$hsts" > "$dir/hsts.conf"
