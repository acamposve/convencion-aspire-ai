# T19 — Operations: keep it running

**Status: done (2026-11-29).** The six acceptance criteria below each have verified evidence.
**Slice A (2026-11-22):** operator runbook and a timed local restore drill ·
**Slice B (2026-11-22):** release smoke gate executed green on staging ·
**Slice C (2026-11-22):** monitoring page, loopback-only `/health/ops` and the scheduled ops probe ·
**Slice D (2026-11-29):** the gate re-run on the deployed build, the teardown verified with counts, and AC5
closed with real container logs ·
**Depends on:** T18 (deployment) · **Blocks:** trusting the system with real data

What the acceptance criteria do not decide is carried forward in [§ Left undone](#left-undone--carried-forward)
rather than quietly closed.

## Objective

Deployment gets the MVP to a URL. This task makes it something you can leave running: it can be
restored, observed, and recovered — and the team knows what to do at 2am.

## Scope

**In:** backup and a **rehearsed** restore; monitoring and alerting on the probes and on error rate;
incident and rollback runbooks; a release smoke test that gates every deployment; a secret rotation
schedule (including the T16 credentials); log retention and what must never be logged; a documented
on-call expectation, even if the on-call is one person.

**Out:** deployment itself (T18); the features; capacity planning beyond a first estimate.

## Deliverables

| File | Purpose |
|---|---|
| [`docs/operations/runbook.md`](../operations/runbook.md) | **written (slice A):** first response for each P1-009 failure scenario, rollback, restore, worker kill-switch, escalation paths, proposed credential-rotation schedule |
| [`docs/operations/restore-drill.md`](../operations/restore-drill.md) | **written (slice A):** the rehearsed, timed `create → verify → restore → check` drill and its caveats |
| [`docs/operations/smoke-test.md`](../operations/smoke-test.md) | **written (slice B):** the release gate — sign in, upload, extract/text, queue, author, publish, compare, public portal — with its safety posture, cleanup and evidence template |
| [`docs/operations/monitoring.md`](../operations/monitoring.md) | **written (slice C):** the signals, the loopback-only reachability, the scheduled probe and its decision table, the thresholds still to be decided, and what is not measured |

## Acceptance criteria

1. **A restore is rehearsed and timed**, with the measured duration recorded. An untested backup is not a
   backup — and the first time anyone tests one should not be during an incident.
2. Every alert has a written first response that someone other than its author could follow.
3. The smoke test covers sign in, upload, process, read text, author a clause, publish, compare — signed
   in — plus the public portal anonymously. It runs against the deployed environment, not a container.
4. `/health/ready` returning 503 raises an alert; `/health/live` returning 200 after a failure is
   distinguished from a working service.
5. No log line contains a token, a password or a `service_role` key — checked by looking at real output.
6. Rotation is scheduled for every credential, with the T16 legacy credentials recorded as decommissioned
   (no rotation applicable).

## Progress against the acceptance criteria (2026-11-29)

| # | Criterion | State |
|---|---|---|
| 1 | A restore is rehearsed and timed | **met (2026-11-29):** the full `create → verify → restore → check` lifecycle ran in 35.74 s on a production-shaped synthetic set — [restore drill](../operations/restore-drill.md) — and the owner closed AC1 on that baseline with a policy that was re-sequenced the same day: target **30 daily + 12 monthly** copies to an external `age`-encrypted destination, **RTO target 1 hour**, **RPO up to 24 h**, no PITR; the daily schedule starts at the **first real contract with client data in production**, and until then the cover is Supabase native daily backups (**Pro plan to confirm before go-live**; 7 days, no Storage, not downloadable) plus a **monthly encrypted export** to the bucket ([owner sign-offs §3](../operations/owner-signoffs.md#3-already-decided-for-context)) |
| 2 | Every alert has a written first response someone else could follow | **met for the wired alerts:** [monitoring.md](../operations/monitoring.md) maps every probe condition to a [runbook](../operations/runbook.md) scenario. The probe covers database, queue and worker; provider outage and failed deployment are documented but not automated |
| 3 | Smoke test against the deployed environment | **met (2026-11-29):** 21 of 24 gate runs green, the last four on the current line of builds — `aab93bc`, `72541f6`, `266cd6e`, `a794695` — exercising sign in, upload, extract/text, process → `Queued` with the worker off, author, publish, compare and the public portal anonymously, with the worker left disabled and the tenant empty afterwards — [evidence](../operations/smoke-test.md). The three failures are on record: two on 2026-11-22 before the gate was finished and one on 2026-11-29 from the storage-delete `400` fixed in #164 |
| 4 | `/health/ready` 503 alerts; `/health/live` distinguished | **met:** the scheduled [ops probe](../../.github/workflows/ops-probe.yml) fails P1 when readiness or liveness is not 200, asserts the edge answers `404` for `/health/ops` and that port 8081 is loopback-only ([monitoring.md](../operations/monitoring.md)), and it has run on schedule 30 times without a failure, the latest on 2026-11-29 09:29 UTC |
| 5 | No log line contains a token, password or `service_role` key | **met (2026-11-29):** 1,284 lines of `api`/`worker`/`caddy` logs contained 0 matches for eight secret patterns and 0 for the exact value of four configured secrets (database password in both forms, Supabase secret key, two Azure keys); the deploy and gate logs were clean too, with GitHub masking 17 and 32 values — [issue #132](https://github.com/acamposve/convencion-aspire-ai/issues/132) |
| 6 | Rotation scheduled; T16 legacy credentials decommissioned | **met (2026-11-29):** the [runbook §7](../operations/runbook.md#7-credential-rotation-schedule) schedule is ratified by the Product Owner for every credential — 90 days and on any personnel change, with the per-credential verification as the completion test — and records live in a private operations log outside the repository; T16 is recorded as not applicable. No rotation has been executed yet: the decision schedules it |

## Left undone — carried forward

These are real gaps, not tasks this record forgot to tick:

| Item | Why it is not closed here | Where it lives next |
|---|---|---|
| Automatic daily backup | AC1 fixes the policy (daily, 30 + 12 monthly, 1-hour RTO target) but the work is re-sequenced: it starts at the first real contract with client data in production, so no copy runs today | the backup job implementation, Phase 2 onwards |
| Restore drill against Supabase | AC1 closes on the local baseline; a provider-target drill is a condition for any release note that quotes a recovery time | before any such release note |
| Document storage backup | Not decided: operator-run or automated, and the off-site location | [P1-007 §10](../operations/p1-007-backup-restore.md#10-open-decisions) |
| Credential rotations | Scheduled and signed; executing the first one is a separate, deliberate action | [runbook §7](../operations/runbook.md#7-credential-rotation-schedule) |
| SLO thresholds and the alert recipient | Owner decision, still open | [owner sign-offs](../operations/owner-signoffs.md) item 4 |
| Standing authorization of the release gate | The gate runs on explicit dispatch; whether it becomes a condition of every deploy is a decision | [owner sign-offs](../operations/owner-signoffs.md) item 9 |
| Live two-tenant exercise and kill-switch drill | Needs the authorization in sign-off 5 and the workers enabled in a window | issue #47 |

## Risks

- **A restore plan that has never been executed** is the most common way a team discovers, mid-incident,
  that its backups are unusable.
- Health endpoints disclose whether the schema is present (audit M4); in a deployed environment they should
  be reachable only by the platform's health checker.
- Monitoring that nobody watches is decoration. If there is one operator, the alerts must be few, loud and
  actionable.
