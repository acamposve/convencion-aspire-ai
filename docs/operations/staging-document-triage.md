# Staging document triage — keep or purge (#140)

**Status:** rule applied on staging on 2026-11-29 — the inventory was read (§2.1), two documents were
purged (§2.2) and two were kept with their justification recorded (§2.3).

This page turns the acceptance criterion of
[#140](https://github.com/acamposve/convencion-aspire-ai/issues/140) — "no client contract and no personal
data in staging" — into a decision that does not depend on who reads the table. The applicable policy is
[runbook §8.1](runbook.md#81-what-may-be-uploaded-to-staging).

## 1. Decision rule

Evaluated **in order**. The first row that applies decides; nothing below it is considered.

| # | Condition on the `platform.document` row | Class | Action |
|---|---|---|---|
| 1 | Client material, personal data, signed annex or anything confidential | **Prohibited** | **Purge** and record in #140 what was removed (never the content itself) |
| 2 | `company_id` of the release-gate tenant (`Smoke release gate`) or `uploaded_by` of a `smoke-*@staging.invalid` account | Gate leftover | **Purge**: teardown should have removed it; a survivor means the gate failed |
| 3 | `checksum_sha256` = `4b3d6e1943dbd1087a34632e89402f379413ed15771281c9595ccf8ff4ece88a` (repository fixture, `tests/fixtures/synthetic-contract.pdf`) | Synthetic fixture | **Keep** |
| 4 | Official public legislation (gazette, law, regulation, resolution) identifiable by edition or official URL | Public, allowed | **Keep only if it supports the client demo**; otherwise **purge** |
| 5 | Matches none of the above, or the checksum and provenance are unknown | Unknown | **Purge**. When in doubt, keep nothing |

Golden rule: keeping a document requires positive proof that it is synthetic or officially public. The
absence of a client signal is **not** proof that it is synthetic.

The `Reglamento Adultos Mayores Gaceta 7090 2026.pdf` file falls under row 4: it is a public gazette, not a
contract, so it is **not an incident**, but its permanence depends on whether the client will use it in the
session. If not, it is purged like any other document that adds nothing.

## 2. Inventory: the query to run

Run it with a role that can read `auth.users` (service role / `postgres`); if that is unavailable, drop that
column and the `left join`:

```sql
select d.id,
       d.file_name,
       d.size_bytes,
       d.uploaded_at,
       d.deleted_at,
       d.extraction_status,
       d.checksum_sha256,
       c.name  as company,
       u.email as uploaded_by_email
from platform.document d
left join app.company  c on c.id = d.company_id
left join auth.users   u on u.id = d.uploaded_by
order by d.uploaded_at;
```

Every returned row is classified with the table in §1. The deciding columns are not the file name — a file
can be named like a fixture and not be one — but `checksum_sha256` and `company`.

### 2.1 Inventory read on 2026-11-29

`Empresa Demo` was the only tenant with documents left (the exercise tenants were purged with #133 and the
release gate's tenant is empty between runs). Four rows, all uploaded by the developing account
`alexcamposve@gmail.com`, none by the client:

| File | Bytes | Text chars | Clauses | Uploaded | Content signal (no text quoted) | Rule | Action |
|---|---|---|---|---|---|---|---|
| `apgetpdfdatoscita_impl.pdf` | 27,020 | 470 | 0 | 2026-10-31 | a citizen's appointment receipt ("Comprobante de Reserva · Consulta de trámites") with a personal name | 1 — personal data | **Purged** |
| `petroleo-2017-2019.pdf` | 1,623,387 | 521,645 | 0 | 2026-10-31 | a third party's collective agreement (PDVSA Petróleo, 2017-2019) | 4/5 — not a gazette, not ours | **Purged** by PO decision |
| `convencion-colectiva-de-la-construccion-2023-GOE-6.752.pdf` | 3,288,265 | 127,906 | 0 | 2026-10-31 | Gaceta Oficial N° 6.752 Extraordinario | 4 — official public | **Kept** (see §2.3) |
| `Reglamento Adultos Mayores Gaceta 7090 2026.pdf` | 1,587,605 | 58,253 | 0 | 2026-11-22 | Gaceta Oficial Nº 7.090 Extraordinario | 4 — official public | **Kept** (see §2.3) |

### 2.2 What was purged, and how

Both objects were deleted through the storage service API and their rows in one transaction: the document
row, its `document_text`, `extracted_clause`, `clause_classification` and, had they existed, its runs and
attempts. This is level 2 (§3) applied to two specific documents rather than to a whole tenant, because
level 1 leaves the extracted text of a personal-data document in the database — invisible through the API,
but still stored, which is not what "purge" means for row 1.

Verified afterwards: `platform.document` and `platform.document_text` hold no row for either id; the bucket
no longer has either object; `Empresa Demo` keeps its other two documents; companies, accounts and the 269
`platform.audit_entry` rows were untouched.

Honest limit: the purge ran as SQL against the database, so it wrote **no** `audit_entry` rows — the record
of who purged what is this page, not the audit trail. A purge driven from the API would leave one.

### 2.3 How the kept rows are justified

Both are official gazettes (rule 4) and they are the material the demo uses to show a statute/article
comparison, so they stay while the client session needs them:

| File | SHA-256 (first 12) | Storage path (prefix) |
|---|---|---|
| `convencion-colectiva-de-la-construccion-2023-GOE-6.752.pdf` | `15c8ea3a9381` | `5c47b610badc46f4b4077e5f25d8df59/2026/10/607116bdb378456096659c121c5e0f85.pdf` |
| `Reglamento Adultos Mayores Gaceta 7090 2026.pdf` | `418ed5fcb670` | `5c47b610badc46f4b4077e5f25d8df59/2026/11/829ee1bb191a4f1da53c8d81edd8467d.pdf` |

When the demo no longer needs them they are purged under the same rule; nothing else in this page changes.

## 3. What "purge" means (two levels, not equivalent)

**Level 1 — recommended: `DELETE /documents/{id}`**

- Requires the `If-Match` header with the document's current `rowVersion`.
- Performs a *soft delete*: the row **stays** in `platform.document` with `deleted_at` set, the document
  disappears from every read (list, download, text), its active runs are cancelled, and the intent to delete
  the object is written to `platform.document_object_deletion`.
- The Storage object is removed by `DocumentDeletionSweeper`, which runs **in the API**, not the worker:
  deletion does not depend on the worker being enabled (by design, `Documents:DeletionIntervalSeconds`
  defaults to 60 s; `<= 0` disables it).

**Level 2 — release-gate tenant only: physical SQL delete**

- This is what `scripts/staging/smoke.sh teardown` does. It is not used on a real tenant's data:
  `platform.audit_entry` is append-only and its foreign keys are `ON DELETE SET NULL`, an `UPDATE` the
  trigger rejects, so a user with audit rows cannot be deleted.

Practical consequence for the acceptance criterion: **purging at level 1 satisfies "no client contract in
staging"** even though the count of 26 does not drop, because those rows become invisible. If the count
itself must drop, filter by `deleted_at is null` or use level 2.

## 4. Verification after purging

```sql
-- What the application still shows (what the client sees)
select count(*) filter (where deleted_at is null) as visible,
       count(*)                                as total_rows
from platform.document;

-- Objects whose Storage deletion is not confirmed yet
select state, count(*)
from platform.document_object_deletion
group by state;
```

A `Pending` count that does not fall within minutes means the sweeper is not completing: check
`Documents:DeletionIntervalSeconds` and the API log before calling the purge done. A purged document is
**not** purged while its object is still in the bucket.

## 5. Who cleans what, and when

| Who | What | When |
|---|---|---|
| The release smoke gate | Its own synthetic tenant, on every run | Every `mode=flows` dispatch |
| The operator | Any document matching rows 1, 2 or 5 | On detection, without waiting for #140 |
| The Product Owner | Decides on rows 4 (public, allowed) | Before the client session |

## 6. What this rule does not decide

- Whether public legislation may be uploaded in general or only during the trial session: that widens or
  narrows runbook §8.1 and is signed by the Product Owner.
- Automatic purge when a client leaves staging (still no dedicated trigger,
  [ai-security-acceptance §7](ai-security-acceptance.md)).
