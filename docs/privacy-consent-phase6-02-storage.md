# Phase 6.02 — Storage checkpoint

This branch is intentionally not mergeable until EF Core has scaffolded and verified both provider migrations. No endpoint, permission gate, user-facing consent, or registration change is enabled. Purpose codes are technical candidates only, not a legal determination. No existing user is opted in.

- Separate historical PrivacyConsentEvents, with validated user, purpose, action, document version, SHA-256, UTC time and per-user/per-purpose revision.
- Unique revision prevents duplicate revision writes, but does not itself guarantee valid grant/withdraw transitions, consecutive revisions or concurrency safety. A later authenticated service must enforce those transactionally, using server time and a versioned document catalogue. No authorization service consumes these records yet.
- Withdrawal evidence must refer to the actual prior grant document. No grants can be inferred from RegistrationLegalAcceptances.
- Restrict foreign-key deletion to prevent accidental evidence loss; a documented retention/erasure process must reconcile this before account deletion is released. No indefinite retention policy is asserted.
- Migration generation is required for SQLite AppDbContext and PostgreSQL PostgresAppDbContext. Use existing design-time factories; do not run database update against the demonstration database. Review additive table/index/constraint-only Up operations, then use disposable database tests.
- Model tests are not evidence of API authorization or legal consent. No test has been executed in the agent environment. Existing presentation build and main are unchanged.
