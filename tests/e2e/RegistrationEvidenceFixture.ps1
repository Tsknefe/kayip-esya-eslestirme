# Synthetic E2E fixtures only. Never call this helper for real registration.
function Add-TestRegistrationEvidence([string]$BaseUrl, [hashtable]$Body) {
    $uri = [uri]$BaseUrl
    if ($uri.Scheme -ne 'http' -or $uri.Host -ne '127.0.0.1' -or
        $uri.AbsolutePath -ne '/' -or $uri.Query -or $uri.Fragment -or $uri.UserInfo) {
        throw 'Registration fixture requires an isolated loopback API.'
    }
    if ($null -eq $Body) { throw 'Missing registration fixture.' }
    $documents = Invoke-RestMethod -Uri ($BaseUrl + '/api/v1/auth/registration-documents') -Method Get -TimeoutSec 15 -ErrorAction Stop
    if ($documents.isDraft -ne $true) { throw 'Expected synthetic draft documents.' }
    foreach ($document in @($documents.privacyNotice, $documents.terms)) {
        if (-not $document.version -or $document.sha256 -cnotmatch '^[a-f0-9]{64}$' -or -not $document.text) {
            throw 'Invalid draft registration documents.'
        }
    }
    $payload = $Body.Clone()
    $payload.privacyAcknowledged = $true
    $payload.termsAccepted = $true
    $payload.privacyNoticeVersion = $documents.privacyNotice.version
    $payload.privacyNoticeSha256 = $documents.privacyNotice.sha256
    $payload.termsVersion = $documents.terms.version
    $payload.termsSha256 = $documents.terms.sha256
    return $payload
}
