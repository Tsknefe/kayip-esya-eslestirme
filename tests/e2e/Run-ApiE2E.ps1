# Kayip Esya - automated API end-to-end smoke tests.
# Windows PowerShell 5.1 / PowerShell 7; .NET 10. No extra NuGet packages.
# Uses a disposable SQLite database. Does not alter the project's real database.
param(
    [string]$RepoRoot = (Join-Path $env:USERPROFILE 'Desktop\kayip-esya-eslestirme')
)

$ErrorActionPreference = 'Stop'
$script:checks = 0
$script:appProcess = $null
$script:testSucceeded = $false
$script:tempDirectory = Join-Path ([IO.Path]::GetTempPath()) ('KayipEsya-E2E-' + [Guid]::NewGuid().ToString('N'))
$oldConnection = [Environment]::GetEnvironmentVariable('ConnectionStrings__Default', 'Process')
$oldAspEnv = [Environment]::GetEnvironmentVariable('ASPNETCORE_ENVIRONMENT', 'Process')
$oldDotnetEnv = [Environment]::GetEnvironmentVariable('DOTNET_ENVIRONMENT', 'Process')
$oldJwtSecret = [Environment]::GetEnvironmentVariable('Jwt__Secret', 'Process')
# Always isolate the child test API from a developer's live PostgreSQL / workers.
$script:extraEnv = @{}
foreach ($name in @('Database__Provider','Redis__Enabled','RabbitMq__Enabled',
    'Elasticsearch__Enabled','Observability__Enabled','PhotoStorage__Root',
    'LocalAi__Enabled','LocalAi__BaseUrl')) {
    $script:extraEnv[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
}


function Check([string]$Label, [bool]$Condition) {
    if (-not $Condition) { throw "TEST FAILED: $Label" }
    $script:checks++
    Write-Host ('  [OK] ' + $Label) -ForegroundColor Green
}

function Send-Api([string]$Method, [string]$Path, [object]$Payload = $null, [string]$Token = '') {
    $headers = @{}
    if ($Token) { $headers['Authorization'] = 'Bearer ' + $Token }
    $request = @{
        Uri = $script:baseUrl + $Path
        Method = $Method
        Headers = $headers
        UseBasicParsing = $true
        TimeoutSec = 15
        ErrorAction = 'Stop'
    }
    if ($null -ne $Payload) {
        # Windows PowerShell 5.1 may encode a string request body as ANSI.
        # Always send JSON bytes as UTF-8 (including Turkish letters).
        $request['ContentType'] = 'application/json; charset=utf-8'
        $json = ConvertTo-Json -InputObject $Payload -Depth 8 -Compress
        $request['Body'] = [System.Text.UTF8Encoding]::new($false).GetBytes($json)
    }
    try {
        $response = Invoke-WebRequest @request
        $data = $null
        if ($response.Content) { $data = ConvertFrom-Json -InputObject $response.Content }
        return [pscustomobject]@{ Status = [int]$response.StatusCode; Data = $data }
    }
    catch {
        # Windows PowerShell 5.1 represents 4xx/5xx as WebException.
        $webResponse = $_.Exception.Response
        if ($null -eq $webResponse) { throw }
        $errorBody = ''
        try {
            $stream = $webResponse.GetResponseStream()
            if ($null -ne $stream) {
                $reader = New-Object System.IO.StreamReader($stream)
                try { $errorBody = $reader.ReadToEnd() }
                finally { $reader.Dispose() }
            }
        } catch { }
        return [pscustomobject]@{
            Status = [int]$webResponse.StatusCode
            Data = $null
            ErrorBody = $errorBody
        }
    }
}

function Expect-Status([string]$Label, [object]$Response, [int]$Expected) {
    if ($Response.Status -ne $Expected) {
        throw ("TEST FAILED: $Label (expected HTTP $Expected, got HTTP $($Response.Status)). " +
            $(if ($Response.ErrorBody) { "API response: $($Response.ErrorBody)" } else { '' }))
    }
    Check "$Label (HTTP $Expected)" $true
}

function Register-And-Login([string]$Email, [string]$DisplayName) {
    $register = Send-Api 'POST' '/api/v1/auth/register' @{
        email = $Email; displayName = $DisplayName; password = 'Demo123456!'
    }
    Expect-Status "Register $DisplayName" $register 201
    $login = Send-Api 'POST' '/api/v1/auth/token' @{
        email = $Email; password = 'Demo123456!'
    }
    Expect-Status "Login $DisplayName" $login 200
    Check "JWT $DisplayName" (-not [string]::IsNullOrWhiteSpace($login.Data.accessToken))
    return [string]$login.Data.accessToken
}

function Make-Report([string]$Kind, [string]$Token, [string]$Title) {
    $now = [DateTimeOffset]::UtcNow.AddMinutes(-20).ToString('o')
    $result = Send-Api 'POST' '/api/v1/reports/' @{
        reportType = $Kind
        category = 'Kulaklik'
        title = $Title
        description = 'Test kaydi, gercek esya degil'
        color = 'Siyah'
        brand = 'Sony'
        locationText = 'Kutuphane A Blok'
        occurredAt = $now
    } $Token
    Expect-Status "Create $Kind report" $result 201
    Check "Report ID $Kind" (-not [string]::IsNullOrWhiteSpace($result.Data.id))
    return [string]$result.Data.id
}

try {
    $RepoRoot = [IO.Path]::GetFullPath($RepoRoot)
    $projectDir = Join-Path $RepoRoot 'src\KayipEsya.Api'
    $slnx = Join-Path $RepoRoot 'KayipEsya.slnx'
    $apiDll = Join-Path $projectDir 'bin\Debug\net10.0\KayipEsya.Api.dll'
    if (-not (Test-Path $slnx)) { throw "Solution file not found: $slnx" }

    New-Item -ItemType Directory -Path $script:tempDirectory -Force | Out-Null
    $databaseFile = Join-Path $script:tempDirectory 'e2e.db'
    $stdout = Join-Path $script:tempDirectory 'api.stdout.log'
    $stderr = Join-Path $script:tempDirectory 'api.stderr.log'

    Write-Host '1) Building the solution...' -ForegroundColor Cyan
    & dotnet build $slnx --configuration Debug --nologo -v:q
    if ($LASTEXITCODE -ne 0) { throw 'Build failed. Tests did not start.' }
    if (-not (Test-Path $apiDll)) { throw "API assembly not found: $apiDll" }
    Write-Host '1b) Running the existing .NET unit tests...' -ForegroundColor Cyan
    & dotnet test --solution $slnx --no-build
    if ($LASTEXITCODE -ne 0) { throw 'Existing unit tests failed.' }

    # Select a free loopback port; keep existing running APIs untouched.
    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $port = $listener.LocalEndpoint.Port
    $listener.Stop()
    $script:baseUrl = "http://127.0.0.1:$port"

    # Only the launched child process inherits the temporary database settings.
    $env:ConnectionStrings__Default = 'Data Source=' + $databaseFile
    $env:Database__Provider = 'Sqlite'
    $env:Redis__Enabled = 'false'
    $env:RabbitMq__Enabled = 'false'
    $env:Elasticsearch__Enabled = 'false'
    $env:Observability__Enabled = 'false'
    $env:LocalAi__Enabled = 'false'
    $env:PhotoStorage__Root = Join-Path $script:tempDirectory 'photos'
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $env:DOTNET_ENVIRONMENT = 'Development'
    # Create an ephemeral JWT signing secret only for the E2E child process.
    $randomKey = New-Object byte[] 48
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($randomKey) } finally { $rng.Dispose() }
    $env:Jwt__Secret = [Convert]::ToBase64String($randomKey)

    Write-Host '2) Starting a separate API with a temporary SQLite database...' -ForegroundColor Cyan
    $dotnetExe = (Get-Command dotnet -ErrorAction Stop).Source
    $arguments = '"' + $apiDll + '" --urls ' + $script:baseUrl
    $script:appProcess = Start-Process -FilePath $dotnetExe -ArgumentList $arguments `
        -WorkingDirectory $projectDir -PassThru -WindowStyle Hidden `
        -RedirectStandardOutput $stdout -RedirectStandardError $stderr

    # Do not leave modified environment variables in Visual Studio's terminal.
    [Environment]::SetEnvironmentVariable('ConnectionStrings__Default', $oldConnection, 'Process')
    [Environment]::SetEnvironmentVariable('ASPNETCORE_ENVIRONMENT', $oldAspEnv, 'Process')
    [Environment]::SetEnvironmentVariable('DOTNET_ENVIRONMENT', $oldDotnetEnv, 'Process')
    [Environment]::SetEnvironmentVariable('Jwt__Secret', $oldJwtSecret, 'Process')
    foreach ($name in $script:extraEnv.Keys) {
        [Environment]::SetEnvironmentVariable($name, $script:extraEnv[$name], 'Process')
    }

    $ready = $false
    for ($attempt = 0; $attempt -lt 50; $attempt++) {
        if ($script:appProcess.HasExited) { break }
        try {
            $health = Invoke-WebRequest -Uri ($script:baseUrl + '/health') -UseBasicParsing -TimeoutSec 2 -ErrorAction Stop
            if ($health.StatusCode -eq 200 -and $health.Content -match 'kayip-esya-api') {
                $ready = $true
                break
            }
        } catch { }
        Start-Sleep -Milliseconds 300
    }
    if (-not $ready) { throw ('API did not start. See logs in ' + $script:tempDirectory) }
    Check 'Temporary API /health' $ready
    Check 'Temporary SQLite database was created' (Test-Path $databaseFile)

    Write-Host '3) Running real HTTP end-to-end scenarios...' -ForegroundColor Cyan
    $unauthorized = Send-Api 'GET' '/api/v1/claims/mine'
    Expect-Status 'Anonymous claims access is blocked' $unauthorized 401

    $suffix = [Guid]::NewGuid().ToString('N').Substring(0, 12)
    $a = Register-And-Login "lost-$suffix@example.com" 'LostOwner'
    $b = Register-And-Login "found-$suffix@example.com" 'FoundOwner'
    $c = Register-And-Login "stranger-$suffix@example.com" 'Stranger'

    # Admin API: unauthenticated and regular accounts must never see global data.
    $noAdminToken = Send-Api 'GET' '/api/v1/admin/summary'
    Expect-Status 'Anonymous admin dashboard is blocked' $noAdminToken 401
    $notAnAdmin = Send-Api 'GET' '/api/v1/admin/summary' $null $a
    Expect-Status 'Regular user cannot view admin dashboard' $notAnAdmin 403
    $privateUserList = Send-Api 'GET' '/api/v1/admin/users' $null $b
    Expect-Status 'Regular user cannot enumerate admin user list' $privateUserList 403
    $privateReportList = Send-Api 'GET' '/api/v1/admin/reports' $null $c
    Expect-Status 'Regular user cannot enumerate all reports' $privateReportList 403
    $privateClaimList = Send-Api 'GET' '/api/v1/admin/claims' $null $a
    Expect-Status 'Regular user cannot enumerate all claims' $privateClaimList 403

    # Privacy preflight must require authentication and never disclose raw findings.
    $privacyAnon = Send-Api 'POST' '/api/v1/assistant/privacy-check' @{
        title = 'Kulaklik'; description = 'Bana mail at'; locationText = 'Kutuphane'
    }
    Expect-Status 'Anonymous privacy preflight denied' $privacyAnon 401

    $privacyReview = Send-Api 'POST' '/api/v1/assistant/privacy-check' @{
        title = 'Kulaklik'; description = 'ada.ornek@example.com'; locationText = 'Kutuphane'
    } $a
    Expect-Status 'Privacy preflight accepts authorized user' $privacyReview 200
    Check 'Privacy preflight flags email' ($privacyReview.Data.requiresReview -eq $true)
    Check 'Privacy preflight never echoes email' (
        ($privacyReview.Data | ConvertTo-Json -Depth 8) -notmatch 'ada.ornek@example.com'
    )

    $publicLeak = Send-Api 'POST' '/api/v1/reports/' @{
        reportType = 'Lost'; category = 'Elektronik'; title = 'Kayip kulaklik';
        description = 'Bana 0532 123 45 67 uzerinden ulasin'; color = 'Siyah';
        brand = 'Samsung'; locationText = 'Kutuphane';
        occurredAt = ([DateTimeOffset]::UtcNow.AddMinutes(-15).ToString('o'))
    } $a
    Expect-Status 'Public report with personal contact is rejected' $publicLeak 400
    Check 'Rejected report response omits raw phone' ($publicLeak.ErrorBody -notmatch '0532 123')
    $postRejectMine = Send-Api 'GET' '/api/v1/reports/mine' $null $a
    Expect-Status 'Own reports remain readable after rejected create' $postRejectMine 200
    Check 'Rejected personal-data report was not stored' (@($postRejectMine.Data).Count -eq 0)

    $lostId = Make-Report 'Lost' $a 'Siyah Sony kablosuz kulaklik'
    $explainUrl = "/api/v1/reports/$lostId/hybrid-match-explanation"
    $anonExplain = Send-Api 'GET' $explainUrl
    Expect-Status 'Anonymous cannot inspect matching explanation' $anonExplain 401
    $noFoundExplain = Send-Api 'GET' $explainUrl $null $a
    Expect-Status 'Owner gets aggregate no-opposite explanation' $noFoundExplain 200
    Check 'No opposite active report is explained without private preview' (
        $noFoundExplain.Data.code -eq 'no_opposite_reports' -and
        ($noFoundExplain.Data | ConvertTo-Json -Depth 6) -notmatch 'candidate|ownerId|email'
    )
    $foundId = Make-Report 'Found' $b 'Siyah Sony kablosuz kulaklik'
    $notOwnerExplain = Send-Api 'GET' $explainUrl $null $c
    Expect-Status 'Another user cannot explain someone else report' $notOwnerExplain 404
    $availableExplain = Send-Api 'GET' $explainUrl $null $a
    Expect-Status 'Owner can inspect matching explanation' $availableExplain 200
    Check 'Explanation detects at least one eligible match' (
        $availableExplain.Data.code -eq 'matches_available'
    )
    $badThresholdExplain = Send-Api 'GET' ($explainUrl + '?minScore=0.1') $null $a
    Expect-Status 'Explanation threshold cannot be reduced below privacy floor' $badThresholdExplain 400

    # Deterministic chatbot API: authenticated, no third-party AI provider.
    $guideNoAuth = Send-Api 'POST' '/api/v1/assistant/message' @{ text = 'bildirimlerim' }
    Expect-Status 'Anonymous assistant access is blocked' $guideNoAuth 401

    $guide = Send-Api 'POST' '/api/v1/assistant/message' @{ text = 'bildirimlerim' } $a
    Expect-Status 'Assistant replies with authorized report count' $guide 200
    Check 'Assistant intent is my_reports' ($guide.Data.intent -eq 'my_reports')
    Check 'Assistant has speech-ready text' ($guide.Data.spokenText -eq $guide.Data.reply)
    Check 'Assistant response includes report count' ($guide.Data.reply -match '1')

    $noAiAccess = Send-Api 'POST' '/api/v1/assistant/ai-message' @{
        text = 'Cuzdanimi kaybettim'
    }
    Expect-Status 'Anonymous AI assistant access is blocked' $noAiAccess 401
    $aiFallback = Send-Api 'POST' '/api/v1/assistant/ai-message' @{
        text = 'Kulakligimi kaybettim'
    } $a
    Expect-Status 'Optional AI assistant provides safe fallback' $aiFallback 200
    Check 'AI disabled falls back to rules with aiUsed=false' ($aiFallback.Data.aiUsed -eq $false)

    # Voice-to-draft: speech recognition occurs on the frontend; API parses text only.
    $draftNoAuth = Send-Api 'POST' '/api/v1/assistant/draft' @{
        text = 'Siyah Sony kulakligimi kutuphanede kaybettim'
    }
    Expect-Status 'Anonymous voice draft access is blocked' $draftNoAuth 401
    $draft = Send-Api 'POST' '/api/v1/assistant/draft' @{
        text = 'Siyah Sony kulaklığımı kütüphanede kaybettim'
    } $a
    Expect-Status 'Owner receives a speech-transcript draft' $draft 200
    Check 'Voice draft suggests lost report' ($draft.Data.reportType -eq 'Lost')
    Check 'Voice draft suggests headphone category' ($draft.Data.category -eq 'Kulaklık')
    Check 'Voice draft leaves date for user confirmation' (@($draft.Data.missingFields) -contains 'OccurredAt')

    # Multipart photo upload to a disposable private folder, not real user data.
    $png = [Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAABAAAAAQCAIAAACQkWg2AAAAKklEQVR4nGNkYPgvKvoaEzEwMLx+LYqJWJiZ/2JFDAwMWMVHNYxqGDoaAG4s+eCjPflPAAAAAElFTkSuQmCC')
    $boundary = '----KayipEsyaTest-' + [Guid]::NewGuid().ToString('N')
    $head = [Text.Encoding]::ASCII.GetBytes("--$boundary`r`nContent-Disposition: form-data; name=`"file`"; filename=`"test.png`"`r`nContent-Type: image/png`r`n`r`n")
    $tail = [Text.Encoding]::ASCII.GetBytes("`r`n--$boundary--`r`n")
    $photoBody = New-Object byte[] ($head.Length + $png.Length + $tail.Length)
    [Array]::Copy($head, 0, $photoBody, 0, $head.Length)
    [Array]::Copy($png, 0, $photoBody, $head.Length, $png.Length)
    [Array]::Copy($tail, 0, $photoBody, $head.Length + $png.Length, $tail.Length)
    $authA = @{ Authorization = 'Bearer ' + $a }
    # Step 33.10: secure correction of title and brand; no AI auto-writes.
    $editEndpoint = "/api/v1/reports/$lostId/identity"
    $unauthorizedIdentity = Send-Api 'PATCH' $editEndpoint @{
        title = 'Siyah JBL kablosuz kulaklik'; brand = 'JBL'
        expectedTitle = 'Siyah Sony kablosuz kulaklik'; expectedBrand = 'Sony'
    } $b
    Expect-Status 'Other user cannot edit title and brand' $unauthorizedIdentity 404

    $conflictingIdentity = Send-Api 'PATCH' $editEndpoint @{
        title = 'Siyah Samsung kablosuz kulaklik'; brand = 'JBL'
        expectedTitle = 'Siyah Sony kablosuz kulaklik'; expectedBrand = 'Sony'
    } $a
    Expect-Status 'Samsung title with JBL brand rejected' $conflictingIdentity 400

    $unsafeIdentity = Send-Api 'PATCH' $editEndpoint @{
        title = 'Siyah JBL kablosuz kulaklik'; brand = 'info@example.com'
        expectedTitle = 'Siyah Sony kablosuz kulaklik'; expectedBrand = 'Sony'
    } $a
    Expect-Status 'Sensitive contact in brand rejected' $unsafeIdentity 400
    Check 'Unsafe brand response contains no raw email' (
        $unsafeIdentity.ErrorBody -notmatch 'info@example.com'
    )

    $correctedIdentity = Send-Api 'PATCH' $editEndpoint @{
        title = 'Siyah JBL kablosuz kulaklik'; brand = 'JBL'
        expectedTitle = 'Siyah Sony kablosuz kulaklik'; expectedBrand = 'Sony'
    } $a
    Expect-Status 'Owner corrects both title and brand' $correctedIdentity 200
    Check 'Correction updates both fields atomically' (
        $correctedIdentity.Data.report.title -eq 'Siyah JBL kablosuz kulaklik' -and
        $correctedIdentity.Data.report.brand -eq 'JBL' -and
        $correctedIdentity.Data.brandConsistency.status -eq 'match'
    )

    $staleEdit = Send-Api 'PATCH' $editEndpoint @{
        title = 'Siyah Samsung kablosuz kulaklik'; brand = 'Samsung'
        expectedTitle = 'Siyah Sony kablosuz kulaklik'; expectedBrand = 'Sony'
    } $a
    Expect-Status 'Stale browser edit cannot overwrite newer values' $staleEdit 409

    $restoredIdentity = Send-Api 'PATCH' $editEndpoint @{
        title = 'Siyah Sony kablosuz kulaklik'; brand = 'Sony'
        expectedTitle = 'Siyah JBL kablosuz kulaklik'; expectedBrand = 'JBL'
    } $a
    Expect-Status 'Owner restores known test title and brand' $restoredIdentity 200

    $photoBase = "/api/v1/reports/$lostId/photo"
    try {
        $uploadResponse = Invoke-WebRequest -Uri ($script:baseUrl + $photoBase + '/?autoRecognize=true') -Method Post `
            -Headers $authA -ContentType "multipart/form-data; boundary=$boundary" `
            -Body $photoBody -UseBasicParsing -TimeoutSec 15
    }
    catch {
        # Surface the API's diagnostic response when Windows PowerShell treats
        # an expected HTTP 4xx/5xx result as an exception.
        $serverMessage = ''
        $response = $_.Exception.Response
        if ($null -ne $response) {
            $stream = $response.GetResponseStream()
            if ($null -ne $stream) {
                $reader = New-Object System.IO.StreamReader($stream)
                try { $serverMessage = $reader.ReadToEnd() }
                finally { $reader.Dispose() }
            }
        }
        throw ("Photo upload failed: " + $_.Exception.Message +
            $(if ($serverMessage) { " | API response: $serverMessage" } else { '' }))
    }
    Check 'Owner uploads a photo (HTTP 201)' ($uploadResponse.StatusCode -eq 201)
    $autoUpload = ConvertFrom-Json -InputObject $uploadResponse.Content
    Check 'Optional auto recognition reports disabled model safely' ($autoUpload.aiStatus -eq 'disabled')
    Check 'Disabled auto recognition cannot modify stored report' ($null -eq $autoUpload.aiSuggestion)


    # Shared photos are private-by-default. The owner must explicitly
    # create a redacted draft and approve publication after privacy scanning.
    $anonShared = Send-Api 'GET' ($photoBase + '/shared')
    Expect-Status 'Anonymous cannot view shared image' $anonShared 401
    $outsiderDraft = Send-Api 'GET' ($photoBase + '/share/preview') $null $c
    Expect-Status 'Outsider cannot view private masked draft' $outsiderDraft 404
    $outsiderPrepare = Send-Api 'POST' ($photoBase + '/share/prepare') @{
        rectangles = @(@{ x = 0.1; y = 0.1; width = 0.5; height = 0.5 })
    } $c
    Expect-Status 'Outsider cannot prepare another user image' $outsiderPrepare 404
    $unpublished = Send-Api 'GET' ($photoBase + '/shared') $null $b
    Expect-Status 'No photo is shared before explicit approval' $unpublished 404

    $invalidMasks = Send-Api 'POST' ($photoBase + '/share/prepare') @{
        rectangles = @(@{ x = 0.9; y = 0.2; width = 0.4; height = 0.3 })
    } $a
    Expect-Status 'Out-of-bounds masking is rejected' $invalidMasks 400

    $draft = Send-Api 'POST' ($photoBase + '/share/prepare') @{
        rectangles = @(@{ x = 0.12; y = 0.12; width = 0.45; height = 0.35 })
    } $a
    Expect-Status 'Owner prepares private masked image' $draft 200
    Check 'Masking is physically prepared, not published' (
        $draft.Data.status -eq 'private_draft' -and $draft.Data.maskedAreas -eq 1
    )
    $stillPrivate = Send-Api 'GET' ($photoBase + '/shared') $null $b
    Expect-Status 'Prepared draft is still inaccessible to outsider' $stillPrivate 404
    $previewResponse = Invoke-WebRequest -Uri ($script:baseUrl + $photoBase + '/share/preview') `
        -Headers $authA -UseBasicParsing -TimeoutSec 15
    Check 'Owner downloads redacted preview (HTTP 200)' ($previewResponse.StatusCode -eq 200)

    $withoutApproval = Send-Api 'POST' ($photoBase + '/share/publish') @{
        confirmManualReview = $false
    } $a
    Expect-Status 'Publish requires explicit manual approval' $withoutApproval 400
    $missingAi = Send-Api 'POST' ($photoBase + '/share/publish') @{
        confirmManualReview = $true
    } $a
    Expect-Status 'Publish cannot bypass disabled privacy model' $missingAi 503
    $notShared = Send-Api 'GET' ($photoBase + '/shared') $null $b
    Expect-Status 'Failed privacy scan never publishes image' $notShared 404

    $outsiderRevoke = Send-Api 'POST' ($photoBase + '/share/revoke') $null $b
    Expect-Status 'Outsider cannot revoke owner publication' $outsiderRevoke 404
    $ownerRevoke = Send-Api 'POST' ($photoBase + '/share/revoke') $null $a
    Expect-Status 'Owner can revoke photo sharing' $ownerRevoke 204

    $outsiderPhoto = Send-Api 'GET' $photoBase $null $c
    Expect-Status 'Other user cannot retrieve private photo' $outsiderPhoto 404

    $ownerPhoto = Invoke-WebRequest -Uri ($script:baseUrl + $photoBase + '/') `
        -Headers $authA -UseBasicParsing -TimeoutSec 15
    Check 'Owner can download reencoded JPEG' ($ownerPhoto.StatusCode -eq 200)
    $thumbnail = Invoke-WebRequest -Uri ($script:baseUrl + $photoBase + '/thumbnail') `
        -Headers $authA -UseBasicParsing -TimeoutSec 15
    Check 'Owner can download thumbnail' ($thumbnail.StatusCode -eq 200)

    $analysisForbidden = Send-Api 'GET' ($photoBase + '/analyze') $null $c
    Expect-Status 'Other user cannot analyze private photo' $analysisForbidden 404
    $analysis = Send-Api 'GET' ($photoBase + '/analyze') $null $a
    Expect-Status 'Owner analyzes private photo' $analysis 200
    Check 'Color analysis returns a reviewable suggestion' (
        -not [string]::IsNullOrWhiteSpace($analysis.Data.suggestedColor) -and
        [double]$analysis.Data.sampleShare -gt 0)

    # The privacy endpoint cannot be used to inspect another user's photo.
    $anonPrivacy = Send-Api 'POST' ($photoBase + '/privacy-check')
    Expect-Status 'Anonymous photo privacy scan denied' $anonPrivacy 401
    $strangerPrivacy = Send-Api 'POST' ($photoBase + '/privacy-check') $null $c
    Expect-Status 'Stranger cannot inspect photo privacy' $strangerPrivacy 404
    $disabledPrivacy = Send-Api 'POST' ($photoBase + '/privacy-check') $null $a
    Expect-Status 'Disabled privacy model fails closed' $disabledPrivacy 503
    Check 'Disabled privacy scan response never includes photo text' (
        $disabledPrivacy.ErrorBody -notmatch 'secret|token|password'
    )

    $privateRecognize = Send-Api 'POST' ($photoBase + '/recognize') $null $c
    Expect-Status 'Unrelated user cannot invoke vision model on photo' $privateRecognize 404
    $disabledRecognize = Send-Api 'POST' ($photoBase + '/recognize') $null $a
    Expect-Status 'Disabled learned model returns 503 without touching photo' $disabledRecognize 503
    $otherBrandFocus = Send-Api 'POST' ($photoBase + '/brand-focus') @{
        x = 0.1; y = 0.1; width = 0.5; height = 0.5
    } $c
    Expect-Status 'Unrelated user cannot inspect private brand logo' $otherBrandFocus 404
    $disabledBrandFocus = Send-Api 'POST' ($photoBase + '/brand-focus') @{
        x = 0.1; y = 0.1; width = 0.5; height = 0.5
    } $a
    Expect-Status 'Brand focus never bypasses disabled local model' $disabledBrandFocus 503


    # Privacy-preserving visual comparison: use the SAME textured image
    # on an opposite-type report owned by the other test user.
    $foundPhotoBase = "/api/v1/reports/$foundId/photo"
    $authB = @{ Authorization = 'Bearer ' + $b }
    $uploadFound = Invoke-WebRequest -Uri ($script:baseUrl + $foundPhotoBase + '/') `
        -Method Post -Headers $authB -ContentType "multipart/form-data; boundary=$boundary" `
        -Body $photoBody -UseBasicParsing -TimeoutSec 15
    Check 'Second user uploads same textured photo' ($uploadFound.StatusCode -eq 201)

    # Negative pair: the second finder creates a separately labelled synthetic
    # report with matching textual features but a *different* generated pattern.
    # These temporary files and database entries never touch the user's JBL data.
    $negativeFoundId = Make-Report 'Found' $b 'Siyah Sony kablosuz kulaklik'
    $negativePath = "/api/v1/reports/$negativeFoundId/photo"
    $negativePng = [Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAALQAAACgCAIAAAAq6NHoAAABL0lEQVR42u3SsQkAMAwDQSv776zs4CKkuOuNwHzazlaS9a3d/3fPgDgQB+JAHIgDcSAOxIE4EAeIA3EgDsSBOBAH4kAciANxgDgQB+JAHIgDcSAOxIE4EAfi8ALEgTgQB+JAHIgDcSAOxIE4QByIA3EgDsSBOBAH4kAciAPEgTgQB+JAHIgDcSAOxIE4QByIA3EgDsSBOBAH4kAciANxgDgQB+JAHIgDcSAOxIE4EAeIA3EgDsSBOBAH4kAciANxgDgQB+JAHIgDcSAOxIE4EAfiAHEgDsSBOBAH4kAciANxIA4QB+JAHIgDcSAOxIE4EAfiAHEgDsSBOBAH4kAciANxIA7EAeJAHIgDcSAOxIE4EAfiQBwgDsSBOBAH4kAciANxIA7EAeJAHIgDcfDIBZkzED3dLI4hAAAAAElFTkSuQmCC')
    $negativeBody = New-Object byte[] ($head.Length + $negativePng.Length + $tail.Length)
    [Array]::Copy($head, 0, $negativeBody, 0, $head.Length)
    [Array]::Copy($negativePng, 0, $negativeBody, $head.Length, $negativePng.Length)
    [Array]::Copy($tail, 0, $negativeBody, $head.Length + $negativePng.Length, $tail.Length)
    $negativeUpload = Invoke-WebRequest -Uri ($script:baseUrl + $negativePath + '/') `
        -Method Post -Headers $authB -ContentType "multipart/form-data; boundary=$boundary" `
        -Body $negativeBody -UseBasicParsing -TimeoutSec 15
    Check 'Distinct synthetic photo uploaded on separate test report' ($negativeUpload.StatusCode -eq 201)

    $visualUnauthorized = Send-Api 'GET' ($photoBase + '/similar') $null $c
    Expect-Status 'Other user cannot query private photo similarity' $visualUnauthorized 404

    $visual = Send-Api 'GET' ($photoBase + '/similar?minSimilarity=0.8&limit=5') $null $a
    Expect-Status 'Owner requests visual match candidates' $visual 200
    $visualFound = @($visual.Data.matches) | Where-Object { $_.reportId -eq $foundId }
    Check 'Identical photo from opposite-type report is suggested' (@($visualFound).Count -eq 1)
    Check 'Identical photo visual score is high' (
        @($visualFound).Count -eq 1 -and [double]$visualFound[0].similarity -ge 0.95)

    # Hybrid matching should expose both score components, not candidate photos.
    $hybridNoAccess = Send-Api 'GET' ("/api/v1/reports/$lostId/hybrid-matches") $null $c
    Expect-Status 'Stranger cannot query hybrid matches' $hybridNoAccess 404
    $hybrid = Send-Api 'GET' ("/api/v1/reports/$lostId/hybrid-matches?minScore=0.45&limit=5") $null $a
    Expect-Status 'Owner gets ranked hybrid matches' $hybrid 200
    $hybridFound = @($hybrid.Data) | Where-Object { $_.candidate.id -eq $foundId }
    Check 'Hybrid matching finds opposite-type report' (@($hybridFound).Count -eq 1)
    Check 'Hybrid matching used image evidence' (
        @($hybridFound).Count -eq 1 -and $hybridFound[0].photoUsed -eq $true -and
        [double]$hybridFound[0].imageScore -ge 0.95)

    Check 'Matching identical photos still never establishes ownership' (
        @($hybridFound).Count -eq 1 -and
        $hybridFound[0].photoReviewCode -eq 'visual_unverified'
    )
    $negativeMatch = @($hybrid.Data) | Where-Object { $_.candidate.id -eq $negativeFoundId }
    Check 'Different generated image still receives a numerically high ranking' (
        @($negativeMatch).Count -eq 1 -and
        [double]$negativeMatch[0].score -ge 0.65
    )
    Check 'Text and different image discrepancy explicitly requires manual review' (
        @($negativeMatch).Count -eq 1 -and
        $negativeMatch[0].photoUsed -eq $true -and
        [double]$negativeMatch[0].imageScore -lt [double]$negativeMatch[0].textScore - 0.2 -and
        $negativeMatch[0].photoReviewCode -eq 'visual_below_text'
    )
    Check 'Visual warning cannot expose another user personal or private photo data' (
        ($negativeMatch[0] | ConvertTo-Json -Depth 7) -notmatch
            'ownerId|passwordHash|imageBytes|email'
    )

    $deletedPhoto = Send-Api 'DELETE' $photoBase $null $a
    Expect-Status 'Owner deletes private photo' $deletedPhoto 204

    # Deleting the source photo must immediately restore text-only scoring.
    $withoutPhoto = Send-Api 'GET' ("/api/v1/reports/$lostId/hybrid-matches") $null $a
    Expect-Status 'Hybrid matching still works without photo' $withoutPhoto 200
    $textFallback = @($withoutPhoto.Data) | Where-Object { $_.candidate.id -eq $foundId }
    Check 'Hybrid matching falls back to text-only score' (
        @($textFallback).Count -eq 1 -and $textFallback[0].photoUsed -eq $false -and
        $null -eq $textFallback[0].imageScore -and
        [double]$textFallback[0].score -eq [double]$textFallback[0].textScore)

    $matches = Send-Api 'GET' ("/api/v1/reports/$lostId/matches?minScore=0.45&limit=10") $null $a
    Expect-Status 'Matching endpoint' $matches 200
    $matchFound = @($matches.Data) | Where-Object { $_.candidate.id -eq $foundId }
    Check 'Found item appears among matches' (@($matchFound).Count -ge 1)

    $claimPayload = @{ lostReportId = $lostId; foundReportId = $foundId }
    $forbiddenClaim = Send-Api 'POST' '/api/v1/claims/' $claimPayload $c
    Expect-Status 'Stranger cannot claim another user lost report' $forbiddenClaim 404

    $newClaim = Send-Api 'POST' '/api/v1/claims/' $claimPayload $a
    Expect-Status 'Create valid claim' $newClaim 201
    $claimId = [string]$newClaim.Data.id
    Check 'Created claim has Pending status' ($newClaim.Data.status -eq 'Pending')

    # Step 35.3: isolated, JWT-protected in-app notification feeds.
    $notificationsAnon = Send-Api 'GET' '/api/v1/notifications/'
    Expect-Status 'Anonymous notifications denied' $notificationsAnon 401
    $newClaimNotice = Send-Api 'GET' '/api/v1/notifications/' $null $b
    Expect-Status 'Finder sees own notification feed' $newClaimNotice 200
    $newClaimItems = @($newClaimNotice.Data)
    Check 'Finder receives claim-created notification' (
        @($newClaimItems | Where-Object {
            $_.kind -eq 'ClaimReceived' -and $_.resourceId -eq $claimId -and
            $_.isRead -eq $false
        }).Count -eq 1
    )
    Check 'Notification feed omits personal and deduplication data' (
        ($newClaimNotice.Data | ConvertTo-Json -Depth 6) -notmatch
            'email|passwordHash|displayName|eventKey|messageBody'
    )
    $noticeId = [string]$newClaimItems[0].id
    $notMyNotification = Send-Api 'POST' "/api/v1/notifications/$noticeId/read" $null $a
    Expect-Status 'Stranger to a notification cannot mark read' $notMyNotification 404
    $markNotice = Send-Api 'POST' "/api/v1/notifications/$noticeId/read" $null $b
    Expect-Status 'Recipient marks own notification read' $markNotice 204
    $markAgain = Send-Api 'POST' "/api/v1/notifications/$noticeId/read" $null $b
    Expect-Status 'Marking a read notification is idempotent' $markAgain 204
    $unreadB = Send-Api 'GET' '/api/v1/notifications/unread-count' $null $b
    Expect-Status 'Unread count endpoint authorized' $unreadB 200
    Check 'Finder unread count is zero after marking read' (
        $unreadB.Data.unreadCount -eq 0
    )
    $notifiedAuthor = Send-Api 'GET' '/api/v1/notifications/' $null $a
    Expect-Status 'Requester can view own separate feed' $notifiedAuthor 200
    Check 'No self-notification on submitted claim' (
        @($notifiedAuthor.Data | Where-Object { $null -ne $_ }).Count -eq 0
    )
    $notifiedOutsider = Send-Api 'GET' '/api/v1/notifications/' $null $c
    Expect-Status 'Outsider can view own separate feed' $notifiedOutsider 200
    Check 'Outsider feed has no private claim notifications' (
        @($notifiedOutsider.Data | Where-Object { $null -ne $_ }).Count -eq 0
    )

    # Step 33.18: claim-scoped, private text conversation with explicit review.
    $chatUrl = "/api/v1/claims/$claimId/messages/"
    $chatNoAuth = Send-Api 'GET' $chatUrl
    Expect-Status 'Messages require JWT' $chatNoAuth 401
    $chatStranger = Send-Api 'GET' $chatUrl $null $c
    Expect-Status 'Third account cannot read private chat' $chatStranger 404
    $chatStrangerWrite = Send-Api 'POST' $chatUrl @{
        body = 'Test erisimi'; privacyReviewed = $true
    } $c
    Expect-Status 'Third account cannot write private chat' $chatStrangerWrite 404

    $chatNotReviewed = Send-Api 'POST' $chatUrl @{
        body = 'Ayirt edici bir ozelligi aciklayabilir misiniz'
        privacyReviewed = $false
    } $a
    Expect-Status 'Message requires privacy checkbox' $chatNotReviewed 400

    $chatWithEmail = Send-Api 'POST' $chatUrl @{
        body = 'Bana test@example.com yazin'
        privacyReviewed = $true
    } $a
    Expect-Status 'Message with email is rejected server side' $chatWithEmail 400
    Check 'Email not echoed by message privacy rejection' (
        $chatWithEmail.ErrorBody -notmatch 'test@example.com'
    )
    $chatWithPhone = Send-Api 'POST' $chatUrl @{
        body = 'Numaram 05551234567'
        privacyReviewed = $true
    } $b
    Expect-Status 'Message with phone is rejected server side' $chatWithPhone 400
    Check 'Phone not echoed by message privacy rejection' (
        $chatWithPhone.ErrorBody -notmatch '05551234567'
    )
    $chatBlank = Send-Api 'POST' $chatUrl @{
        body = ' '; privacyReviewed = $true
    } $a
    Expect-Status 'Blank message cannot be stored' $chatBlank 400
    $chatTooLong = Send-Api 'POST' $chatUrl @{
        body = ('x' * 501); privacyReviewed = $true
    } $a
    Expect-Status 'Oversized messages are rejected' $chatTooLong 400

    $firstMessage = Send-Api 'POST' $chatUrl @{
        body = 'Test: Siyah kulakligin ayirt edici ozelligi nedir?'
        privacyReviewed = $true
    } $a
    Expect-Status 'Requester sends private message' $firstMessage 201
    Check 'Requester message has no public profile data' (
        $firstMessage.Data.senderRole -eq 'requester' -and
        $firstMessage.Data.body -like 'Test:*' -and
        ($firstMessage.Data | ConvertTo-Json -Depth 4) -notmatch
            'email|passwordHash|displayName|senderId'
    )
    $replyMessage = Send-Api 'POST' $chatUrl @{
        body = 'Test: Logo ve kulak pedi rengini tarif edin.'
        privacyReviewed = $true
    } $b
    Expect-Status 'Finder responds on existing claim' $replyMessage 201
    Check 'Finder message role is limited to finder' ($replyMessage.Data.senderRole -eq 'finder')
    $fromRequester = Send-Api 'GET' $chatUrl $null $a
    $fromFinder = Send-Api 'GET' $chatUrl $null $b
    Expect-Status 'Requester can view conversation' $fromRequester 200
    Expect-Status 'Finder can view same conversation' $fromFinder 200
    Check 'Both accounts see two plain text messages in order' (
        @($fromRequester.Data.messages).Count -eq 2 -and
        @($fromFinder.Data.messages).Count -eq 2 -and
        $fromRequester.Data.messages[0].senderRole -eq 'requester' -and
        $fromFinder.Data.messages[1].senderRole -eq 'finder' -and
        $fromRequester.Data.canSend -eq $true
    )
    $requesterNotices = Send-Api 'GET' '/api/v1/notifications/' $null $a
    $finderNotices = Send-Api 'GET' '/api/v1/notifications/' $null $b
    Expect-Status 'Requester reads message notification feed' $requesterNotices 200
    Expect-Status 'Finder reads message notification feed' $finderNotices 200
    Check 'Message notifications are recipient-specific' (
        @($requesterNotices.Data | Where-Object {
            $_.kind -eq 'ClaimMessageReceived' -and $_.resourceId -eq $claimId
        }).Count -eq 1 -and
        @($finderNotices.Data | Where-Object {
            $_.kind -eq 'ClaimMessageReceived' -and $_.resourceId -eq $claimId
        }).Count -eq 1
    )

    $lockedIdentity = Send-Api 'PATCH' $editEndpoint @{
        title = 'Siyah JBL kablosuz kulaklik'; brand = 'JBL'
        expectedTitle = 'Siyah Sony kablosuz kulaklik'; expectedBrand = 'Sony'
    } $a
    Expect-Status 'Pending ownership claim locks report identity edit' $lockedIdentity 409


    $duplicate = Send-Api 'POST' '/api/v1/claims/' $claimPayload $a
    Expect-Status 'Duplicate claim is blocked' $duplicate 409

    $invisible = Send-Api 'GET' ("/api/v1/claims/$claimId") $null $c
    Expect-Status 'Stranger cannot read claim' $invisible 404

    $mine = Send-Api 'GET' '/api/v1/claims/mine' $null $a
    Expect-Status 'Claimant sees own claims' $mine 200
    Check 'Own claim appears' (@(@($mine.Data) | Where-Object { $_.id -eq $claimId }).Count -ge 1)

    $received = Send-Api 'GET' '/api/v1/claims/received' $null $b
    Expect-Status 'Finder sees received claims' $received 200
    Check 'Received claim appears' (@(@($received.Data) | Where-Object { $_.id -eq $claimId }).Count -ge 1)

    $premature = Send-Api 'POST' ("/api/v1/claims/$claimId/deliver") @{
        code = ('A' * 43); physicalHandoverConfirmed = $true
    } $b
    Expect-Status 'Delivery before approval is blocked' $premature 409
    $handoverUrl = "/api/v1/claims/$claimId/handover-code"
    $pendingCode = Send-Api 'POST' $handoverUrl $null $a
    Expect-Status 'Pending claim cannot issue handover code' $pendingCode 409

    $wrongReviewer = Send-Api 'POST' ("/api/v1/claims/$claimId/review") @{
        decision = 'Approve'; ownershipVerified = $true
    } $a
    Expect-Status 'Claimant cannot approve own claim' $wrongReviewer 404

    $notVerified = Send-Api 'POST' ("/api/v1/claims/$claimId/review") @{
        decision = 'Approve'; ownershipVerified = $false
    } $b
    Expect-Status 'Approval without verification is blocked' $notVerified 400

    $approved = Send-Api 'POST' ("/api/v1/claims/$claimId/review") @{
        decision = 'Approve'; ownershipVerified = $true
    } $b
    Expect-Status 'Finder approves verified claim' $approved 200
    Check 'Claim becomes Approved' ($approved.Data.status -eq 'Approved')
    $approvedNotices = Send-Api 'GET' '/api/v1/notifications/' $null $a
    Expect-Status 'Requester reads decision notification feed' $approvedNotices 200
    Check 'Claim review triggers requester notification' (
        @($approvedNotices.Data | Where-Object {
            $_.kind -eq 'ClaimReviewed' -and $_.resourceId -eq $claimId
        }).Count -eq 1
    )
    $approvedMessage = Send-Api 'POST' $chatUrl @{
        body = 'Test: Bagimsiz inceleme tamamlandi.'; privacyReviewed = $true
    } $b
    Expect-Status 'Approved but undelivered claim permits messaging' $approvedMessage 201

    $reviewAgain = Send-Api 'POST' ("/api/v1/claims/$claimId/review") @{
        decision = 'Reject'; ownershipVerified = $false
    } $b
    Expect-Status 'Second review is blocked' $reviewAgain 409

    $cancelAfterApprove = Send-Api 'POST' ("/api/v1/claims/$claimId/cancel") $null $a
    Expect-Status 'Cannot cancel approved claim' $cancelAfterApprove 409

    # Step 35.4: code issuance is private, and delivery cannot bypass it.
    $deliverUrl = "/api/v1/claims/$claimId/deliver"
    $noCodeDelivery = Send-Api 'POST' $deliverUrl @{} $b
    Expect-Status 'Approved claim cannot bypass code requirement' $noCodeDelivery 400
    $anonymousCode = Send-Api 'POST' $handoverUrl
    Expect-Status 'Anonymous code issuance denied' $anonymousCode 401
    $finderCode = Send-Api 'POST' $handoverUrl $null $b
    Expect-Status 'Finder cannot issue claimant code' $finderCode 404
    $outsiderCode = Send-Api 'POST' $handoverUrl $null $c
    Expect-Status 'Outsider cannot issue claimant code' $outsiderCode 404

    $issued = Send-Api 'POST' $handoverUrl $null $a
    Expect-Status 'Approved claimant receives handover code' $issued 200
    $code1 = [string]$issued.Data.code
    Check 'Opaque code shape and expiry present' (
        $code1 -cmatch '^[A-Za-z0-9_-]{43}$' -and $null -ne $issued.Data.expiresAtUtc
    )
    $tooSoon = Send-Api 'POST' $handoverUrl $null $a
    Expect-Status 'Immediate code rotation is rate limited' $tooSoon 429
    # Expire only this synthetic challenge in the temporary SQLite database.
    # Do not wait 10 minutes, change the server clock or log the secret.
    $expiryFixture = Join-Path $script:tempDirectory 'expire-handover.py'
    $expiryPython = @'
import sqlite3, sys, datetime
with sqlite3.connect(sys.argv[1], timeout=10) as db:
    now = datetime.datetime.now(datetime.timezone.utc)
    issued = (now - datetime.timedelta(minutes=11)).strftime("%Y-%m-%d %H:%M:%S.%f")
    expires = (now - datetime.timedelta(minutes=1)).strftime("%Y-%m-%d %H:%M:%S.%f")
    result = db.execute(
        'UPDATE "ClaimHandoverTokens" SET "IssuedAtUtc"=?, "ExpiresAtUtc"=? WHERE "OwnershipClaimId"=? COLLATE NOCASE AND "ConsumedAtUtc" IS NULL',
        (issued, expires, sys.argv[2]))
    if result.rowcount != 1:
        raise RuntimeError("Expected exactly one synthetic challenge")
'@
    [IO.File]::WriteAllText($expiryFixture, $expiryPython, [Text.UTF8Encoding]::new($false))
    & python $expiryFixture $databaseFile $claimId
    if ($LASTEXITCODE -ne 0) { throw 'Synthetic expiry fixture failed.' }
    $expired = Send-Api 'POST' $deliverUrl @{code=$code1; physicalHandoverConfirmed=$true} $b
    Expect-Status 'Expired code cannot deliver item' $expired 409
    $stillApproved = Send-Api 'GET' "/api/v1/claims/$claimId" $null $a
    Expect-Status 'Claim remains accessible after expiry' $stillApproved 200
    Check 'Expired code leaves claim Approved' ($stillApproved.Data.status -eq 'Approved')
    $rotated = Send-Api 'POST' $handoverUrl $null $a
    Expect-Status 'Claimant can rotate code after cooldown' $rotated 200
    $code2 = [string]$rotated.Data.code
    Check 'Rotated code differs' ($code2 -cmatch '^[A-Za-z0-9_-]{43}$' -and $code2 -cne $code1)

    $redeemBody = @{code = $code2; physicalHandoverConfirmed = $true}
    $stale = Send-Api 'POST' $deliverUrl @{code=$code1; physicalHandoverConfirmed=$true} $b
    Expect-Status 'Rotated out code cannot be used' $stale 409
    $outsiderDelivery = Send-Api 'POST' $deliverUrl $redeemBody $c
    Expect-Status 'Unrelated user cannot redeem correct code' $outsiderDelivery 404
    $selfDelivery = Send-Api 'POST' $deliverUrl $redeemBody $a
    Expect-Status 'Claimant cannot deliver to self' $selfDelivery 404
    $unconfirmed = Send-Api 'POST' $deliverUrl @{code=$code2; physicalHandoverConfirmed=$false} $b
    Expect-Status 'Physical handover confirmation required' $unconfirmed 400
    $badCode = Send-Api 'POST' $deliverUrl @{code=('A' * 43); physicalHandoverConfirmed=$true} $b
    Expect-Status 'Incorrect well-formed code rejected' $badCode 409
    # Start two HTTP requests with separate clients before awaiting either.
    # Both use the same finder, claim and valid code.
    Add-Type -AssemblyName System.Net.Http
    $deliveryClient1 = [System.Net.Http.HttpClient]::new()
    $deliveryClient2 = [System.Net.Http.HttpClient]::new()
    $deliveryReq1 = $null
    $deliveryReq2 = $null
    $deliveryRes1 = $null
    $deliveryRes2 = $null
    try {
        $deliveryClient1.Timeout = [TimeSpan]::FromSeconds(30)
        $deliveryClient2.Timeout = [TimeSpan]::FromSeconds(30)
        $deliveryReq1 = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Post, ($script:baseUrl + $deliverUrl))
        $deliveryReq2 = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Post, ($script:baseUrl + $deliverUrl))
        $jsonDelivery = ConvertTo-Json -InputObject $redeemBody -Compress
        foreach ($req in @($deliveryReq1, $deliveryReq2)) {
            $req.Headers.Authorization = [System.Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer', $b)
            $req.Content = [System.Net.Http.StringContent]::new($jsonDelivery, [Text.Encoding]::UTF8, 'application/json')
        }
        $deliveryTask1 = $deliveryClient1.SendAsync($deliveryReq1)
        $deliveryTask2 = $deliveryClient2.SendAsync($deliveryReq2)
        $deliveryRes1 = $deliveryTask1.GetAwaiter().GetResult()
        $deliveryRes2 = $deliveryTask2.GetAwaiter().GetResult()
        $deliveryCodes = @([int]$deliveryRes1.StatusCode; [int]$deliveryRes2.StatusCode) | Sort-Object
        Write-Host "Parallel delivery HTTP results: $($deliveryCodes -join ', ')" -ForegroundColor Cyan
        Check 'Exactly one concurrent delivery succeeds' (
            $deliveryCodes.Count -eq 2 -and $deliveryCodes[0] -eq 200 -and $deliveryCodes[1] -eq 409
        )
    }
    finally {
        foreach ($obj in @($deliveryRes1,$deliveryRes2,$deliveryReq1,$deliveryReq2,$deliveryClient1,$deliveryClient2)) {
            if ($null -ne $obj) { $obj.Dispose() }
        }
        $jsonDelivery = $null
    }
    $delivered = Send-Api 'GET' "/api/v1/claims/$claimId" $null $a
    Expect-Status 'Delivered claim remains accessible' $delivered 200
    Check 'Claim becomes Delivered' ($delivered.Data.status -eq 'Delivered')
    # Verify the persisted token and audit identifiers independently, without
    # printing hashes, codes or user identifiers.
    $verifyDeliveryScript = Join-Path $script:tempDirectory 'verify-handover.py'
    $verifyDeliveryPython = @'
import sqlite3, sys, re
with sqlite3.connect(sys.argv[1], timeout=10) as db:
    row = db.execute(
        'SELECT t."CodeSha256", t."ConsumedAtUtc", t."ConsumedById", c."ReviewerId", c."DeliveredAtUtc" FROM "ClaimHandoverTokens" t JOIN "OwnershipClaims" c ON c."Id"=t."OwnershipClaimId" WHERE c."Id"=? COLLATE NOCASE',
        (sys.argv[2],)).fetchall()
    if len(row) != 1:
        raise RuntimeError("Expected one consumed token row")
    digest, consumed_at, actor, reviewer, delivered_at = row[0]
    if not re.fullmatch(r"[0-9A-F]{64}", digest or ""):
        raise RuntimeError("Invalid stored digest format")
    if not consumed_at or not actor or actor.lower() != reviewer.lower() or consumed_at != delivered_at:
        raise RuntimeError("Delivery audit mismatch")
    print("1")
'@
    [IO.File]::WriteAllText($verifyDeliveryScript, $verifyDeliveryPython, [Text.UTF8Encoding]::new($false))
    $deliveryAudit = & python $verifyDeliveryScript $databaseFile $claimId
    if ($LASTEXITCODE -ne 0) { throw 'Delivery audit database check failed.' }
    Check 'Exactly one hashed token consumed by authorized reviewer at delivery time' (
        ($deliveryAudit | Out-String).Trim() -eq '1'
    )
    $deliveredNotices = Send-Api 'GET' '/api/v1/notifications/' $null $a
    Expect-Status 'Requester reads delivery notification feed' $deliveredNotices 200
    Check 'Delivery creates exactly one notification' (
        @($deliveredNotices.Data | Where-Object {
            $_.kind -eq 'ClaimDelivered' -and $_.resourceId -eq $claimId
        }).Count -eq 1
    )
    $chatAfterDelivery = Send-Api 'POST' $chatUrl @{
        body = 'Test: Teslimden sonra mesaj atilamaz'; privacyReviewed = $true
    } $a
    Expect-Status 'No messages after delivery' $chatAfterDelivery 409
    $readOldConversation = Send-Api 'GET' $chatUrl $null $a
    Expect-Status 'Participants can read delivered conversation history' $readOldConversation 200
    Check 'Delivered conversation is read only' (
        $readOldConversation.Data.canSend -eq $false -and
        @($readOldConversation.Data.messages).Count -eq 3
    )
    $inactiveExplain = Send-Api 'GET' $explainUrl $null $a
    Expect-Status 'Resolved report returns safe inactive explanation' $inactiveExplain 200
    Check 'No matching attempt on resolved report' (
        $inactiveExplain.Data.code -eq 'source_inactive'
    )

    $lostAfter = Send-Api 'GET' ("/api/v1/reports/$lostId") $null $a
    $foundAfter = Send-Api 'GET' ("/api/v1/reports/$foundId") $null $b
    Check 'Lost report becomes Resolved' ($lostAfter.Data.status -eq 'Resolved')
    Check 'Found report becomes Resolved' ($foundAfter.Data.status -eq 'Resolved')

    $deliverTwice = Send-Api 'POST' $deliverUrl $redeemBody $b
    Expect-Status 'Double delivery and code replay are blocked' $deliverTwice 409
    $afterDeliveryCode = Send-Api 'POST' $handoverUrl $null $a
    Expect-Status 'Delivered claim cannot issue a new code' $afterDeliveryCode 409
    $code1 = $null
    $code2 = $null
    $redeemBody = $null
    $issued = $null
    $rotated = $null

    $claimAfterResolution = Send-Api 'POST' '/api/v1/claims/' $claimPayload $a
    Expect-Status 'Claim on resolved report is blocked' $claimAfterResolution 400

    # Test a separate cancellation path.
    $lostCancel = Make-Report 'Lost' $a 'Sony ikinci kulaklik'
    $foundCancel = Make-Report 'Found' $b 'Sony ikinci kulaklik'
    $claimCancel = Send-Api 'POST' '/api/v1/claims/' @{
        lostReportId = $lostCancel; foundReportId = $foundCancel
    } $a
    Expect-Status 'Create claim for cancellation' $claimCancel 201
    $cancelId = [string]$claimCancel.Data.id
    $cancelled = Send-Api 'POST' ("/api/v1/claims/$cancelId/cancel") $null $a
    Expect-Status 'Claimant cancels pending claim' $cancelled 200
    Check 'Claim becomes Cancelled' ($cancelled.Data.status -eq 'Cancelled')
    $cancelledChat = Send-Api 'POST' ("/api/v1/claims/$cancelId/messages/") @{
        body = 'Test: Iptalden sonra mesaj'; privacyReviewed = $true
    } $a
    Expect-Status 'Cancelled claim disallows new messages' $cancelledChat 409
    $reviewCancelled = Send-Api 'POST' ("/api/v1/claims/$cancelId/review") @{
        decision = 'Approve'; ownershipVerified = $true
    } $b
    Expect-Status 'Cancelled claim cannot be reviewed' $reviewCancelled 409

    # Test rejection on a third, independent report pair.
    $lostReject = Make-Report 'Lost' $a 'Sony ucuncu kulaklik'
    $foundReject = Make-Report 'Found' $b 'Sony ucuncu kulaklik'
    $claimReject = Send-Api 'POST' '/api/v1/claims/' @{
        lostReportId = $lostReject; foundReportId = $foundReject
    } $a
    Expect-Status 'Create claim for rejection' $claimReject 201
    $rejectId = [string]$claimReject.Data.id
    $rejected = Send-Api 'POST' ("/api/v1/claims/$rejectId/review") @{
        decision = 'Reject'; ownershipVerified = $false
    } $b
    Expect-Status 'Finder rejects claim' $rejected 200
    Check 'Claim becomes Rejected' ($rejected.Data.status -eq 'Rejected')
    $rejectedChat = Send-Api 'POST' ("/api/v1/claims/$rejectId/messages/") @{
        body = 'Test: Retten sonra mesaj'; privacyReviewed = $true
    } $b
    Expect-Status 'Rejected claim disallows new messages' $rejectedChat 409

    # Step 33.12 - use a disposable SQLite database to demonstrate the
    # legacy broad Electronics vs specific Headphones category bridge.
    $suggestNoAuth = Send-Api 'POST' '/api/v1/reports/category-suggestion' @{
        title = 'Siyah JBL kulaklik'
    }
    Expect-Status 'Category hint requires authentication' $suggestNoAuth 401

    $categoryHint = Send-Api 'POST' '/api/v1/reports/category-suggestion' @{
        title = 'Siyah JBL kulaklik'
    } $a
    Expect-Status 'Owner receives advisory category suggestion' $categoryHint 200
    Check 'Headphones are suggested but never auto-applied' (
        $categoryHint.Data.code -eq 'suggestion' -and
        $categoryHint.Data.category -eq 'Kulaklık' -and
        $categoryHint.Data.requiresConfirmation -eq $true
    )
    $unknownHint = Send-Api 'POST' '/api/v1/reports/category-suggestion' @{
        title = 'Kulaklik ve telefon'
    } $a
    Expect-Status 'Ambiguous title never receives forced category' $unknownHint 200
    Check 'Multi-object category suggestion is ambiguous' (
        $unknownHint.Data.code -eq 'ambiguous' -and $null -eq $unknownHint.Data.category
    )
    $sensitiveHint = Send-Api 'POST' '/api/v1/reports/category-suggestion' @{
        title = 'Siyah kulaklik test@example.com'
    } $a
    Expect-Status 'Category suggestion rejects sensitive personal text' $sensitiveHint 400
    Check 'Category suggestion never echoes email' (
        $sensitiveHint.ErrorBody -notmatch 'test@example.com'
    )

    $nowForCategories = [DateTimeOffset]::UtcNow.AddMinutes(-25).ToString('o')
    $legacyLost = Send-Api 'POST' '/api/v1/reports/' @{
        reportType = 'Lost'; category = 'Kulaklik'
        title = 'Siyah JBL kulaklik'; description = 'Esyam kayboldu'
        color = 'Siyah'; brand = 'JBL'; locationText = 'Selcuk Universitesi Kutuphane'
        occurredAt = $nowForCategories
    } $a
    Expect-Status 'Create specific-category lost report' $legacyLost 201
    $legacyFound = Send-Api 'POST' '/api/v1/reports/' @{
        reportType = 'Found'; category = 'Elektronik'
        title = 'Siyah JBL kulaklik bulundu'; description = 'Bulunan test esyasi'
        color = 'Siyah'; brand = 'JBL'; locationText = 'Selcuk Universitesi Kutuphane'
        occurredAt = $nowForCategories
    } $b
    Expect-Status 'Create legacy broad-category found report' $legacyFound 201
    $unrelatedFound = Send-Api 'POST' '/api/v1/reports/' @{
        reportType = 'Found'; category = 'Elektronik'
        title = 'Siyah Samsung telefon'; description = 'Baska bir elektronik esya'
        color = 'Siyah'; brand = 'Samsung'; locationText = 'Selcuk Universitesi Kutuphane'
        occurredAt = $nowForCategories
    } $b
    Expect-Status 'Create different-type found report' $unrelatedFound 201

    $sampleId = [string]$legacyLost.Data.id
    $textCategoryMatches = Send-Api 'GET' ("/api/v1/reports/$sampleId/matches?minScore=0.45") $null $a
    Expect-Status 'Broad-specific category works in text match' $textCategoryMatches 200
    Check 'Legacy Electronics headphones appear in text matches' (
        @($textCategoryMatches.Data | Where-Object {
            $_.candidate.id -eq $legacyFound.Data.id
        }).Count -eq 1
    )
    Check 'Electronics phone excluded from headphone matches' (
        @($textCategoryMatches.Data | Where-Object {
            $_.candidate.id -eq $unrelatedFound.Data.id
        }).Count -eq 0
    )

    $hybridCategoryMatches = Send-Api 'GET' ("/api/v1/reports/$sampleId/hybrid-matches?minScore=0.45") $null $a
    Expect-Status 'Broad-specific category works in hybrid match' $hybridCategoryMatches 200
    Check 'Legacy category candidate appears in hybrid list' (
        @($hybridCategoryMatches.Data | Where-Object {
            $_.candidate.id -eq $legacyFound.Data.id
        }).Count -eq 1
    )
    Check 'Phone does not appear even if both use Electronics umbrella' (
        @($hybridCategoryMatches.Data | Where-Object {
            $_.candidate.id -eq $unrelatedFound.Data.id
        }).Count -eq 0
    )
    $explanation = Send-Api 'GET' ("/api/v1/reports/$sampleId/hybrid-match-explanation") $null $a
    Expect-Status 'Category evidence is reflected in secure explanation' $explanation 200
    Check 'Category explanation sees at least one compatible match' (
        $explanation.Data.code -eq 'matches_available'
    )

    # Step 33.18 - the category bridge in matching MUST also allow
    # the requester to submit a real Pending claim. No review/delivery occurs.
    $broadClaimPayload = @{
        lostReportId = $sampleId
        foundReportId = [string]$legacyFound.Data.id
    }
    $broadClaimStranger = Send-Api 'POST' '/api/v1/claims/' $broadClaimPayload $c
    Expect-Status 'Unrelated account cannot claim broad-specific JBL pair' $broadClaimStranger 404

    $broadClaimResult = Send-Api 'POST' '/api/v1/claims/' $broadClaimPayload $a
    Expect-Status 'JBL Electronics to Headphones claim can be submitted' $broadClaimResult 201
    Check 'Cross-category claim remains Pending without auto-approval' (
        $broadClaimResult.Data.status -eq 'Pending'
    )
    $broadClaimId = [string]$broadClaimResult.Data.id
    $claimAccessByOutsider = Send-Api 'GET' ("/api/v1/claims/$broadClaimId") $null $c
    Expect-Status 'Unrelated account cannot read cross-category ownership claim' $claimAccessByOutsider 404
    $claimAccessByFinder = Send-Api 'GET' ("/api/v1/claims/$broadClaimId") $null $b
    Expect-Status 'Finder can inspect pending claim' $claimAccessByFinder 200
    $broadClaimAgain = Send-Api 'POST' '/api/v1/claims/' $broadClaimPayload $a
    Expect-Status 'Cross-category claim duplicate is blocked' $broadClaimAgain 409

    $phoneClaim = Send-Api 'POST' '/api/v1/claims/' @{
        lostReportId = $sampleId
        foundReportId = [string]$unrelatedFound.Data.id
    } $a
    Expect-Status 'JBL headphone cannot claim electronics phone' $phoneClaim 400

    $hintAfter = Send-Api 'GET' ("/api/v1/reports/$sampleId") $null $a
    Check 'Category recommendation did not mutate saved report' (
        $hintAfter.Data.category -eq 'Kulaklik'
    )

    Write-Host ''
    # Step 33.18.2: quota race at 99 messages.
    # Disposable SQLite database only.
    Write-Host '4) Testing simultaneous message quota...' -ForegroundColor Cyan

    $quotaLost = Make-Report 'Lost' $a 'Siyah Sony kablosuz kulaklik'
    $quotaFound = Make-Report 'Found' $b 'Siyah Sony kablosuz kulaklik'

    $quotaClaim = Send-Api 'POST' '/api/v1/claims/' @{
        lostReportId = $quotaLost
        foundReportId = $quotaFound
    } $a

    Expect-Status 'Create isolated quota claim' $quotaClaim 201

    $quotaId = [string]$quotaClaim.Data.id

    $seedPython = @"
import sqlite3, sys, uuid, datetime

connection = sqlite3.connect(sys.argv[1], timeout=10)

try:
    row = connection.execute(
        'SELECT "Id", "RequesterId" FROM "OwnershipClaims" WHERE "Id" = ? COLLATE NOCASE',
        (sys.argv[2],)
    ).fetchone()

    if row is None:
        raise RuntimeError("Quota test claim not found")

    count = connection.execute(
        'SELECT COUNT(*) FROM "ClaimMessages" WHERE "OwnershipClaimId" = ?',
        (row[0],)
    ).fetchone()[0]

    if count != 0:
        raise RuntimeError("Quota test claim is not empty")

    now = datetime.datetime.now(datetime.timezone.utc).strftime(
        "%Y-%m-%d %H:%M:%S.%f"
    )

    rows = [
        (
            str(uuid.uuid4()).upper(),
            row[0],
            row[1],
            "Synthetic fixture message %03d" % i,
            now
        )
        for i in range(99)
    ]

    connection.executemany(
        'INSERT INTO "ClaimMessages" ("Id","OwnershipClaimId","SenderId","Body","CreatedAtUtc") VALUES (?,?,?,?,?)',
        rows
    )
    connection.commit()
    print("Seeded 99 synthetic messages")

finally:
    connection.close()
"@

    $seedScript = Join-Path $script:tempDirectory 'seed-quota.py'
    [IO.File]::WriteAllText(
        $seedScript,
        $seedPython,
        [Text.UTF8Encoding]::new($false)
    )

    & python $seedScript $databaseFile $quotaId

    if ($LASTEXITCODE -ne 0) {
        throw 'Synthetic quota fixture failed.'
    }

    Add-Type -AssemblyName System.Net.Http

    $uri = "$script:baseUrl/api/v1/claims/$quotaId/messages/"

    $clientA = [System.Net.Http.HttpClient]::new()
    $clientB = [System.Net.Http.HttpClient]::new()
    $reqA = $null
    $reqB = $null
    $resA = $null
    $resB = $null

    try {
        $reqA = [System.Net.Http.HttpRequestMessage]::new(
            [System.Net.Http.HttpMethod]::Post, $uri
        )
        $reqB = [System.Net.Http.HttpRequestMessage]::new(
            [System.Net.Http.HttpMethod]::Post, $uri
        )

        $reqA.Headers.Authorization =
            [System.Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer', $a)

        $reqB.Headers.Authorization =
            [System.Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer', $b)

        $reqA.Content = [System.Net.Http.StringContent]::new(
            '{"body":"Quota test message A","privacyReviewed":true}',
            [Text.Encoding]::UTF8, 'application/json'
        )

        $reqB.Content = [System.Net.Http.StringContent]::new(
            '{"body":"Quota test message B","privacyReviewed":true}',
            [Text.Encoding]::UTF8, 'application/json'
        )

        $taskA = $clientA.SendAsync($reqA)
        $taskB = $clientB.SendAsync($reqB)

        $resA = $taskA.GetAwaiter().GetResult()
        $resB = $taskB.GetAwaiter().GetResult()

        $codes = @(
            [int]$resA.StatusCode
            [int]$resB.StatusCode
        ) | Sort-Object

        Write-Host "Parallel HTTP results: $($codes -join ', ')" -ForegroundColor Cyan

        Check 'Exactly one parallel send accepted' (
            $codes.Count -eq 2 -and
            $codes[0] -eq 201 -and
            $codes[1] -eq 409
        )
    }
    finally {
        if ($null -ne $resA) { $resA.Dispose() }
        if ($null -ne $resB) { $resB.Dispose() }
        if ($null -ne $reqA) { $reqA.Dispose() }
        if ($null -ne $reqB) { $reqB.Dispose() }
        $clientA.Dispose()
        $clientB.Dispose()
    }

    $countPython = 'import sqlite3,sys; c=sqlite3.connect(sys.argv[1]); n=c.execute("SELECT COUNT(*) FROM ClaimMessages WHERE OwnershipClaimId=(SELECT Id FROM OwnershipClaims WHERE Id=? COLLATE NOCASE)",(sys.argv[2],)).fetchone()[0]; print(n); c.close()'

    $countScript = Join-Path $script:tempDirectory 'count-quota.py'
    [IO.File]::WriteAllText(
        $countScript,
        $countPython,
        [Text.UTF8Encoding]::new($false)
    )

    $finalCount = & python $countScript $databaseFile $quotaId

    if ($LASTEXITCODE -ne 0) {
        throw 'Quota database count failed.'
    }

    Write-Host "Final stored message count: $finalCount" -ForegroundColor Cyan

    Check 'Database contains exactly 100 messages' (
        [int]$finalCount -eq 100
    )

    Write-Host 'Parallel quota check completed.' -ForegroundColor Green

    Write-Host '5) Testing concurrent cancellation and message...' -ForegroundColor Cyan

    $raceLost = Make-Report 'Lost' $a 'Sony siyah kulaklik race test'
    $raceFound = Make-Report 'Found' $b 'Sony siyah kulaklik race test'

    $raceClaim = Send-Api 'POST' '/api/v1/claims/' @{
        lostReportId = $raceLost
        foundReportId = $raceFound
    } $a

    Expect-Status 'Create isolated race claim' $raceClaim 201

    $raceId = [string]$raceClaim.Data.id

    $raceClient = [System.Net.Http.HttpClient]::new()
    $cancelReq = $null
    $messageReq = $null
    $cancelRes = $null
    $messageRes = $null

    try {
        $cancelReq = [System.Net.Http.HttpRequestMessage]::new(
            [System.Net.Http.HttpMethod]::Post,
            "$script:baseUrl/api/v1/claims/$raceId/cancel"
        )

        $messageReq = [System.Net.Http.HttpRequestMessage]::new(
            [System.Net.Http.HttpMethod]::Post,
            "$script:baseUrl/api/v1/claims/$raceId/messages/"
        )

        $cancelReq.Headers.Authorization =
            [System.Net.Http.Headers.AuthenticationHeaderValue]::new(
                'Bearer', $a
            )

        $messageReq.Headers.Authorization =
            [System.Net.Http.Headers.AuthenticationHeaderValue]::new(
                'Bearer', $b
            )

        $messageReq.Content = [System.Net.Http.StringContent]::new(
            '{"body":"Race test private message","privacyReviewed":true}',
            [Text.Encoding]::UTF8,
            'application/json'
        )

        $cancelTask = $raceClient.SendAsync($cancelReq)
        $messageTask = $raceClient.SendAsync($messageReq)

        $cancelRes = $cancelTask.GetAwaiter().GetResult()
        $messageRes = $messageTask.GetAwaiter().GetResult()

        $cancelCode = [int]$cancelRes.StatusCode
        $messageCode = [int]$messageRes.StatusCode

        Write-Host "Concurrent cancel HTTP: $cancelCode"
        Write-Host "Concurrent message HTTP: $messageCode"

        Check 'Cancellation succeeds in race' (
            $cancelCode -eq 200
        )

        Check 'Racing message is accepted or rejected by claim state' (
            $messageCode -eq 201 -or $messageCode -eq 409
        )
    }
    finally {
        if ($null -ne $cancelRes) { $cancelRes.Dispose() }
        if ($null -ne $messageRes) { $messageRes.Dispose() }
        if ($null -ne $cancelReq) { $cancelReq.Dispose() }
        if ($null -ne $messageReq) { $messageReq.Dispose() }
        $raceClient.Dispose()
    }

    $raceState = Send-Api 'GET' "/api/v1/claims/$raceId" $null $a

    Expect-Status 'Race claim remains accessible to owner' $raceState 200

    Check 'Race finishes with Cancelled status' (
        $raceState.Data.status -eq 'Cancelled'
    )

    $raceHistory = Send-Api 'GET' (
        "/api/v1/claims/$raceId/messages/"
    ) $null $b

    Expect-Status 'Finder reads cancelled race history' $raceHistory 200

    Check 'Cancelled race conversation is read only' (
        $raceHistory.Data.canSend -eq $false
    )

    $raceCount = & python $countScript $databaseFile $raceId

    if ($LASTEXITCODE -ne 0) {
        throw 'Race message database count failed.'
    }

    $expectedCount = if ($messageCode -eq 201) { 1 } else { 0 }

    Write-Host "Race stored messages: $raceCount"

    Check 'Race message persistence matches HTTP result' (
        [int]$raceCount -eq $expectedCount
    )

    $sendAfterCancel = Send-Api 'POST' (
        "/api/v1/claims/$raceId/messages/"
    ) @{
        body = 'Message after cancellation'
        privacyReviewed = $true
    } $b

    Expect-Status 'New message after race cancellation blocked' `
        $sendAfterCancel 409

    $cancelTwice = Send-Api 'POST' (
        "/api/v1/claims/$raceId/cancel"
    ) $null $a

    Expect-Status 'Repeated race cancellation blocked' `
        $cancelTwice 409

    # Step 35.5.1: structured search must enforce privacy at SQL level.
    # Unique synthetic token prevents collisions with earlier E2E records.
    Write-Host '6) Testing advanced server-side report search filters...' -ForegroundColor Cyan
    $searchToken = 'Filter' + [Guid]::NewGuid().ToString('N').Substring(0, 12)
    $filterFoundId = Make-Report 'Found' $b ($searchToken + ' Sony Kulaklik')
    $filterOwnId = Make-Report 'Lost' $a ($searchToken + ' Own Kulaklik')
    $filterResolvedId = Make-Report 'Found' $c ($searchToken + ' Resolved Kulaklik')
    $filterResolved = Send-Api 'PATCH' ("/api/v1/reports/$filterResolvedId/status") @{
        status = 'Resolved'
    } $c
    Expect-Status 'Mark synthetic comparison report Resolved' $filterResolved 200

    # Derive dates from the persisted synthetic report, not the wall clock;
    # the E2E must also be stable if it happens to cross UTC midnight.
    $filterReport = Send-Api 'GET' ("/api/v1/reports/$filterFoundId") $null $b
    Expect-Status 'Finder reads synthetic report date' $filterReport 200
    $storedOccurred = [DateTimeOffset]::Parse(
        [string]$filterReport.Data.occurredAt,
        [Globalization.CultureInfo]::InvariantCulture)
    $searchDay = $storedOccurred.UtcDateTime.ToString('yyyy-MM-dd')
    $searchPrior = $storedOccurred.UtcDateTime.AddDays(-2).ToString('yyyy-MM-dd')
    $searchNext = $storedOccurred.UtcDateTime.AddDays(2).ToString('yyyy-MM-dd')
    $searchPath = '/api/v1/search/reports'

    Expect-Status 'Anonymous search remains unauthorized' (
        Send-Api 'GET' ($searchPath + '?q=' + $searchToken)) 401
    Expect-Status 'Unfiltered global listing is blocked' (
        Send-Api 'GET' $searchPath $null $a) 400
    Expect-Status 'One-character text search rejected' (
        Send-Api 'GET' ($searchPath + '?q=x') $null $a) 400
    Expect-Status 'Unrecognized report type rejected' (
        Send-Api 'GET' ($searchPath + '?q=' + $searchToken + '&reportType=Delivered') $null $a) 400
    Expect-Status 'Malformed calendar date rejected' (
        Send-Api 'GET' ($searchPath + '?q=' + $searchToken + '&from=2026-02-30') $null $a) 400
    Expect-Status 'Inverted date range rejected' (
        Send-Api 'GET' ($searchPath + '?q=' + $searchToken +
            '&from=' + $searchNext + '&to=' + $searchPrior) $null $a) 400
    Expect-Status 'Unbounded result limit rejected' (
        Send-Api 'GET' ($searchPath + '?q=' + $searchToken + '&limit=51') $null $a) 400

    $filteredPath = $searchPath + '?q=' + $searchToken +
        '&reportType=Found&category=Kulaklik&brand=sony&color=siyah' +
        '&location=kutuphane&from=' + $searchPrior + '&to=' + $searchNext + '&limit=20'
    $filteredResult = Send-Api 'GET' $filteredPath $null $a
    Expect-Status 'Full multi-field search query succeeds' $filteredResult 200
    $filterRows = @($filteredResult.Data)
    Check 'Only visible foreign active item returned after all filters' (
        $filterRows.Count -eq 1 -and $filterRows[0].id -eq $filterFoundId
    )
    $filterJson = $filteredResult.Data | ConvertTo-Json -Depth 5 -Compress
    Check 'Search preview excludes owner, email, description, proof and phone' (
        $filterJson -notmatch '(?i)ownerId|email|description|passwordHash|phone|proof'
    )
    Check 'Filter response exposes report type, category, brand and color' (
        $filterRows[0].reportType -eq 'Found' -and
        $filterRows[0].brand -eq 'Sony' -and
        $filterRows[0].category -eq 'Kulaklik' -and
        $filterRows[0].color -eq 'Siyah'
    )

    $onlyDay = Send-Api 'GET' ($searchPath + '?q=' + $searchToken +
        '&from=' + $searchDay + '&to=' + $searchDay) $null $a
    Expect-Status 'Same-day filter uses UTC calendar dates' $onlyDay 200
    Check 'Same-day range includes synthetic 20-minute-old record' (
        @($onlyDay.Data).Count -eq 1 -and @($onlyDay.Data)[0].id -eq $filterFoundId
    )
    $futureSearch = Send-Api 'GET' ($searchPath + '?q=' + $searchToken +
        '&from=' + $searchNext) $null $a
    Expect-Status 'Future date filter succeeds with empty list' $futureSearch 200
    Check 'Future date excludes earlier synthetic item' (@($futureSearch.Data).Count -eq 0)

    $wrongBrand = Send-Api 'GET' ($searchPath + '?q=' + $searchToken +
        '&brand=Samsung') $null $a
    Expect-Status 'Nonmatching brand filter query succeeds' $wrongBrand 200
    Check 'Wrong brand returns no results' (@($wrongBrand.Data).Count -eq 0)

    $filterOnly = Send-Api 'GET' (
        $searchPath + '?reportType=Found&brand=Sony&limit=1'
    ) $null $a
    Expect-Status 'Filter-only query without text supported' $filterOnly 200
    Check 'Filter-only query always respects limit' (@($filterOnly.Data).Count -le 1)
    Check 'Filter-only result excludes own and resolved reports' (
        @($filterOnly.Data | Where-Object {
            $_.id -eq $filterOwnId -or $_.id -eq $filterResolvedId
        }).Count -eq 0
    )

    Write-Host 'Concurrent cancellation test completed.' -ForegroundColor Green
    Write-Host "SUCCESS: $script:checks automated HTTP/database checks passed." -ForegroundColor Green
    Write-Host 'The production/development SQLite database was not touched.' -ForegroundColor Green
    $script:testSucceeded = $true
}
catch {
    Write-Host ''
    Write-Host ('AUTOMATED TEST FAILED: ' + $_.Exception.Message) -ForegroundColor Red
    Write-Host ('Diagnostic logs: ' + $script:tempDirectory) -ForegroundColor Yellow
    throw
}
finally {
    if ($null -ne $script:appProcess) {
        try {
            if (-not $script:appProcess.HasExited) {
                Stop-Process -Id $script:appProcess.Id -Force -ErrorAction SilentlyContinue
                $null = $script:appProcess.WaitForExit(3000)
            }
        } catch { }
        $script:appProcess.Dispose()
    }
    [Environment]::SetEnvironmentVariable('ConnectionStrings__Default', $oldConnection, 'Process')
    [Environment]::SetEnvironmentVariable('ASPNETCORE_ENVIRONMENT', $oldAspEnv, 'Process')
    [Environment]::SetEnvironmentVariable('DOTNET_ENVIRONMENT', $oldDotnetEnv, 'Process')
    [Environment]::SetEnvironmentVariable('Jwt__Secret', $oldJwtSecret, 'Process')
    foreach ($name in $script:extraEnv.Keys) {
        [Environment]::SetEnvironmentVariable($name, $script:extraEnv[$name], 'Process')
    }
    if ($script:testSucceeded) {
        Remove-Item -Path $script:tempDirectory -Recurse -Force -ErrorAction SilentlyContinue
    }
}
