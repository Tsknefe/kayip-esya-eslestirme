# Phase 5.2: disposable HTTP smoke test for auth throttling (Windows PowerShell 5.1).
# Random loopback port, synthetic accounts, and a separate temporary SQLite DB.
# No real PostgreSQL, user data, or existing project database is accessed.
param([string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$script:server = $null
$script:baseUrl = ''
$script:temp = Join-Path $(if (Test-Path 'D:\') { 'D:\' } else { [IO.Path]::GetTempPath() }) ('KayipEsya-AuthSmoke-' + [guid]::NewGuid().ToString('N'))
$project = Join-Path $RepoRoot 'src\KayipEsya.Api'
$dll = Join-Path $project 'bin\Debug\net10.0\KayipEsya.Api.dll'
$variables = @('Admin__UserIds','Database__Provider','ConnectionStrings__Default','Jwt__Secret',
    'ASPNETCORE_ENVIRONMENT','DOTNET_ENVIRONMENT','ASPNETCORE_URLS','Redis__Enabled',
    'RabbitMq__Enabled','LocalAi__Enabled','Elasticsearch__Enabled',
    'Observability__Enabled','PhotoStorage__Root',
    'StudentApplications__EnableDraftRegistration',
    'Database__ApplyPostgresMigrationsOnStartup',
    'ConnectionStrings__Postgres')
$previous = @{}
foreach ($name in $variables) {
    $previous[$name] = [Environment]::GetEnvironmentVariable($name,'Process')
}
function Assert-Http([string]$name, [int]$actual, [int]$expected) {
    if ($actual -ne $expected) { throw "$name : expected HTTP $expected, got $actual" }
    Write-Host "[OK] $name : HTTP $actual" -ForegroundColor Green
}
function Post-Json([string]$path, [object]$body, [hashtable]$headers = @{}, [string]$method = "POST") {
    $data = ConvertTo-Json -InputObject $body -Compress -Depth 5
    try {
        $response = Invoke-WebRequest -Uri ($script:baseUrl + $path) -Method $method -Headers $headers -ContentType 'application/json' -Body $data -UseBasicParsing -TimeoutSec 12
        return @{ Code = [int]$response.StatusCode; RetryAfter = $response.Headers['Retry-After']; Body = [string]$response.Content }
    }
    catch [System.Net.WebException] {
        $response = $_.Exception.Response
        if ($null -eq $response) { throw }
        try {
            return @{ Code = [int]$response.StatusCode; RetryAfter = $response.Headers['Retry-After']; Body = [string]$response.Content }
        }
        finally { $response.Close() }
    }
}
try {
    if (-not (Test-Path $dll)) {
        throw "API DLL not found. First run: dotnet build .\src\KayipEsya.Api\KayipEsya.Api.csproj"
    }
    New-Item -ItemType Directory -Force -Path $script:temp | Out-Null
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $bytes = New-Object byte[] 48
        $rng.GetBytes($bytes)
        $jwtSecret = [Convert]::ToBase64String($bytes)
    } finally { $rng.Dispose() }

    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $listener.Start()
    try { $port = $listener.LocalEndpoint.Port }
    finally { $listener.Stop() }
    $script:baseUrl = "http://127.0.0.1:$port"

    $adminId = [guid]::NewGuid().ToString()
    $settings = @{
        'Admin__UserIds' = $adminId
        'Database__Provider' = 'Sqlite'
        'ConnectionStrings__Default' = ('Data Source=' + (Join-Path $script:temp 'auth-smoke.db'))
        'Jwt__Secret' = $jwtSecret
        'ASPNETCORE_ENVIRONMENT' = 'Development'
        'DOTNET_ENVIRONMENT' = 'Development'
        'ASPNETCORE_URLS' = $script:baseUrl
        'Redis__Enabled' = 'false'
        'RabbitMq__Enabled' = 'false'
        'LocalAi__Enabled' = 'false'
        'Elasticsearch__Enabled' = 'false'
        'Observability__Enabled' = 'false'
        'PhotoStorage__Root' = (Join-Path $script:temp 'photos')
    }
    foreach ($entry in $settings.GetEnumerator()) {
        [Environment]::SetEnvironmentVariable($entry.Key, $entry.Value, 'Process')
    }
    $env:StudentApplications__EnableDraftRegistration = 'true'
    $env:Database__ApplyPostgresMigrationsOnStartup = 'false'

    $env:ConnectionStrings__Postgres =
        'Host=127.0.0.1;Port=1;Database=isolated;Username=test;Password=test'

    $stdout = Join-Path $script:temp 'api.stdout.log'
    $stderr = Join-Path $script:temp 'api.stderr.log'
    $script:server = Start-Process -FilePath (Get-Command dotnet).Source -ArgumentList @('"' + $dll + '"', '--urls', $script:baseUrl) -WorkingDirectory $project -PassThru -WindowStyle Hidden -RedirectStandardOutput $stdout -RedirectStandardError $stderr

    $ready = $false
    for ($i = 0; $i -lt 80; $i++) {
        if ($script:server.HasExited) { break }
        try {
            $health = Invoke-RestMethod -Uri ($script:baseUrl + '/health') -TimeoutSec 2
            if ($health.status -eq 'ok') { $ready = $true; break }
        } catch {}
        Start-Sleep -Milliseconds 250
    }
    if (-not $ready) {
        if (Test-Path $stderr) { Get-Content $stderr -Tail 20 }
        throw 'Temporary API failed health check'
    }
    Write-Host '[OK] Isolated API healthy; disposable SQLite database' -ForegroundColor Green

    $password = 'synthetic-' + [guid]::NewGuid().ToString('N')

    . (Join-Path $RepoRoot 'tests\e2e\RegistrationEvidenceFixture.ps1')
    $r = Post-Json '/api/v1/auth/register' (Add-TestRegistrationEvidence $script:baseUrl @{
        email = 'admin@example.test'
        displayName = 'Synthetic Admin'
        password = $password
    })
    Assert-Http 'Admin fixture registration' $r.Code 202

    $r = Post-Json '/api/v1/auth/register' (Add-TestRegistrationEvidence $script:baseUrl @{
        email = 'normal@example.test'
        displayName = 'Normal User'
        password = $password
    })
    Assert-Http 'Normal user registration' $r.Code 202

    $dbPath = Join-Path $script:temp 'auth-smoke.db'
    if (!(Test-Path -LiteralPath $dbPath -PathType Leaf)) { throw 'Disposable database missing.' }
    $python = @"
import sqlite3, sys
from pathlib import Path
p = Path(sys.argv[1]).resolve()
with sqlite3.connect(p.as_uri() + '?mode=rw', uri=True) as db:
    db.execute('PRAGMA foreign_keys=ON')
    db.execute('BEGIN')
    db.execute('PRAGMA defer_foreign_keys=ON')
    assert db.execute('SELECT count(*) FROM Users').fetchone()[0] == 2
    assert db.execute('SELECT count(*) FROM RegistrationLegalAcceptances').fetchone()[0] == 2
    old = db.execute('SELECT Id FROM Users WHERE Email=?', ('admin@example.test',)).fetchone()[0]
    new = sys.argv[2].upper()
    assert db.execute('UPDATE Users SET Id=? WHERE Id=?', (new, old)).rowcount == 1
    assert db.execute('UPDATE RegistrationLegalAcceptances SET UserId=? WHERE UserId=?', (new, old)).rowcount == 1
    assert not db.execute('PRAGMA foreign_key_check').fetchall()
print('[OK] Synthetic administrator and legal evidence prepared')
"@
    $python | py -3 - $dbPath $adminId
    if ($LASTEXITCODE -ne 0) { throw 'Synthetic admin preparation failed.' }

    $admin = Post-Json '/api/v1/auth/token' @{
        email = 'admin@example.test'
        password = $password
    }
    Assert-Http 'Admin login' $admin.Code 200

    $normal = Post-Json '/api/v1/auth/token' @{
        email = 'normal@example.test'
        password = $password
    }
    Assert-Http 'Normal login' $normal.Code 200

    $adminToken = ($admin.Body | ConvertFrom-Json).accessToken
    $normalToken = ($normal.Body | ConvertFrom-Json).accessToken

    $adminHeaders = @{ Authorization = "Bearer $adminToken" }
    $normalHeaders = @{ Authorization = "Bearer $normalToken" }

    $adminMe = Invoke-RestMethod `
        -Uri ($script:baseUrl + '/api/v1/admin/me') `
        -Headers $adminHeaders -TimeoutSec 12

    if (-not $adminMe.bootstrapAdministrator) {
        throw 'Bootstrap administrator verification failed.'
    }

    $route = '/api/v1/admin/student-applications'

    function Get-Code(
        [string]$path,
        [hashtable]$headers = @{}
    ) {
        try {
            $response = Invoke-WebRequest `
                -Uri ($script:baseUrl + $path) `
                -Headers $headers `
                -UseBasicParsing -TimeoutSec 12

            return [int]$response.StatusCode
        }
        catch [System.Net.WebException] {
            $response = $_.Exception.Response

            if ($null -eq $response) { throw }

            try {
                return [int]$response.StatusCode
            }
            finally {
                $response.Close()
            }
        }
    }

    $docs = Invoke-RestMethod `
        -Uri ($script:baseUrl + '/api/v1/auth/student-registration-documents') `
        -TimeoutSec 12

    if ($docs.isDraft -ne $true) {
        throw 'Expected isolated draft documents.'
    }

    $student = @{
        studentNumber = '000123456'
        email = 'approval@example.test'
        displayName = 'Approval Student'
        password = $password
        privacyAcknowledged = $true
        termsAccepted = $true
        privacyNoticeVersion = $docs.privacyNotice.version
        privacyNoticeSha256 = $docs.privacyNotice.sha256
        termsVersion = $docs.terms.version
        termsSha256 = $docs.terms.sha256
    }

    $rejected = $student.Clone()
    $rejected.studentNumber = '000123457'
    $rejected.email = 'rejected@example.test'
    $rejected.displayName = 'Rejected Student'

    $r = Post-Json '/api/v1/admin/students' $student
    Assert-Http 'Anonymous direct creation denied' $r.Code 401
    $r = Post-Json '/api/v1/admin/students' $student $normalHeaders
    Assert-Http 'Normal direct creation denied' $r.Code 403
    $r = Post-Json '/api/v1/admin/students' $student $adminHeaders
    Assert-Http 'Legacy direct creation retired' $r.Code 410
    Assert-Http 'Anonymous decision history denied' (Get-Code '/api/v1/admin/student-application-decisions') 401
    Assert-Http 'Normal decision history denied' (Get-Code '/api/v1/admin/student-application-decisions' $normalHeaders) 403

    $r = Post-Json '/api/v1/auth/student-register' $student
    Assert-Http 'First application received' $r.Code 202

    $r = Post-Json '/api/v1/auth/student-register' $rejected
    Assert-Http 'Second application received' $r.Code 202

    $duplicate = $student.Clone()
    $duplicate.password = 'replacement-synthetic-password'

    $r = Post-Json '/api/v1/auth/student-register' $duplicate
    Assert-Http 'Duplicate application response' $r.Code 202

    Assert-Http 'Anonymous list rejected' `
        (Get-Code $route) 401

    Assert-Http 'Normal user list rejected' `
        (Get-Code $route $normalHeaders) 403

    $applicationResponse = Invoke-RestMethod `
        -Uri ($script:baseUrl + $route + '?status=pending') `
        -Headers $adminHeaders -TimeoutSec 12

    $applications = @($applicationResponse)

    if ($applications.Count -ne 2) {
        throw 'Expected exactly two pending applications.'
    }

    foreach ($application in $applications) {
        foreach ($property in $application.PSObject.Properties.Name) {
            if ($property -match 'password|token|secret') {
                throw 'Sensitive credential exposed in application list.'
            }
        }
    }

    Write-Host '[OK] Pending list and credential privacy verified' `
        -ForegroundColor Green

    $approvedId = (
        $applications | Where-Object {
            $_.studentNumber -eq $student.studentNumber
        }
    ).id

    $rejectedId = (
        $applications | Where-Object {
            $_.studentNumber -eq $rejected.studentNumber
        }
    ).id

    if (-not $approvedId -or -not $rejectedId) {
        throw 'Application IDs missing.'
    }

    $approveRoute = "$route/$approvedId/decision"
    $rejectRoute = "$route/$rejectedId/decision"

    $approve = @{
        decision = 'approve'
        identityVerified = $true
        applicantControlVerified = $true
    }

    $r = Post-Json $approveRoute $approve @{} 'PUT'
    Assert-Http 'Anonymous approval rejected' $r.Code 401

    $r = Post-Json $approveRoute $approve $normalHeaders 'PUT'
    Assert-Http 'Normal user approval rejected' $r.Code 403

    $normalMe = Invoke-RestMethod `
        -Uri ($script:baseUrl + '/api/v1/auth/me') `
        -Headers $normalHeaders -TimeoutSec 12

    foreach ($role in @('Staff','Moderator','Administrator')) {
        $r = Post-Json `
            "/api/v1/admin/users/$($normalMe.id)/role" `
            @{ role = $role } `
            $adminHeaders 'PUT'

        Assert-Http "Fixture role assigned: $role" $r.Code 200

        Assert-Http "$role application list rejected" `
            (Get-Code $route $normalHeaders) 403

        $r = Post-Json `
            $approveRoute $approve $normalHeaders 'PUT'

        Assert-Http "$role approval rejected" $r.Code 403
    }

    $r = Post-Json `
        "/api/v1/admin/users/$($normalMe.id)/role" `
        @{ role = 'User' } `
        $adminHeaders 'PUT'

    Assert-Http 'Fixture role restored' $r.Code 200

    $invalid = $approve.Clone()
    $invalid.identityVerified = $false

    $r = Post-Json $approveRoute $invalid $adminHeaders 'PUT'
    Assert-Http 'Identity verification required' $r.Code 400

    $invalid = $approve.Clone()
    $invalid.applicantControlVerified = $false

    $r = Post-Json $approveRoute $invalid $adminHeaders 'PUT'
    Assert-Http 'Applicant control verification required' $r.Code 400

    $r = Post-Json '/api/v1/auth/student-token' @{
        studentNumber = $student.studentNumber
        password = $password
    }

    Assert-Http 'Pending student login rejected' $r.Code 401

    $r = Post-Json $approveRoute $approve $adminHeaders 'PUT'
    Assert-Http 'Authorized approval' $r.Code 200

    $approved = $r.Body | ConvertFrom-Json

    if ($approved.approvedUserId -ne $approvedId) {
        throw 'Approved user identity mismatch.'
    }

    $r = Post-Json $approveRoute $approve $adminHeaders 'PUT'
    Assert-Http 'Repeated approval rejected' $r.Code 409

    $r = Post-Json '/api/v1/auth/student-token' @{
        studentNumber = $student.studentNumber
        password = 'replacement-synthetic-password'
    }

    Assert-Http 'Duplicate replacement password rejected' $r.Code 401

    $r = Post-Json '/api/v1/auth/student-token' @{
        studentNumber = $student.studentNumber
        password = $password
    }

    Assert-Http 'Approved student original password login' $r.Code 200

    $studentToken = ($r.Body | ConvertFrom-Json).accessToken

    if (-not $studentToken) {
        throw 'Approved student JWT missing.'
    }

    $studentHeaders = @{
        Authorization = "Bearer $studentToken"
    }

    $me = Invoke-RestMethod `
        -Uri ($script:baseUrl + '/api/v1/auth/me') `
        -Headers $studentHeaders -TimeoutSec 12

    if ($me.id -ne $approvedId -or $me.isStudent -ne $true) {
        throw 'Approved student identity verification failed.'
    }

    foreach ($role in @('Staff','Moderator','Administrator')) {
        $r = Post-Json "/api/v1/admin/users/$approvedId/role" @{role=$role} $adminHeaders 'PUT'
        Assert-Http "Approved student role $role rejected" $r.Code 409
    }
    $users = Invoke-RestMethod -Uri ($script:baseUrl + '/api/v1/admin/users') -Headers $adminHeaders -TimeoutSec 12
    $studentRows = @($users | Where-Object { $_.id -eq $approvedId })
    if ($studentRows.Count -ne 1 -or $studentRows[0].role -ne 'User') { throw 'Student role changed.' }
    $r = Post-Json '/api/v1/admin/students' $student $studentHeaders
    Assert-Http 'Student direct creation denied' $r.Code 403
    Assert-Http 'Student decision history denied' (Get-Code '/api/v1/admin/student-application-decisions' $studentHeaders) 403
    $duplicateNumber = $student.Clone()
    $duplicateNumber.email = 'different-number-owner@example.test'
    $r = Post-Json '/api/v1/auth/student-register' $duplicateNumber
    Assert-Http 'Existing student number neutral response' $r.Code 202
    $duplicateEmail = $student.Clone()
    $duplicateEmail.studentNumber = '000123459'
    $r = Post-Json '/api/v1/auth/student-register' $duplicateEmail
    Assert-Http 'Existing student email neutral response' $r.Code 202
    $invalidNumber = $student.Clone()
    $invalidNumber.studentNumber = 'ABC123'
    $invalidNumber.email = 'invalid-number@example.test'
    $r = Post-Json '/api/v1/auth/student-register' $invalidNumber
    Assert-Http 'Invalid student number rejected' $r.Code 400

    Assert-Http 'Student cannot list applications' `
        (Get-Code $route $studentHeaders) 403

    $r = Post-Json `
        $rejectRoute `
        @{ decision = 'reject'; reasonCode = 'invalid_reason' } `
        $adminHeaders 'PUT'

    Assert-Http 'Invalid rejection reason rejected' $r.Code 400

    $reject = @{
        decision = 'reject'
        reasonCode = 'identity_not_verified'
    }

    $r = Post-Json $rejectRoute $reject $adminHeaders 'PUT'
    Assert-Http 'Authorized rejection' $r.Code 200

    $r = Post-Json $rejectRoute $approve $adminHeaders 'PUT'
    Assert-Http 'Rejected application cannot be approved' $r.Code 409

    $r = Post-Json '/api/v1/auth/student-token' @{
        studentNumber = $rejected.studentNumber
        password = $password
    }

    Assert-Http 'Rejected student login blocked' $r.Code 401

    $r = Post-Json '/api/v1/auth/token' @{
        email = $student.email
        password = $password
    }

    Assert-Http 'Student email login blocked' $r.Code 401

    $historyResponse = Invoke-RestMethod -Uri ($script:baseUrl + '/api/v1/admin/student-application-decisions?limit=20') -Headers $adminHeaders -TimeoutSec 12
    $history = @($historyResponse)
    if ($history.Count -ne 2) { throw 'Expected exactly two decision history entries.' }
    foreach ($entry in $history) {
        if ($entry.reviewedByUserId -ne $adminId -or $entry.reviewerDisplayName -ne 'Synthetic Admin' -or !$entry.reviewedAtUtc) { throw 'Decision reviewer or date mismatch.' }
        if (@($entry.PSObject.Properties.Name | Where-Object { $_ -match 'password|token|secret|email|studentNumber|^displayName$' }).Count -ne 0) { throw 'Unexpected applicant data in history.' }
    }
    if (@($history | Where-Object { $_.applicationId -eq $approvedId -and $_.decisionReasonCode -eq 'verified' }).Count -ne 1 -or
        @($history | Where-Object { $_.applicationId -eq $rejectedId -and $_.decisionReasonCode -eq 'identity_not_verified' }).Count -ne 1) { throw 'Decision history mismatch.' }
    Write-Host '[OK] Both decision history entries, reviewer and data minimization verified' -ForegroundColor Green

    $auditResponse = Invoke-RestMethod `
        -Uri ($script:baseUrl + '/api/v1/admin/audit') `
        -Headers $adminHeaders -TimeoutSec 12

    $audit = @($auditResponse)

    $entries = @($audit | Where-Object {
        $_.action -eq 'student_application_approved' -and
        $_.targetUserId -eq $approvedId -and
        $_.actorId -eq $adminId
    })

    if ($entries.Count -ne 1) {
        throw 'Approval audit verification failed.'
    }

    Write-Host '[OK] Approval audit verified' -ForegroundColor Green

    $python = @"
import sqlite3
import sys
from pathlib import Path

path = Path(sys.argv[1]).resolve()

with sqlite3.connect(path.as_uri() + "?mode=ro", uri=True) as db:
    db.row_factory = sqlite3.Row

    rows = db.execute(
        'SELECT * FROM "StudentApplications"'
    ).fetchall()

    assert len(rows) == 2

    applications = {
        row["Status"]: row for row in rows
    }

    approved = applications[1]
    rejected = applications[2]

    for row in rows:
        assert row["PasswordHash"] is None
        assert row["ReviewedAtUtc"]
        assert row["ReviewedByUserId"].lower() == sys.argv[2].lower()

    assert approved["ApprovedUserId"].lower() == approved["Id"].lower()
    assert approved["DecisionReasonCode"] == "verified"

    assert rejected["ApprovedUserId"] is None
    assert rejected["DecisionReasonCode"] == "identity_not_verified"

    users = db.execute(
        'SELECT * FROM "Users" WHERE "StudentNumber" IS NOT NULL'
    ).fetchall()

    assert len(users) == 1
    user = users[0]

    assert user["Id"].lower() == approved["Id"].lower()
    assert user["StudentNumber"] == "000123456"
    assert user["PasswordHash"]

    legal = db.execute(
        'SELECT * FROM "RegistrationLegalAcceptances"'
    ).fetchall()

    assert len(legal) == 3
    all_users = db.execute('SELECT Id FROM Users').fetchall()
    assert len(all_users) == 3
    assert {r['UserId'].lower() for r in legal} == {r['Id'].lower() for r in all_users}
    acceptance = next(r for r in legal if r['UserId'].lower() == user['Id'].lower())

    assert acceptance["UserId"].lower() == user["Id"].lower()

    for column in (
        "PrivacyNoticeVersion",
        "PrivacyNoticeSha256",
        "TermsVersion",
        "TermsSha256",
        "PrivacyAcknowledgedAtUtc",
        "TermsAcceptedAtUtc"
    ):
        assert acceptance[column] == approved[column], column

    assert db.execute(
        'PRAGMA integrity_check'
    ).fetchone()[0] == "ok"

    assert not db.execute(
        'PRAGMA foreign_key_check'
    ).fetchall()

print("[OK] Approval and rejection states verified")
print("[OK] Completed application password hashes cleared")
print("[OK] Exactly one student account created")
print("[OK] Original legal acceptance evidence transferred")
print("[OK] Reviewer identity and rejection reason preserved")
print("[OK] Database integrity verified")
"@

    $python | py -3 - $dbPath $adminId

    if ($LASTEXITCODE -ne 0) {
        throw 'Application persistence verification failed.'
    }

    Write-Host 'STUDENT APPLICATION REVIEW SMOKE PASSED' `
        -ForegroundColor Green
}
finally {
    if ($null -ne $script:server) {
        try {
            if (-not $script:server.HasExited) {
                Stop-Process -Id $script:server.Id -Force -ErrorAction SilentlyContinue
                $null = $script:server.WaitForExit(5000)
            }
        } finally { $script:server.Dispose() }
    }
    foreach ($name in $variables) {
        [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process')
    }
    if (Test-Path $script:temp) {
        Remove-Item $script:temp -Force -Recurse -ErrorAction SilentlyContinue
    }
}
