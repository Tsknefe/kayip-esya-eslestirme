# Phase 6.03A — Draft read-only consent API

Development + explicit PrivacyConsent:EnableDraftApi=true is required at startup. No endpoints mapped in Production or Staging. The authenticated caller's identity is taken from the current principal and checked against Users. No-store on responses from the handlers; dedicated request rate limit.

GET /api/v1/privacy/consents/documents: synthetic purpose-specific text, version, SHA-256, isDraft and canRecord=false.
GET /api/v1/privacy/consents/: last recorded event per purpose, revision 0 and null action when absent. This is evidence, not authorization.
GET /api/v1/privacy/consents/{purpose:int}/history?beforeRevision=...: own history, descending revision, up to 50 entries and next cursor.

No mutation endpoint, no actual consent collection, no feature gates and no UI change yet. The documents are not legally approved. Purpose codes: 1 local photo analysis, 2 masked photo publication, 3 approximate location publication. Previously published document text must be retained by version. The later write API must validate exact document version/hash, user identity and expected revision and persist with race protection; withdrawal must refer to prior grant evidence. Test the HTTP auth and environment gates separately before progressing. Local demo and main unchanged. No tests executed by the authoring environment.
