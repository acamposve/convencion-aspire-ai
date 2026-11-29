# Proposal — automated daily backup of the production database

**Status: proposal + Phase 1 skeleton. Nothing is scheduled and no backup runs today.** The workflow that
implements Phase 1 (`.github/workflows/backup.yml`) ships **disabled by default**: its schedule no-ops unless
the repository variable `BACKUP_ENABLED` is `'true'`, and its real-run job re-checks the target host before
reading anything.

**Re-sequenced on 2026-11-29 (option 3): the policy does not change, the calendar does.** The daily schedule
and Phases 2–5 start at **the first real contract with client data in production**, not before — there is no
production to protect yet, and building the scheduler, the alerting and the key custody ahead of the data is
work against nothing. Until that day the cover is Supabase's **native daily backups** (which need the project
on the **Pro plan** — confirm in the dashboard before go-live, because Free has none — and which keep 7 days,
are not downloadable and exclude Storage) plus a **monthly encrypted export** to the external bucket, by
`workflow_dispatch` or by hand, with the Phase 1 pipeline that CI already proves.

This page is the decision gate for
[P1-007 §10](../operations/p1-007-backup-restore.md#10-open-decisions) and for the policy ratified on
2026-11-29 ([owner sign-offs §3](../operations/owner-signoffs.md#3-already-decided-for-context)): **daily,
30 daily copies + 12 monthly, external `age`-encrypted destination, RTO target 1 hour, RPO up to 24 h, no
managed PITR**.

---

## 1. Scope of this proposal, stated before anything else

| | |
|---|---|
| **Phase 1 backs up the database only** | `create` + `verify` of the 46 `app`/`platform` tables through [`Convenciones.Backup`](../../src/Convenciones.Backup), then compression, encryption and upload. **Storage is not downloaded, packaged or copied** — that is Phase 4 and it is not decided |
| **RPO: up to 24 hours** | One dump a day, no PITR. A failure at 02:00 loses up to a day of writes. This is the direct consequence of the ratified policy, and it must be visible wherever the backup is described. Revisited only if an SLA demands a shorter RPO — and PITR would still not cover Storage |
| **RTO: 1 hour, as a target** | The measured local lifecycle is 35.74 s on a 221,549-row, 230 MiB set ([restore drill](../operations/restore-drill.md)). That is a baseline, not a production figure: the target stays unproven until a drill runs against the real destination |
| **Never staging** | The job refuses any dataset that is not the explicitly configured production host, and refuses the staging project by name. Staging holds synthetic data and two public gazettes and is not backed up, ever |
| **Trigger, not a date** | Phases 2–5 begin at the **first real contract with client data in production**. An interim monthly export plus Supabase's native daily cover the gap until then |

## 2. Why a scheduled GitHub Actions workflow, and not a cron on the droplet

| | Scheduled workflow (proposed) | Cron on the droplet |
|---|---|---|
| Lives where the secrets and the run history already are | yes — Environment `backup`, run log with actor and timings | no — third surface to patch and monitor |
| Survives losing the droplet | yes — runner is ephemeral, destination is external | no — the schedule dies with the host, and so does the backup |
| Concurrency and locking | one line (`concurrency: group: backup`) | a lockfile to write and get wrong |
| Cost | runner minutes | host maintenance |

The droplet is a single point of failure, and it already has no off-site copy
([P1-007 §7](../operations/p1-007-backup-restore.md#7-rpo--rto--capability-not-a-promise)). A backup that
lives next to the database it protects is not a backup.

## 3. The pipeline

```
Convenciones.Backup create      # REPEATABLE READ snapshot, 46 tables, manifest + schema fingerprint
  → verify                      # re-hashes every file in the set and checks lengths
  → check --directory           # the live database matches its own manifest (read-only)
  → tar | zstd -19              # one artifact
  → age -r <public key>         # encrypted at rest, before it leaves the runner
  → aws s3 cp                   # external S3-compatible destination
```

- **Tool choice.** `pg_dump` alone would lose the manifest, the schema fingerprint and the migration
  high-water mark, and would duplicate a path already covered by 13 `BackupRestoreTests`. The tool is already
  the object of the drill.
- **Storage root is deliberately omitted.** `create --storage-root` is optional; Phase 1 runs without it, so
  `manifest.Storage` is null and no document ever enters the artifact. That is the scope line, enforced by the
  command itself rather than by a comment.
- **Compression `zstd -19`** — the set is CSV plus (later) files; zstd is faster and smaller than gzip at this
  ratio, and it is preinstalled on the runner.
- **Encryption `age` with a public key.** The recipient lives in a repository variable; the **private identity
  is never in CI and never on the droplet**. Consequence to accept on purpose: neither GitHub nor the host can
  read historical backups — a restore needs the owner's identity. That is the property being bought.
- **Destination: external S3-compatible bucket**, outside the application's provider. A bucket in the same
  Supabase project shares a failure domain with the database it is supposed to survive.
- **Retention by lifecycle rules, not by code**: `daily/` expires at 30 days, `monthly/` at 12 months. The job
  writes `daily/YYYY-MM-DD/backup-<timestamp>.tar.zst.age`, and on the first of the month also writes
  `monthly/YYYY-MM/`. Deleting objects is the bucket's job; the workflow never prunes.

## 4. The two locks that keep this away from staging

1. **Enable flag.** `schedule` runs only when `vars.BACKUP_ENABLED == 'true'`. Absent or `false`, the job is
   skipped — the same shape as `Worker__Enabled=false`.
2. **Host guard** ([`scripts/backup/assert-target.sh`](../../scripts/backup/assert-target.sh)), checked before
   the dump reads a single row:
   - the connection string must carry a host, and it must equal `BACKUP_EXPECTED_DB_HOST` exactly
     (case-insensitive);
   - the staging project identifier (`ckvsbwbnhpvwdbpnyxgs`) is refused by name even if it were configured as
     the expected host;
   - no host, no expected host, or any mismatch is a hard failure with a non-zero exit.

Underneath both there is a third, permanent one: **staging has no `BACKUP_*` configuration at all**, so there is
nothing for it to dump into.

## 5. Integrity without a destructive drill every day

| Frequency | Check | Cost | What it proves |
|---|---|---|---|
| Every run | `verify` — re-hash every file of the set | seconds | the set on disk is the set the manifest describes |
| Every run | `check --connection … --directory …` against the **source** | seconds, read-only | the dump is a faithful copy: row counts, financial and referential invariants, sequence high-water marks |
| Every run | decrypt the artifact just uploaded and `verify` it again | ~1 min | encryption, upload and download all work; no backup exists that cannot be read |
| Weekly (Phase 3) | restore into a **disposable PostgreSQL container on the runner** + `check` | ~35 s measured | the artifact is restorable — never into production, never into staging |
| Continuous (Phase 2) | freshness probe: fail if the newest object is older than 26 h, opening an issue like the ops alert did in #128 | seconds | a broken job is not discovered 30 days later |

## 6. What Phase 1 ships, and what it does not

**Ships:** the workflow (`selftest` job + `backup` job behind both locks), the host guard and its test, and
this page. The `selftest` job runs the whole pipeline against a disposable `postgres:17-alpine` service
container on the runner — create, verify, check, tar, zstd, age encrypt, decrypt, verify again and compare
hashes — so the pipeline can be demonstrated without a bucket and without touching any real database.

**Does not ship:** the schedule (disabled), the bucket, the freshness probe (Phase 2), the weekly restore
(Phase 3), Storage (Phase 4), and any RTO measurement against the real destination (Phase 5).

## 7. Decisions the Product Owner must take before the schedule is turned on

These are **not** needed to keep Phase 1 as it is, and none of them blocks work today: the trigger for the
schedule is the first real contract in production, and these are what that day requires.

| # | Decision | Why it blocks |
|---|---|---|
| 1 | **External S3-compatible provider and monthly budget** (Backblaze B2, Cloudflare R2, S3…) | There is nowhere to upload. The database side costs cents at pilot volume (R2 $0.015/GB-month, B2 $6.95/TB-month, both with free egress); the expensive part would be full daily copies of Storage, which is why Phase 4 must be incremental |
| 2 | **Custody of the `age` private identity** (which password manager, who else holds a copy, where the printed copy lives) | Without it the backups are unreadable; with it in CI the encryption protects nothing |
| 3 | **Confirmation that the production database role can set `session_replication_role`** | The dump does not need it, the **restore** does. It has not been checked against Supabase, and Phase 3's restore drill and any real recovery depend on it |
| 4 | **Storage backup policy** (operator-run vs automated, incremental vs full, and its budget) | Phase 4. A daily full copy of the bucket is a cost decision before it is a technical one |
| 5 | **Whether the job also runs against staging with synthetic data** as a smoke test of itself, in a separate bucket with two-day retention | Recommended, but it is a new surface and therefore a decision |
| 6 | **Confirm the Supabase plan is Pro before go-live** | The interim cover is Supabase's native daily backups, and **Free has none**. This one is not an engineering task but a dashboard check that must happen before real client data lands |

## 8. Phases and effort

**The trigger:** Phases 2–5 start at the first real contract with client data in production. Until then, the
interim cover in the header applies and nothing below is built.

| Phase | Content | Effort |
|---|---|---|
| **1 (done)** | Workflow skeleton disabled by default, host guard + test, self-test pipeline, this page | ~1 day |
| 2 | Freshness probe and alert-to-issue | ~2 h |
| 3 | Weekly restore into a disposable container, with `check` | ~half a day |
| 4 | Storage backup: incremental sync with checksums against `platform.document.checksum_sha256` | ~1 day, after decision 4 |
| 5 | Drill against the real destination and the first honest RTO figure | ~2 h, after decisions 1–3 |
| — | **Interim until the trigger**: monthly encrypted export by `workflow_dispatch` or by hand, plus Supabase native daily (decision 6) | minutes per run, no new code |

## 9. Out of scope, explicitly

Managed PITR and point-in-time recovery · cross-region replication · Caddy/TLS volumes (regenerable) ·
backup of secrets or `.env` (they must be re-derivable, not copied) · audit-trail exports · **any copy of
staging** · long-term archival beyond the 12 monthly copies · runner-side image caching of the set.

## 10. How the first run will be judged

Phase 1 is not "done" when the YAML exists. It is done when the `selftest` job has run green in CI — create,
verify, check, zstd, age, decrypt, verify — and its step summary shows the artifact size and the table and row
counts coming out of the migration seed. **That happened on 2026-11-29** (run 46266075179, `mode=selftest`,
with the real job skipped because `BACKUP_ENABLED` is unset).

The real schedule stays off until **the first real contract with client data in production**, and it does not
turn on by itself on that day either: it turns on when decisions 1–3 above are taken and the interim cover is
replaced. Until then the monthly export and Supabase's native daily backups (decision 6) are the answer, and
this page is what stops anyone from claiming otherwise.
