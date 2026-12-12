# Phase 6.05F.1 — Transactional withdrawal rehearsal and durable publication plan

Phase 6.05E has a restricted-mode denial gate, not an approved legal authorization system. Do not infer permission or destructive cleanup from synthetic draft preferences. No change to draft HTTP routes or existing demo data.

## Implemented
- Transaction-required, owner-scoped coordinate cleanup primitive. Includes active, hidden and closed reports, clears both coordinates, leaves text, report state and unrelated owners untouched. Idempotent. No migration.
- Isolated SQLite tests combine the existing synthetic ledger write and cleanup in a single transaction, exercise commit and rollback, verify owner isolation and no coordinate resurrection on regrant. The draft evidence is used as a fixture only.
- The primitive is not wired to a real or draft endpoint. Real activation must explicitly authorize a withdrawal, use a dedicated transaction/context, and handle conflict/busy results, rollback and retry with authoritative revision. Tests do not demonstrate full production withdrawal.

## Next: durable photo revocation
File deletion cannot be atomically committed with an EF database transaction. Introduce database-backed publication authorization/evidence linked to the report, owner, controller profile, purpose and grant revision, with a monotonic publication generation. Withdrawal must invalidate active publication records and enqueue durable cleanup in the same transaction as the approved event. Every shared read checks the authoritative current generation before file access. Unbound legacy files fail closed in real mode. The worker deletes only the revoked generation, retries failures without reopening access, and records completion. A fresh grant is not a publish command. Old backups, caches and already delivered bytes need separate handling. File gates currently process-local; multi-instance races require database coordination and generation-specific filenames. Do not claim file removal until confirmed.

## Release conditions
- Explicitly approved controller/document evidence and synthetic/real separation precede wiring into production.
- Test rollback, conflicting withdrawals, regrant/no republication, missing files, failed deletion, restart, concurrent publish and multi-provider behavior.
- Coordinate writes and shared reads must use the same approved authorization rules; a legacy flag rollback is not safe for real data.
- No main merge, database migration, real data deletion or production deployment in this step.
