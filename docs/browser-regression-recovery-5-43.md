# Phase 5.43 browser regression recovery

## Reproduced failures

The original browser tests ran from main commit
`a75c8fc90ba5c2438b1a0a57cfac3f8bce8454dd` with the matching API source.
Request tracing recorded methods, paths, and statuses without logging account
data, request bodies, or tokens.

| Test | Failing request | Root cause |
| --- | --- | --- |
| `test_moderation_visibility_and_audit_workflow` | `GET /api/v1/admin/student-application-decisions?offset=0&limit=20` → 404 | The synthetic API had no student-decision history route. |
| `test_role_change_is_logged` | `GET /api/v1/admin/student-application-decisions?offset=0&limit=20` → 404 | The same missing route prevented the audit view from rendering. |
| `test_role_boundaries_operational_flows_and_viewports` | `POST /api/v1/auth/register` → 503, expected 202 | The fixture did not set the Development draft-registration opt-in. Its legacy request body also omitted the mandatory legal acknowledgements and document identifiers. |

Both audit runs returned HTTP 200 from `GET /api/v1/admin/audit` and
`GET /api/v1/admin/visibility-audit`. The admin view fetches all three routes
together for bootstrap accounts. Once the history route was represented,
the role test also needed to locate the current **Hesap ve rol işlemleri**
table. Assertions for the audit contents remain in place.

## Fixture and security checks

- The synthetic history route requires bootstrap access, validates pagination,
  and returns only completed decisions with the six allowlisted audit fields.
  The browser checks approval and rejection, read-only presentation and the
  absence of applicant details in the audit table.
- Real API browser fixtures get the draft legal-document versions and hashes
  from `GET /api/v1/auth/registration-documents`. The test process opts in to
  draft registration in Development and sends both acknowledgements.
- Real HTTP checks cover missing acknowledgement, stale evidence, the shared
  registration quota and its `Retry-After` header, Development without opt-in,
  and Production with opt-in explicitly enabled. Production rejects both
  registration and legal-document routes under the draft policy.
- Decision history checks cover missing and corrupted JWTs, non-bootstrap
  roles including a stored Administrator, both manual approval attestations,
  completed-record pagination and allowlisted response fields.

The fixes are in test fixtures. The browser runs use synthetic accounts, generated
signing keys and isolated API processes and storage. Both real API fixtures wait
for their own Kestrel process to announce its loopback bind before sending any
requests. The admin fixture uses an ephemeral port. The portal fixture uses the
development port required by the existing portal CSP and fails if it is occupied.
