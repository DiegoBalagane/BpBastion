#!/bin/bash
# One-shot database preparation (ADR 0041): creates the database and two logins. Idempotent; a changed password in .env
# is applied on the next run. Passwords reach sqlcmd through the environment, never on a command line.
set -euo pipefail

for name in MSSQL_SA_PASSWORD DB_MIGRATOR_PASSWORD DB_APP_PASSWORD; do
  if [[ -z "${!name:-}" || "${!name}" == *"'"* || "${!name}" == *";"* ]]; then
    echo "$name is empty or contains a quote or a semicolon." >&2
    exit 1
  fi
done

export DB_NAME=BpBastion
SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -C -b -I -S mssql -U sa -i /init/init.sql
echo "Database logins are in place."
