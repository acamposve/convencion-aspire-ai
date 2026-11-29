# Pending owner sign-offs and decisions

**Purpose:** the engineering work behind these items is done, or was deliberately stopped at the point
where the next step is a choice, not an implementation. Each needs an explicit Product Owner decision
before the system may be treated as releasable. None can be satisfied by code that guesses the answer.

*Status as of 2026-11-29.*

## 1. Release and acceptance sign-offs

| # | Item | What is needed | Evidence to decide on | Blocks |
|---|---|---|---|---|
| 1 | **P2-005 capacity statement** | Ratify, amend or reject the proposed initial benchmark targets and the measured baseline | [capacity report](p2-005-capacity.md) · [task record](../tasks/P2-005-benchmark.md) · two independent runs on 2026-11-22 | Any capacity or 10,000-documents/month claim in a release note |
| 2 | **P1-006 AI quality gate and provider terms** | Approve a representative, human-annotated corpus; sign off the [36-clause verification worksheet](../quality/review/synthetic-v3-candidate.verification.json); accept or change the proposed thresholds; approve the Azure/Mistral terms and the synthetic-only policy | [P1-006 plan](../tasks/P1-006-ai-quality-validation.md) · [verification report](../quality/review/synthetic-v3-candidate.verification.md) · [evaluation framework](../quality/F06-implementation-report.md) · [AI evaluation](ai-evaluation.md) · [synthetic baseline](../quality/results/baseline-v2.report.md) · [security acceptance](ai-security-acceptance.md) | Enabling the worker for real contracts; the pilot (#52) |
| 3 | **P1-007 backup policy** | ~~Choose backup frequency and retention, managed PITR, storage backup and the RTO to rehearse~~ **decided 2026-11-29** — route (a), daily, 30 + 12 monthly, 1-hour RTO target; see the note below and §3 | [P1-007 record](../tasks/P1-007-backup-restore.md) · [backup runbook](p1-007-backup-restore.md) · [restore drill](restore-drill.md) | ~~T19 restore drill~~; a production release |
| 4 | **P1-009 SLO thresholds** | Set the queue-age and worker-heartbeat thresholds, the latency percentile, and who receives the alert | [P1-009 record](../tasks/P1-009-observability.md) · [observability runbook](p1-009-observability.md) | Alerting; any availability claim |
| 5 | **#47 staging drill** | Authorise the two-tenant staging exercise and the kill-switch drill | [staging AI runbook](staging-ai-runbook.md) · [isolation matrix](../security/p1-008-tenant-isolation-matrix.md) · issue #47 | Closing the live evidence for real contracts |

**Item 3 (P1-007 backup policy) — decided 2026-11-29, re-sequenced the same day (option 3).** The target
policy stands exactly as signed: **30 daily copies + 12 monthly**, external S3-compatible destination, `age`
encryption before the artifact leaves the runner, **RTO target 1 hour**, **RPO up to 24 h** and no PITR
(revisited only if an SLA demands a shorter RPO). T19 AC1 closes on the measured local baseline (35.74 s,
[restore drill](restore-drill.md)), and a drill against a Supabase target remains a condition for any release
note that quotes a recovery time.

What changed is **when** it is automated. The trigger for turning the daily schedule on and building Phases
2–5 is **the first real contract with client data in production** — not a date, and not the mere existence of
the workflow. Until that day the interim cover is:

- **Supabase native daily backups.** They require the project to be on the **Pro plan**, which must be
  confirmed in the dashboard **before go-live**: on Free there are none. On Pro they keep **7 days**, they are
  physical and **not downloadable**, they are deleted with the project, and they **do not include Storage
  objects**. That is why they are interim cover and not the policy.
- **A monthly encrypted export** to the external bucket, run by `workflow_dispatch` or by hand with the
  Phase 1 pipeline already proven in CI.

Recorded so it is not re-litigated: native alone cannot satisfy 30 + 12 monthly or an off-provider copy, and
it leaves the document objects — the asset that matters — unprotected in every plan.

## 2. Policy decisions

| # | Item | What is needed | Evidence |
|---|---|---|---|
| 6 | **P1-005 budget policy** | Who creates `platform.ai_budget` rows and through what surface (API, administration screen, SQL runbook); the monthly limit; the overspend rule for an in-flight run; the alert threshold | [P1-005](../tasks/P1-005-cost-metering.md) · [ADR-029](../architecture/decisions.md#adr-029--ai-costs-are-metered-per-invocation-and-budgets-are-shadow-by-default-opt-in-enforced-p1-005) |
| 7 | **F-08-1 `company.read_all` scope** | Split aggregate oversight from raw-content access (for example an audited `support.access`), or accept the current behaviour for platform administrators | [isolation matrix, findings](../security/p1-008-tenant-isolation-matrix.md) |
| 8 | **Credential rotation schedule** | ~~Accept, shorten or replace the proposed intervals~~ **decided 2026-11-29** — see §3 | [operations runbook §7](runbook.md#7-credential-rotation-schedule) |
| 9 | **Release smoke gate authorization** | Authorize the mutating `flows` stage on staging: it creates, publishes and then deletes synthetic data in a dedicated tenant with the `smoke_tester` role, leaves a short public window for the published synthetic agreement, and makes one Document Intelligence call per run. Decide whether the gate must run after every deploy or only at release time | [smoke test](smoke-test.md) · [workflow](../../.github/workflows/staging-smoke.yml) | Using the gate as a release condition |

## 3. Already decided (for context)

| Decision | Outcome |
|---|---|
| Staging host and address | DigitalOcean droplet at `https://138-197-15-40.sslip.io` — Caddy terminates TLS, port 80 redirects |
| Worker default | `Worker__Enabled=false`; enabled only in scoped, allowlisted windows with a deadline and a watchdog |
| Supabase | provisioned — Auth, PostgreSQL (session pooler) and a private Storage bucket |
| Legacy credentials | infrastructure decommissioned; rotation not applicable |
| **Credential rotation schedule** (item 8, decided 2026-11-29) | The [runbook §7](runbook.md#7-credential-rotation-schedule) baseline is ratified as proposed: **90 days and on any personnel change**, new credential before old, and a rotation is complete only when its verification column passed. Rotations and their evidence are recorded in a private operations log **outside this repository**. **Nothing has been rotated** — the decision schedules the rotations, it does not perform them |
| **Host trust boundary in staging** (decided 2026-11-29, closes #89) | Accepted **explicitly** rather than hardened: the `deploy` account owns `/opt/convenciones`, `.env`, the compose file and `/home/deploy/.ssh/authorized_keys` (verified 2026-11-29), so the account that deploys owns what it deploys. Grounds: one operator and no other interactive user on the host; the deploy key is a GitHub secret rotated every 90 days or on personnel change; the host holds no client data; and there is no production to reach. **Precondition to revisit: before the first real contract lands in production.** The evidence and the limits of what monitoring covers are in [runbook §11](runbook.md#11-host-trust-boundary-and-the-risk-accepted-on-it) |
| **Backup policy** (item 3, decided 2026-11-29, **re-sequenced** same day) | Target unchanged: **30 daily + 12 monthly**, external S3-compatible destination, `age`-encrypted, **RTO 1 h target**, **RPO up to 24 h**, no PITR. The daily schedule and Phases 2–5 start at **the first real contract with client data in production**. Until then: Supabase native daily (**Pro plan required — confirm before go-live**; 7 days, no Storage, not downloadable) plus a **monthly encrypted export** to the bucket by dispatch or by hand with the Phase 1 pipeline |

## 4. Recording a decision

Write the decision in the item's task record (or the ADR it points to) with the date, the actor and the
chosen option, then update the status here and in [the task index](../tasks/README.md). An item is done
when the decision exists, not when the implementation does.
