# Phase 6.05F.3 - Publication artifact storage

## Scope

Stage an isolated generation-specific file storage primitive.

No endpoint or background worker is wired. No authorization is granted.
Existing draft consent records remain synthetic evidence only.
Existing photo storage and API contracts remain unchanged.

## Artifact identity

Each publication artifact is scoped to a report ID and generation ID.

Path:
publications/{reportId:N}.{generationId:N}.jpg

Empty identifiers are rejected. No client-supplied path is accepted.
Existing generation files cannot be overwritten.
Temporary files are staged in the same directory before final placement.

## Future authorization protocol

An approved publication record must bind:

- Report and authenticated owner.
- Controller and approved document evidence.
- Processing purpose and authoritative grant revision.
- Unique, immutable publication generation.
- Exact artifact hash and publication state.

A missing revocation marker never constitutes authorization.

Generation identifiers must never be reused, including after cleanup.

## Future revocation protocol

Approved withdrawal and publication invalidation must commit together
with a durable generation-specific cleanup marker.

Every shared read must check authoritative publication state.

Cleanup must target only the revoked generation and record completion
only after verified removal. Failed cleanup must remain retryable.

No regrant may automatically restore an old publication.

## Limitations

This primitive checks size and JPEG markers, not complete JPEG validity.
Its future caller must supply validated, sanitized artifact bytes.

Filesystem placement is not a database transaction or a power-loss
durability guarantee.

Crash recovery, orphan cleanup, multi-process authorization races,
filesystem permissions, retention, backups and in-flight downloads
require separate work.

No legacy artifact is migrated, published or deleted in this phase.
No approved legal authorization mechanism is activated.