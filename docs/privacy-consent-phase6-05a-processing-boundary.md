# Phase 6.05A — Processing path inventory and interim photo AI denial

Base: Phase 6.04B real browser smoke. The governance ADR prohibits treating draft evidence as real authorization. This commit adds a deny-only boundary, not an activation mechanism.

## Implemented

When either draft API flag or PrivacyConsent:RequireApprovedProcessing is explicitly true (or malformed), the learned photo model cannot receive images through LocalAiService. No consent event, including a synthetic grant, overrides the boundary. The three model entry points are guarded before reading/encoding image data in the adapter. PhotoEndpoints also rejects explicit recognition, brand focus, privacy scan and publish requests with HTTP 403 after existing authorization/validation checks and before model use. Upload remains available; optional auto-recognition reports the existing disabled status. Existing owner-only originals, deletion and share revocation remain available. The legacy preview with all flags absent or false retains existing behavior. This compatibility mode is not suitable for real personal-data operation; the eventual release gate must prevent bypass by configuration. Main and presentation unchanged.

## Remaining processing inventory

- PhotoEndpoints AnalyzeAsync (deterministic color), SimilarAsync (fingerprints source and candidate), ReportEndpoints HybridMatchesAsync and HybridMatchExplanationAsync: distinct visual processing purpose/legal basis must be defined; source and candidate owner checks, text-only fallback, no stale image evidence.
- PhotoEndpoints PrepareShareAsync and PreviewShareAsync are private preparation, PublishShareAsync includes mandatory model scan, GetSharedAsync reads a previously published file. Require owner-specific publication eligibility on publish AND read, bind publication to grant revision, handle withdrawal/regrant (no automatic republish), races and process-local PhotoShareService locks. Existing copies are not revoked by this commit.
- ReportEndpoints CreateAsync, UpdateMapLocationAsync and MapPinsAsync: map coordinates need grant-aware writes and reads, removal independent of grant; inspect ReportResponse and all search/index/event/admin projections for coordinate leaks and cache invalidation. Pickup location pins are different from user report coordinates.
- LocalAiService.ReplyAsync (text guidance), browser speech and external map tiles need separate processing inventory/legal basis; not covered by the new photo-only boundary.
- Approved controller profile, legally reviewed documents, synthetic/real ledger separation, processing authorization and revocation coordination are required before any actual permission can be granted. Need safe integration tests with fake model and synthetic data, HTTP checks, two-provider regression, and lifecycle/cleanup tests.

## Test status

Added five unit cases (four restricted configurations and explicit legacy false). Existing model tests verify legacy behavior. Authoring environment has not compiled or run tests. No migration, no actual data processing, no main merge. UI may report disabled or 403 until feature-specific messaging is added.
