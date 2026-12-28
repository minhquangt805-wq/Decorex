> **Historical Wave 3 snapshot, not current release approval.** See [independent verification in progress](DOT_ACCEPTANCE_STATUS.md) for actual reruns, current producer gaps and gate status.

# Core Verified Handover — Persistent Audit & Wave 1–3 Status

- **updated_at_vn:** `2026-12-28T09:26:00+07:00`
- **worktree_path:** `<WORKTREE_ROOT>/Decorex-Core-Verified`
- **branch:** `feat/core-verified-handover`
- **baseline_commit:** `593f95f`
- **wave1_commits:** `fa27c1d` (W1-A), `35781c3` (W1-B), `0a0a8d5` (W1-C), `84429a1` (Wave 1 Docs/OpenAPI)
- **wave2_commits:** `b5b3edd` (W2-A), `0d013c5` (W2-B), `f5f7e54` (W2-C), `0752977` (W2-D), `43a3885` (Wave 2 Docs/Sanitize)
- **wave3_commits:**
  - `0e9fdb8` (`Cluster W3-A`): O-S03 exact-amount (`== lateRemaining`) + trustworthy normalized effective transfer timestamp (`< deadlineUtc`, fail-closed when missing/ambiguous) + conflicting provider transaction ID quarantine (`409 CONFLICTING_TRANSACTION_PAYLOAD`).
  - `7123cd8` (`Cluster W3-B`): Migration `016_Wave3_DurableDispatchOutboxJobCursorAndIndexes`, 3-phase durable parcel-level dispatch intent (`ClientParcelReference`, `DispatchIntentState`), `POST /api/v1/shipments/{shipmentId}/reconcile-dispatch`, independent `ExternalSimulatorStore` + `FailShippingAfterExternalAccept`, cancel guard during `PendingExternal`/`UnknownExternal`, external shipping quote moved outside `9042001` lock, `PublishedLegalPolicies` snapshot.
  - `578c085` (`Cluster W3-C`): Atomic PostgreSQL `FOR UPDATE SKIP LOCKED` outbox lease/fencing + pre-send active/consent/email checks + ambiguous external SMTP tracking + redacted diagnostics; durable `ScheduledJobStates` multi-period cutoff cursor/replay (`J09`/`J10`/`J11`), per-period advisory lock, `J06`/`J07`/`J14`, and per-job worker isolation.
  - `6e7f12c` (`Cluster W3-D`): Linearized SignalR handshake↔revoke post-join recheck (verified via synchronized test hook) + explicit `ProductionSafetyGuard` cross-instance SignalR topology guard.
  - `e404ba0` (`Cluster W3-E`): Critical EF Core `_db.ChangeTracker.Clear()` after `9042001` lock in `PlaceOrderAsync`, bounded SQL `GetSellerUnifiedInboxAsync`, `GetAnalyticsSummaryAsync` `- CommittedQty`, Production closed-period maintenance guard, repeated 4-way barrier concurrency races, cross-DB restore & external ledger reconciliation + media manifest drill, `E2E-15` media-only review moderation avg, `J14` orphan cleanup, and `E2E-24` read-only AI prompt-injection test.
- **phase:** `WAVE_3_COMPLETE_STOPPED_FOR_DOT_GATE_CORE_RERUN`
- **pushed_or_deployed:** `false`
- **tests_passed:** `69/69 PASS` (`decorex_test` / `decorex_empty_test` / `decorex_restore_drill`, `24s`, `0` warnings, `0` errors, `0` NuGet CVEs; `decorex_ui_preview` & preview `5087` untouched)
- **openapi_v1_worktree:** `160` paths / `202` schemas · SHA-256 `783dfd63dcad38384a6021c3344711c2f61609816a7bdb54fd82719ac70e89dd`
- **doc_secret_and_path_hygiene:** Verified `0` raw passwords and `0` local home paths in working `docs/` (historical pre-`43a3885` dev password literal preserved without history rewrite and reported transparently).
- **audit_register:** `docs/WAVE3_INDEPENDENT_AUDIT_REGISTER.md` (maps all 141 FR/CORE/E2E/N/J + 9 NFR + 16 S-A + 20 X + 37 G + PRB backlog).
- **next_step:** STOPPED at final Wave 3 Gate Core report; awaiting Dot's independent verification & rerun before any push/merge.
