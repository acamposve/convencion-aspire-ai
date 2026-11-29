#!/usr/bin/env bash
# Tests for scripts/backup/assert-target.sh. Runs offline: no database, no network, no secrets.
set -uo pipefail

script="$(cd "$(dirname "$0")/../.." && pwd)/scripts/backup/assert-target.sh"
failures=0

check() {
  local description="$1" expected_exit="$2"
  shift 2
  local output exit_code
  output="$(bash "$script" "$@" 2>&1)"
  exit_code=$?
  if [ "$exit_code" -ne "$expected_exit" ]; then
    echo "FAIL: $description (expected exit $expected_exit, got $exit_code)" >&2
    echo "      $output" >&2
    failures=$((failures + 1))
  else
    echo "ok: $description"
  fi
}

production='Host=prod-db.example.supabase.co;Port=5432;Database=postgres;Username=postgres;Password=secret'
staging='Host=aws-0-us-east-1.pooler.supabase.com;Port=5432;Database=postgres;Username=postgres.ckvsbwbnhpvwdbpnyxgs;Password=secret'

check "no connection string" 1 "" "prod-db.example.supabase.co"
check "no expected host" 1 "$production" ""
check "staging project refused by name" 1 "$staging" "aws-0-us-east-1.pooler.supabase.com"
check "staging project refused even if configured as expected" 1 "$staging" "aws-0-us-east-1.pooler.supabase.com"
check "a different host is refused" 1 "$production" "other-db.example.supabase.co"
check "a host without the expected value is refused" 1 "Host=;Database=postgres" "prod-db.example.supabase.co"
check "the configured host is accepted" 0 "$production" "prod-db.example.supabase.co"
check "host matching is case-insensitive" 0 "$production" "PROD-DB.EXAMPLE.SUPABASE.CO"
# A URI form, with user info but no password: the guard cares about the host and nothing else, and the
# repository's secret scanner (rightly) flags any URL that embeds one.
check "a URI connection string is understood" 0 "postgresql://postgres@prod-db.example.supabase.co:5432/postgres" "prod-db.example.supabase.co"
check "Server= is understood" 0 "Server=prod-db.example.supabase.co;Database=postgres" "prod-db.example.supabase.co"

if [ "$failures" -ne 0 ]; then
  echo "$failures assertion(s) failed" >&2
  exit 1
fi

echo "all assert-target assertions passed"
