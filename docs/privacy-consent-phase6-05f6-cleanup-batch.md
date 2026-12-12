# Phase 6.05F.6 - Bounded cleanup batch and recovery

## Scope

Introduces a standalone bounded cleanup runner using independently
created database contexts and the existing durable cleanup primitive.

Only pending markers matching a revoked publication by report,
generation and revocation timestamp are selected.

Unbound or inconsistent markers are not processed automatically.

## Recovery

Expected filesystem and database failures leave pending records
available for retry. A rotating offset avoids repeatedly selecting
only the same failed entries in one sweep.

An absent artifact can be reconciled after an interrupted cleanup
when the trusted publication directory still exists.

Cancellation is propagated. Durable revocation markers are retained.

Ancestor directory and unexpected artifact type checks are strengthened.

## Database rehearsal evidence

The preceding phase verified SQLite migration 18 to 19 and PostgreSQL
migration 17 to 18, existing record preservation, PostgreSQL rollback,
commit, constraint behavior and idempotent migration reapplication.

## Verification scope

Four isolated SQLite file-backed tests exercise selection boundaries,
failure isolation, restart recovery and concurrent independent runners.

## Limitations

The batch is not registered as a hosted service or exposed over HTTP.
No automatic cleanup is activated against the running application.

Offset pagination is not a durable distributed cursor. Concurrent
changes can require another sweep.

Filesystem attribute checks are not race-free against hostile
host-level changes. Trusted storage remains required.

The completion timestamp represents the cleanup attempt time.
A failed or ambiguous database commit requires a fresh read.

Independent runner tests do not establish cross-process PostgreSQL
publication and withdrawal serialization.

Late writers, authoritative grant validation, actual artifact hash
verification, retention, backups and shared-read coordination remain
release gates. No real publication authorization is introduced.

No migration or existing database modification is required.

## Local regression

405/405 passed; 0 failed; 0 skipped. SDK 10.0.405.
