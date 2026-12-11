# Phase 6.05F.4 - Generation-scoped cleanup

## Implemented scope

A cleanup primitive consumes an existing committed
PrivacyPhotoRevocation marker and targets only its exact
report and generation artifact.

No endpoint, scheduled worker or dependency injection
registration is added.

The primitive does not create publication authorization,
record approved consent, or authorize shared reads.

## Safety contract

- Missing marker: no deletion.
- Completed marker: no further deletion.
- Never target legacy shared files, drafts or original photos.
- Reject caller transactions and unexpected artifact types.
- Missing or inaccessible storage directory leaves cleanup pending.
- Verify artifact absence before recording completion.
- Use conditional database update for pending completion.
- Preserve the durable revocation marker after cleanup.
- Failed database completion can be retried after file deletion.

## Preconditions for future activation

The publication protocol must allocate immutable generation
identifiers, permanently prevent reuse and forbid artifact
creation after revocation.

Every shared read must independently verify authoritative
publication state and approved authorization.

Use a fresh context and a trusted, application-controlled
filesystem root. This primitive is not a defense against
host-level filesystem tampering.

Multi-instance concurrency, late writers, storage durability,
worker scheduling, crash recovery, orphan reconciliation,
retention, backups and in-flight reads remain separate gates.

No migration is introduced or applied in this step.
No legacy publication is migrated or removed.