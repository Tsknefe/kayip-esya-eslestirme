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
$script:tempDirectory = Join-Path ([IO.Path]::GetTempPath()) ('KayipEsya-MessageMutation-Race-' + [Guid]::NewGuid().ToString('N'))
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
    $raceCode = @'
import concurrent.futures, datetime, json, os, pathlib, sqlite3, threading, urllib.error, urllib.parse, urllib.request, uuid
# Read the ephemeral configuration from the child process environment.
# Avoid native PowerShell pipeline stdin behavior on hosted Windows runners.
cfg=json.loads(os.environ.pop('KAYIPESYA_RACE_SMOKE_CONFIG'))
base=cfg['base']
u=urllib.parse.urlparse(base)
assert u.scheme=='http' and u.hostname=='127.0.0.1' and u.port and u.port not in (5080,5173,5183,5184,5185,5186,5187,5188)
p=pathlib.Path(cfg['db']).resolve()
assert p.name=='e2e.db' and p.parent.name.startswith('KayipEsya-MessageMutation-Race-') and p.is_file()
checks=0
def check(label,condition):
    global checks
    if not condition: raise AssertionError(label)
    checks+=1
    print('[OK] '+label,flush=True)
def call(method,path,payload=None):
    data=None if payload is None else json.dumps(payload).encode('utf-8')
    req=urllib.request.Request(base+path,data=data,method=method,headers={'Authorization':'Bearer '+cfg['token'],'Content-Type':'application/json'})
    try:
        with urllib.request.urlopen(req,timeout=30) as r:
            raw=r.read(); return r.status,json.loads(raw) if raw else None
    except urllib.error.HTTPError as e:
        e.close(); return e.code,None

def race(left,right):
    barrier=threading.Barrier(2,timeout=10)
    def run(args):
        barrier.wait(); return call(*args)
    with concurrent.futures.ThreadPoolExecutor(max_workers=2) as ex:
        a=ex.submit(run,left); b=ex.submit(run,right)
        return [a.result(timeout=40),b.result(timeout=40)]

def row(table,mid):
    with sqlite3.connect(str(p),timeout=10) as db:
        rows=db.execute(f'SELECT "Body","Revision","EditedAtUtc","DeletedAtUtc" FROM "{table}" WHERE lower("Id")=lower(?)',(mid,)).fetchall()
    assert len(rows)==1
    return rows[0]

def exercise(label,chat,table,fk,is_claim):
    def send(body):
        payload={'body':body}
        if is_claim: payload.update(privacyReviewed=True,messageId=str(uuid.uuid4()))
        return call('POST',chat,payload)
    def patch(body,revision=0):
        payload={'body':body,'revision':revision}
        if is_claim: payload['privacyReviewed']=True
        return payload
    def path(mid): return chat.rstrip('/')+'/'+mid
    status,m=send('Initial race message')
    check(label+' first message created',status==201 and m['revision']==0)
    mid=m['id']; url=path(mid)
    results=race(('PATCH',url,patch('First edit text')),('PATCH',url,patch('Second edit text')))
    check(label+' concurrent edits: 200 and 409',sorted(x[0] for x in results)==[200,409])
    winner=next(x[1] for x in results if x[0]==200)
    stored=row(table,mid)
    check(label+' single revision increment and winner persisted',stored[1]==1 and stored[0]==winner['body'] and stored[2] and stored[3] is None)
    status,m=send('Initial edit delete race')
    check(label+' second message created',status==201 and m['revision']==0)
    second=m['id']; url2=path(second)
    results=race(('PATCH',url2,patch('Updated race text')),('DELETE',url2+'?revision=0',None))
    check(label+' edit/delete race: 200 and 409',sorted(x[0] for x in results)==[200,409])
    stored=row(table,second)
    winner=next(x[1] for x in results if x[0]==200)
    check(label+' race winner persisted exactly once',stored[1]==1 and stored[0]==winner['body'] and (stored[3] is not None)==bool(winner.get('deletedAtUtc')) and (stored[0]=='' if stored[3] else stored[0]=='Updated race text'))
    # Seed ONLY the disposable DB, with the actual stored parent and sender IDs.
    with sqlite3.connect(str(p),timeout=10) as db:
        db.execute('PRAGMA foreign_keys=ON')
        parent,sender=db.execute(f'SELECT "{fk}","SenderId" FROM "{table}" WHERE lower("Id")=lower(?)',(mid,)).fetchone()
        count=db.execute(f'SELECT count(*) FROM "{table}" WHERE "{fk}"=?',(parent,)).fetchone()[0]
        assert count==2
        now=datetime.datetime.now(datetime.timezone.utc).strftime('%Y-%m-%d %H:%M:%S')
        db.executemany(f'INSERT INTO "{table}" ("Id","{fk}","SenderId","Body","CreatedAtUtc","Revision") VALUES (?,?,?,?,?,0)',[(str(uuid.uuid4()).upper(),parent,sender,'Synthetic quota fixture',now) for _ in range(100-count)])
    status,deleted=call('DELETE',url+'?revision=1')
    check(label+' delete at quota succeeds',status==200 and deleted['revision']==2 and deleted['body']=='')
    check(label+' deleted content remains empty',row(table,mid)[0]=='' and row(table,mid)[3] is not None)
    status,_=send('Attempt to bypass quota')
    check(label+' tombstone does not free quota: 409',status==409)
    with sqlite3.connect(str(p),timeout=10) as db:
        n=db.execute(f'SELECT count(*) FROM "{table}" WHERE "{fk}"=?',(parent,)).fetchone()[0]
    check(label+' exactly 100 stored messages',n==100)

exercise('Claim',cfg['claim'],'ClaimMessages','OwnershipClaimId',True)
exercise('Pickup',cfg['pickup'],'PickupConversationMessages','PickupConversationId',False)
with sqlite3.connect(str(p),timeout=10) as db:
    check('SQLite integrity and foreign keys',db.execute('PRAGMA integrity_check').fetchone()[0]=='ok' and not db.execute('PRAGMA foreign_key_check').fetchall())
assert checks==21,checks
print('SUCCESS: 21 race/quota HTTP and database checks passed.',flush=True)
'@
    $racePath = Join-Path $script:tempDirectory 'race.py'
    [IO.File]::WriteAllText($racePath,$raceCode,[Text.UTF8Encoding]::new($false))
    $cfg = @{base=$script:baseUrl;db=$databaseFile;token=$a;claim=$chat;pickup=$pickup} | ConvertTo-Json -Compress
    # Pass only the temporary test configuration, without logging it or
    # storing the bearer token in a file or process command line.
    $configName = 'KAYIPESYA_RACE_SMOKE_CONFIG'
    $previousConfig = [Environment]::GetEnvironmentVariable($configName, 'Process')
    try {
        [Environment]::SetEnvironmentVariable($configName, $cfg, 'Process')
        & $python.Source $racePath
        if ($LASTEXITCODE -ne 0) { throw 'Message race/quota checks failed.' }
    }
    finally {
        [Environment]::SetEnvironmentVariable($configName, $previousConfig, 'Process')
    }
    $script:checks += 21
    Write-Host 'MESSAGE MUTATION RACE AND QUOTA SQLITE PASSED' -ForegroundColor Green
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
