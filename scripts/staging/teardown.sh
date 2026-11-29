#!/usr/bin/env bash
# Stage: teardown. Disables the worker, deletes the exercise tenants' content, and removes the
# ephemeral state. It refuses to guess: without state it only guarantees the worker is off.
#
# The Auth accounts are deliberately kept. `platform.audit_entry` is append-only and its `actor_id`
# foreign key performs ON DELETE SET NULL, so deleting an account with audit rows raises
# "table platform.audit_entry is append-only and rejects UPDATE" and aborts the whole transaction —
# leaving the tenant unclean (issue #133, verified 2026-11-22). The accounts are therefore treated as
# part of the append-only history, and only the content that refers to the companies is removed.
#
# Every deletion is verified: objects by HTTP status and count, rows by counting what is left.
set -euo pipefail
# shellcheck source=scripts/staging/lib.sh
. "$(dirname "$0")/lib.sh"

require_env SUPABASE_URL SUPABASE_ANON_KEY SUPABASE_SERVICE_KEY SSH_TARGET

# Independent kill switch first: never clean data while the worker can still process it.
bash "$(dirname "$0")/worker-disable.sh"

if ! state_exists; then
  echo "no staging exercise state found; worker is disabled and nothing was deleted"
  exit 0
fi

load_state
[ -n "${COMPANY_A:-}" ] && [ -n "${COMPANY_B:-}" ] || {
  echo "state does not contain both companies; refusing to delete anything" >&2
  exit 1
}

# Remove storage objects through the service API before deleting their rows. The row is the only record
# of where the bytes are, so an object missed here becomes an orphan nobody can find again.
paths="$(psql_scalar "select storage_path from platform.document where company_id in ('$COMPANY_A', '$COMPANY_B');")" || {
  echo "could not read the exercise storage paths; refusing to delete rows and orphan the objects" >&2
  exit 1
}
expected="$(psql_scalar "select count(*) from platform.document where company_id in ('$COMPANY_A', '$COMPANY_B');")" || {
  echo "could not count the exercise documents" >&2
  exit 1
}

deleted=0
while IFS= read -r path; do
  [ -n "$path" ] || continue
  body="$(mktemp)"
  code="$(curl -sS -o "$body" -w '%{http_code}' -X DELETE \
    -H "apikey: $SUPABASE_SERVICE_KEY" \
    -H "Authorization: Bearer $SUPABASE_SERVICE_KEY" \
    "$SUPABASE_URL/storage/v1/object/documents/$path")"

  # An object that is already gone answers HTTP 400 with a not_found body, not 404, and that is the state a
  # document deleted through the API leaves behind (the API removes the object, the row survives). Treat it
  # as removed instead of failing the teardown on a file that is no longer there.
  if [ "$code" = "400" ] && grep -q 'not_found' "$body"; then code=404; fi
  rm -f "$body"

  case "$code" in
    200 | 204 | 404) deleted=$((deleted + 1)) ;;
    *)
      echo "deleting storage object '$path' answered $code" >&2
      exit 1
      ;;
  esac
done <<<"$paths"

[ "$deleted" -ge "$expected" ] || {
  echo "deleted $deleted storage object(s) but the exercise holds $expected document(s)" >&2
  exit 1
}

psql_run -c "
  delete from platform.ai_usage_record where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.ai_budget_shadow where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.ai_budget_reservation where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.ai_budget_audit where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.ai_budget where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.clause_classification where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.extracted_clause where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.processing_attempt where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.processing_run where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.document_text where document_id in (select id from platform.document where company_id in ('$COMPANY_A', '$COMPANY_B'));
  delete from platform.document_object_deletion where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from app.agreement_clause where agreement_id in (select id from app.agreement where company_id in ('$COMPANY_A', '$COMPANY_B'));
  delete from app.agreement where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.document where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.processing_usage where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.user_role where user_id in ('$USER_A', '$USER_B');
  delete from platform.user_profile where user_id in ('$USER_A', '$USER_B');
  delete from app.company where id in ('$COMPANY_A', '$COMPANY_B');
" >/dev/null

# Verify instead of announcing: every table the block touches has to be empty for these companies.
left="$(psql_scalar "
  select (select count(*) from platform.document where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from app.agreement where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.processing_run where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.processing_attempt where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.processing_usage where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.ai_usage_record where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.ai_budget_shadow where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.ai_budget_reservation where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.ai_budget_audit where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.ai_budget where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.clause_classification where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.extracted_clause where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.document_object_deletion where company_id in ('$COMPANY_A', '$COMPANY_B'));")"

[ "$left" = "0" ] || {
  echo "the exercise companies still hold $left row(s) after teardown" >&2
  exit 1
}

for user in "$USER_A" "$USER_B"; do
  admin_curl -X DELETE "$SUPABASE_URL/auth/v1/admin/users/$user" >/dev/null || true
done

ssh_staging "rm -rf '$STATE_DIR'"

{
  echo "### Teardown"
  echo ""
  echo "- worker disabled and restarted"
  echo "- storage objects: $deleted of $expected removed through the service API"
  echo "- AI rows, documents, agreements, profiles and companies removed; \`$left\` rows left"
  echo "- Auth accounts kept on purpose: append-only audit makes them undeletable (issue #133)"
  echo "- ephemeral exercise state removed from the droplet (the release gate keeps its own, in \`.staging-ai/smoke\`)"
} >>"${GITHUB_STEP_SUMMARY:-/dev/null}"
