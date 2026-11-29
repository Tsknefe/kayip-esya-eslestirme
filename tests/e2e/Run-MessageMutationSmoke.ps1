# Kayip Esya - automated API end-to-end smoke tests.
# Windows PowerShell 5.1 / PowerShell 7; .NET 10. No extra NuGet packages.
# Uses a disposable SQLite database. Does not alter the project's real database.
param(
    [string]$RepoRoot = (Join-Path $env:USERPROFILE 'Desktop\kayip-esya-eslestirme')
)

$ErrorActionPreference = 'Stop'

if ($env:PYTHONOPTIMIZE) {
    throw 'Python assertions must be enabled.'
}
$script:checks = 0
$script:appProcess = $null
$script:testSucceeded = $false
$script:tempDirectory = Join-Path ([IO.Path]::GetTempPath()) ('KayipEsya-MessageMutation-' + [Guid]::NewGuid().ToString('N'))
$oldConnection = [Environment]::GetEnvironmentVariable('ConnectionStrings__Default', 'Process')
$oldAspEnv = [Environment]::GetEnvironmentVariable('ASPNETCORE_ENVIRONMENT', 'Process')
$oldDotnetEnv = [Environment]::GetEnvironmentVariable('DOTNET_ENVIRONMENT', 'Process')
$oldJwtSecret = [Environment]::GetEnvironmentVariable('Jwt__Secret', 'Process')
# Always isolate the child test API from a developer's live PostgreSQL / workers.
$script:extraEnv = @{}
foreach ($name in @('StudentApplications__EnableDraftRegistration','Database__Provider','Redis__Enabled','RabbitMq__Enabled',
    'Elasticsearch__Enabled','Observability__Enabled','PhotoStorage__Root',
    'LocalAi__Enabled','LocalAi__BaseUrl')) {
    $script:extraEnv[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
}


function Check([string]$Label, [bool]$Condition) {
    if (-not $Condition) { throw "TEST FAILED: $Label" }
    $script:checks++
    Write-Host ('  [OK] ' + $Label) -ForegroundColor Green
}

. (Join-Path $PSScriptRoot 'RegistrationEvidenceFixture.ps1')
function Send-Api([string]$Method, [string]$Path, [object]$Payload = $null, [string]$Token = '') {
    if ($Method -eq 'POST' -and $Path -ceq '/api/v1/auth/register') {
        $Payload = Add-TestRegistrationEvidence $script:baseUrl $Payload
    }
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
    Expect-Status "Register $DisplayName" $register 202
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
    $env:StudentApplications__EnableDraftRegistration = 'true'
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

    Write-Host '3) Claim and pickup message mutation HTTP checks' -ForegroundColor Cyan
    $suffix = [Guid]::NewGuid().ToString('N').Substring(0,12)
    $mailA = "lost-$suffix@example.test"
    $mailB = "found-$suffix@example.test"
    $mailC = "stranger-$suffix@example.test"
    $a = Register-And-Login $mailA 'LostOwner'
    $b = Register-And-Login $mailB 'FoundOwner'
    $c = Register-And-Login $mailC 'Stranger'
    $lost = Make-Report 'Lost' $a 'Test kayip kulaklik'
    $found = Make-Report 'Found' $b 'Test bulunan kulaklik'
    $claim = Send-Api 'POST' '/api/v1/claims/' @{lostReportId=$lost;foundReportId=$found} $a
    Expect-Status 'Create claim' $claim 201
    $claimId = [string]$claim.Data.id
    $chat = "/api/v1/claims/$claimId/messages/"
    $mid = [guid]::NewGuid().ToString('D')
    $payload = @{body='Original synthetic text';privacyReviewed=$true;messageId=$mid}
    $sent = Send-Api 'POST' $chat $payload $a
    Expect-Status 'Claim send' $sent 201
    Check 'Initial claim revision' ($sent.Data.revision -eq 0 -and $null -eq $sent.Data.deletedAtUtc -and $null -eq $sent.Data.editedAtUtc)
    $url = $chat + $mid
    $edit = @{body='Updated synthetic text';privacyReviewed=$true;revision=0}
    Expect-Status 'Anonymous claim edit denied' (Send-Api 'PATCH' $url $edit) 401
    Expect-Status 'Outsider claim edit denied' (Send-Api 'PATCH' $url $edit $c) 404
    Expect-Status 'Other participant claim edit denied' (Send-Api 'PATCH' $url $edit $b) 404
    Expect-Status 'Other participant claim delete denied' (Send-Api 'DELETE' ($url+'?revision=0') $null $b) 404
    Expect-Status 'Claim missing revision denied' (Send-Api 'PATCH' $url @{body='Another text';privacyReviewed=$true} $a) 400
    Expect-Status 'Claim privacy acknowledgement required' (Send-Api 'PATCH' $url @{body='Another text';revision=0;privacyReviewed=$false} $a) 400
    Expect-Status 'Claim sensitive edit denied' (Send-Api 'PATCH' $url @{body='Contact test@example.com';revision=0;privacyReviewed=$true} $a) 400
    $edited = Send-Api 'PATCH' $url $edit $a
    Expect-Status 'Claim edit succeeds' $edited 200
    Check 'Claim edit metadata and identity' ($edited.Data.revision -eq 1 -and $edited.Data.body -ceq $edit.body -and $edited.Data.editedAtUtc -and [string]$edited.Data.id -ieq $mid)
    Expect-Status 'Claim stale edit denied' (Send-Api 'PATCH' $url $edit $a) 409
    Expect-Status 'Claim original send replay after edit denied' (Send-Api 'POST' $chat $payload $a) 409
    $peer = Send-Api 'GET' $chat $null $b
    Expect-Status 'Claim peer reads edited text' $peer 200
    Check 'Claim peer sees current revision' ($peer.Data.messages[0].body -ceq $edit.body -and $peer.Data.messages[0].revision -eq 1)
    Expect-Status 'Claim stale delete denied' (Send-Api 'DELETE' ($url+'?revision=0') $null $a) 409
    $deleted = Send-Api 'DELETE' ($url+'?revision=1') $null $a
    Expect-Status 'Claim delete succeeds' $deleted 200
    Check 'Claim tombstone' ($deleted.Data.body -ceq '' -and $deleted.Data.revision -eq 2 -and $deleted.Data.deletedAtUtc)
    Expect-Status 'Claim deleted message cannot be edited' (Send-Api 'PATCH' $url @{body='Restored text';revision=2;privacyReviewed=$true} $a) 409
    Expect-Status 'Claim original send replay after delete denied' (Send-Api 'POST' $chat $payload $a) 409
    $peer = Send-Api 'GET' $chat $null $b
    Expect-Status 'Claim peer reads tombstone' $peer 200
    Check 'Claim peer sees no old body' (@($peer.Data.messages).Count -eq 1 -and $peer.Data.messages[0].body -ceq '' -and $peer.Data.messages[0].revision -eq 2 -and $peer.Data.messages[0].deletedAtUtc)
    $replyId=[guid]::NewGuid().ToString('D')
    Expect-Status 'Finder sends own message' (Send-Api 'POST' $chat @{body='Finder synthetic text';privacyReviewed=$true;messageId=$replyId} $b) 201
    Expect-Status 'Claim cancellation' (Send-Api 'POST' "/api/v1/claims/$claimId/cancel" $null $a) 200
    Expect-Status 'Closed claim mutation denied' (Send-Api 'DELETE' ($chat+$replyId+'?revision=0') $null $b) 409

    # Only the disposable SQLite DB is seeded. Existing APIs and databases are not used.
    $locationId = [guid]::NewGuid().ToString('D').ToUpperInvariant()
    $python = Get-Command python -ErrorAction Stop
    $seed = @'
import sqlite3, sys, uuid, pathlib, datetime
p=pathlib.Path(sys.argv[1]).resolve()
assert p.name == 'e2e.db' and p.parent.name.startswith('KayipEsya-MessageMutation-') and p.is_file()
with sqlite3.connect(str(p),timeout=10) as db:
    db.execute('PRAGMA foreign_keys=ON')
    assert db.execute('SELECT COUNT(*) FROM "Users"').fetchone()[0] == 3
    a,b=[db.execute('SELECT "Id" FROM "Users" WHERE lower("Email")=lower(?)',(email,)).fetchone()[0] for email in sys.argv[2:4]]
    loc=sys.argv[4]
    now=datetime.datetime.now(datetime.timezone.utc).strftime('%Y-%m-%d %H:%M:%S')
    db.execute('UPDATE "Users" SET "Role"=1 WHERE "Id"=?',(b,))
    db.execute('INSERT INTO "PickupLocations" ("Id","Name","BuildingName","Latitude","Longitude","IsVerified","IsActive","CreatedAtUtc") VALUES (?,?,?,?,?,?,?,?)',(loc,'Synthetic point','Synthetic building',38.0,32.0,1,1,now))
    db.execute('INSERT INTO "PickupLocationStaff" ("Id","PickupLocationId","UserId","AssignedByUserId","IsActive","AssignedAtUtc") VALUES (?,?,?,?,?,?)',(str(uuid.uuid4()).upper(),loc,b,a,1,now))
    assert db.execute('PRAGMA foreign_key_check').fetchall()==[]
'@
    $seedPath = Join-Path $script:tempDirectory 'seed.py'
    [IO.File]::WriteAllText($seedPath, $seed, [Text.UTF8Encoding]::new($false))
    & $python.Source $seedPath $databaseFile $mailA $mailB $locationId
    if ($LASTEXITCODE -ne 0) { throw 'Pickup fixture seed failed.' }
    $conv = Send-Api 'POST' '/api/v1/pickup-conversations/' @{pickupLocationId=$locationId} $a
    Expect-Status 'Pickup conversation start' $conv 201
    $convId = [string]$conv.Data.id
    $pickup = "/api/v1/pickup-conversations/$convId/messages"
    $pmsg = Send-Api 'POST' $pickup @{body='Pickup original text'} $a
    Expect-Status 'Pickup requester sends' $pmsg 201
    $pickupMessageId = [string]$pmsg.Data.id
    $purl = "$pickup/$pickupMessageId"
    $pedit = @{body='Pickup updated text';revision=0}
    Expect-Status 'Pickup outsider edit denied' (Send-Api 'PATCH' $purl $pedit $c) 404
    Expect-Status 'Pickup staff cannot edit requester message' (Send-Api 'PATCH' $purl $pedit $b) 404
    Expect-Status 'Pickup staff cannot delete requester message' (Send-Api 'DELETE' ($purl+'?revision=0') $null $b) 404
    Expect-Status 'Pickup sensitive edit denied' (Send-Api 'PATCH' $purl @{body='Contact test@example.com';revision=0} $a) 400
    $pedited = Send-Api 'PATCH' $purl $pedit $a
    Expect-Status 'Pickup edit succeeds' $pedited 200
    Check 'Pickup edit metadata' ($pedited.Data.body -ceq $pedit.body -and $pedited.Data.revision -eq 1 -and $pedited.Data.editedAtUtc)
    Expect-Status 'Pickup stale edit denied' (Send-Api 'PATCH' $purl $pedit $a) 409
    $pdeleted = Send-Api 'DELETE' ($purl+'?revision=1') $null $a
    Expect-Status 'Pickup delete succeeds' $pdeleted 200
    Check 'Pickup tombstone' ($pdeleted.Data.body -ceq '' -and $pdeleted.Data.revision -eq 2 -and $pdeleted.Data.deletedAtUtc)
    Expect-Status 'Pickup deleted edit denied' (Send-Api 'PATCH' $purl @{body='Restored text';revision=2} $a) 409
    $staffMsg = Send-Api 'POST' $pickup @{body='Staff synthetic reply'} $b
    Expect-Status 'Assigned staff sends own message' $staffMsg 201
    $staffUrl = "$pickup/$($staffMsg.Data.id)"
    Expect-Status 'Requester cannot delete staff message' (Send-Api 'DELETE' ($staffUrl+'?revision=0') $null $a) 404
    $staffEdit = Send-Api 'PATCH' $staffUrl @{body='Staff updated reply';revision=0} $b
    Expect-Status 'Staff edits own message' $staffEdit 200
    $staffView = Send-Api 'GET' $pickup $null $b
    Expect-Status 'Staff sees tombstone and edited own reply' $staffView 200
    $tomb = @($staffView.Data | Where-Object { [string]$_.id -ieq $pickupMessageId })
    Check 'Pickup peer sees no deleted content' ($tomb.Count -eq 1 -and $tomb[0].body -ceq '' -and $tomb[0].deletedAtUtc)
    $verify = @'
import sqlite3,sys,pathlib
p=pathlib.Path(sys.argv[1]).resolve()
assert p.name=='e2e.db' and p.parent.name.startswith('KayipEsya-MessageMutation-') and p.is_file()
with sqlite3.connect(str(p),timeout=10) as db:
    for table,mid in [('ClaimMessages',sys.argv[2]),('PickupConversationMessages',sys.argv[3])]:
        rows=db.execute(f'SELECT "Body","Revision","EditedAtUtc","DeletedAtUtc" FROM "{table}" WHERE lower("Id")=lower(?)',(mid,)).fetchall()
        assert len(rows)==1 and rows[0][0]=='' and rows[0][1]==2 and rows[0][2] and rows[0][3],table
    assert db.execute('PRAGMA integrity_check').fetchone()[0]=='ok'
    assert db.execute('PRAGMA foreign_key_check').fetchall()==[]
    assert db.execute('UPDATE "PickupLocationStaff" SET "IsActive"=0 WHERE lower("PickupLocationId")=lower(?)',(sys.argv[4],)).rowcount==1
'@
    $verifyPath = Join-Path $script:tempDirectory 'verify.py'
    [IO.File]::WriteAllText($verifyPath, $verify, [Text.UTF8Encoding]::new($false))
    & $python.Source $verifyPath $databaseFile $mid $pickupMessageId $locationId
    if ($LASTEXITCODE -ne 0) { throw 'Tombstone persistence or fixture revocation failed.' }
    Check 'Both deleted bodies empty in database; integrity verified' $true
    Expect-Status 'Revoked staff cannot edit own message' (Send-Api 'PATCH' $staffUrl @{body='Revoked staff text';revision=1} $b) 404
    $last = Send-Api 'POST' $pickup @{body='Before close'} $a
    Expect-Status 'Requester sends before close' $last 201
    Expect-Status 'Requester closes pickup conversation' (Send-Api 'PATCH' "/api/v1/pickup-conversations/$convId/close" $null $a) 200
    Expect-Status 'Closed pickup edit denied' (Send-Api 'PATCH' "$pickup/$($last.Data.id)" @{body='After close';revision=0} $a) 409
    Write-Host 'MESSAGE MUTATION SQLITE SMOKE PASSED' -ForegroundColor Green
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
