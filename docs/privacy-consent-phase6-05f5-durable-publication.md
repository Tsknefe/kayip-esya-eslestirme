# Phase 6.05F.5 - Durable publication identity

## Implemented scope

A durable publication record binds a unique generation to
a report, owner, controller profile, masked-photo purpose,
evidence identifier, grant revision, document version,
document SHA-256 and artifact SHA-256.

The database retains revoked records and enforces a unique
current staged or published record per report.

Published is a reserved lifecycle state. No activation method,
HTTP route, authorization resolver or hosted worker is added.

The evidence identifier is a future authorization binding,
not proof of an approved grant. No synthetic consent ledger
foreign key or draft-to-approved conversion is introduced.

## Revocation

A dedicated context and explicit caller transaction are required.

The service checks report ownership and records a revoked
publication state plus the corresponding durable cleanup marker
within the same SaveChanges operation.

The caller must commit only after success and roll back on
failure or concurrency conflict.

The state is an optimistic concurrency token.

No filesystem mutation is performed by the transaction.
The existing cleanup primitive consumes committed markers later.

## Boundaries

The service validates report ownership but the database does
not yet enforce a composite report/owner relationship.

Generation reservation and tombstone checks are not a complete
multi-process publication/withdrawal serialization protocol.

The evidence identifier is not yet linked to an authoritative
approved-grant store. Staging is never permission to publish.

The artifact digest is stored, not independently verified here.

No automatic republication or real approved processing is enabled.

The cleanup primitive still requires trusted private storage.
Ancestor reparse points, late writers, crash recovery, provider
concurrency, retention, backups and in-flight reads remain open.

SQLite and PostgreSQL migration files are generated separately.
No existing database is upgraded by this development step.

## Tests

Seven isolated SQLite test cases cover validation, owner
isolation, existing revocation markers, current-record uniqueness,
generation reuse prevention, commit/rollback, idempotent
revocation and transaction requirements.

PostgreSQL runtime rehearsal is a subsequent verification gate.

## Local regression

401/401 passed; 0 failed; 0 skipped. SDK 10.0.405.
