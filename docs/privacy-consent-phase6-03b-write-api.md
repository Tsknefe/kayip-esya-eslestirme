# Phase 6.03B — synthetic draft write API

Development only, both PrivacyConsent:EnableDraftApi and PrivacyConsent:EnableDraftWrites explicitly true. No main merge, no production enablement, no processing authorization. Current draft v2 is separate from archived immutable v1. No real consent collection.

POST /api/v1/privacy/consents/{purpose:int}/grant: expectedRevision (0 if absent), documentVersion, documentSha256, confirmed=true.
POST /api/v1/privacy/consents/{purpose:int}/withdraw: expectedRevision. Withdrawal uses the previous grant's evidence and needs no confirmation of new documents.
Caller is derived from JWT, not payload. HTTP 409 for stale revisions/documents or competing revision insert. 503 for handled SQLite busy. Repeated current-state requests are no-op; stale retries require refresh. New event timestamps are server UTC. No mutation of prior events. Concurrent writes depend on database unique index and one atomic insert, not in-memory locks. Database race HTTP tests and PostgreSQL runtime tests still required. No feature gate or UI yet; withdrawal does not currently stop processing, and draft grants must not authorize it. No real user data allowed. Rate limiter shared with reads for now; revisit withdrawal availability before production.
