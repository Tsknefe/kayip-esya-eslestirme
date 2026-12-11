# Phase 7.06 - Photo and location capability UI

Authenticated, non-cached capability information reflects existing server
processing restrictions. It is not a grant and does not bypass endpoint checks.
Optional AI controls and upload prompts fail closed when unavailable.
Private upload and manual masking remain usable. Photo analysis denial is explicit.
Coordinate selection is disabled in restricted or unverified mode; text-only
reports and owner removal of existing coordinates remain possible.
Existing closed or hidden records expose removal in confirmed restricted mode.

Four Node tests cover capability parsing, restricted/malformed responses,
independent coordinate availability, and request failure/navigation cancellation.
Browser and WebView interaction, legacy preview and approved publication release
gates remain separate. No runtime activation or database migration is performed.
