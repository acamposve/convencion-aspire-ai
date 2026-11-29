#!/usr/bin/env bash
# Refuses a backup target that is not the explicitly configured production host.
#
# Runs before the dump reads anything. Two independent refusals:
#   * the connection string must carry a host, and it must equal the expected host exactly;
#   * the staging project is refused by name, so a copy-pasted secret cannot turn this into a staging dump.
#
# Usage: assert-target.sh <connection-string> <expected-host>
set -euo pipefail

connection="${1:-}"
expected="${2:-}"

fail() {
  echo "backup target refused: $*" >&2
  exit 1
}

[ -n "$connection" ] || fail "no connection string was provided"
[ -n "$expected" ] || fail "the expected host is not configured (BACKUP_EXPECTED_DB_HOST)"

# The staging project. Its presence anywhere in the connection string is a refusal, whatever else matches.
staging_marker="ckvsbwbnhpvwdbpnyxgs"
case "$(printf '%s' "$connection" | tr '[:upper:]' '[:lower:]')" in
  *"$staging_marker"*) fail "this is the staging project ($staging_marker), not production" ;;
esac

# Host out of a key/value connection string (Host=… / Server=…), or out of a URI (postgres://user@host:port/db).
host=""
if [[ "$connection" =~ [Hh][Oo][Ss][Tt]=([^;\ ]+) ]]; then
  host="${BASH_REMATCH[1]}"
elif [[ "$connection" =~ [Ss][Ee][Rr][Vv][Ee][Rr]=([^;\ ]+) ]]; then
  host="${BASH_REMATCH[1]}"
elif [[ "$connection" =~ ^[a-zA-Z0-9+]+://([^@/]*@)?([^:/?]+) ]]; then
  host="${BASH_REMATCH[2]}"
fi

[ -n "$host" ] || fail "no host could be read from the connection string"

host_lower="$(printf '%s' "$host" | tr '[:upper:]' '[:lower:]')"
expected_lower="$(printf '%s' "$expected" | tr '[:upper:]' '[:lower:]')"

[ "$host_lower" = "$expected_lower" ] ||
  fail "host '$host' is not the configured production host '$expected'"

echo "backup target accepted: $host"
