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
    'Observability__Enabled','PhotoStorage__Root')
$previous = @{}
foreach ($name in $variables) {
    $previous[$name] = [Environment]::GetEnvironmentVariable($name,'Process')
}
function Assert-Http([string]$name, [int]$actual, [int]$expected) {
    if ($actual -ne $expected) { throw "$name : expected HTTP $expected, got $actual" }
    Write-Host "[OK] $name : HTTP $actual" -ForegroundColor Green
}
function Post-Json([string]$path, [object]$body, [hashtable]$headers = @{}) {
    $data = ConvertTo-Json -InputObject $body -Compress -Depth 5
    try {
        $response = Invoke-WebRequest -Uri ($script:baseUrl + $path) -Method POST -Headers $headers -ContentType 'application/json' -Body $data -UseBasicParsing -TimeoutSec 12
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

    $r = Post-Json '/api/v1/auth/register' @{
        email = 'admin@example.test'
        displayName = 'Synthetic Admin'
        password = $password
    }
    Assert-Http 'Admin fixture registration' $r.Code 202

    $r = Post-Json '/api/v1/auth/register' @{
        email = 'normal@example.test'
        displayName = 'Normal User'
        password = $password
    }
    Assert-Http 'Normal user registration' $r.Code 202

    $dbPath = Join-Path $script:temp 'auth-smoke.db'

    if (-not (Test-Path $dbPath -PathType Leaf)) {
        throw 'Disposable database missing.'
    }

    $python = @"
import sqlite3
import sys

with sqlite3.connect(sys.argv[1]) as db:
    result = db.execute(
        'UPDATE Users SET Id = ? WHERE Email = ?',
        (sys.argv[2].upper(), 'admin@example.test')
    )
    assert result.rowcount == 1
"@

    $python | py -3 - $dbPath $adminId

    if ($LASTEXITCODE -ne 0) {
        throw 'Synthetic admin preparation failed.'
    }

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

    $student = @{
        studentNumber = '000987654'
        email = 'student@example.test'
        displayName = 'Synthetic Student'
        password = $password
    }

    $r = Post-Json '/api/v1/admin/students' $student
    Assert-Http 'Anonymous creation rejected' $r.Code 401

    $r = Post-Json '/api/v1/admin/students' $student $normalHeaders
    Assert-Http 'Normal user creation rejected' $r.Code 403

    $r = Post-Json '/api/v1/admin/students' $student $adminHeaders
    Assert-Http 'Admin student creation' $r.Code 201

    $studentId = ($r.Body | ConvertFrom-Json).id

    if (-not $studentId) {
        throw 'Student ID missing.'
    }

    foreach ($role in @('Staff','Moderator','Administrator')) {
        try {
            $response = Invoke-WebRequest `
                -Uri ($script:baseUrl + "/api/v1/admin/users/$studentId/role") `
                -Method PUT `
                -Headers $adminHeaders `
                -ContentType 'application/json' `
                -Body (ConvertTo-Json @{ role = $role }) `
                -UseBasicParsing -TimeoutSec 12

            $code = [int]$response.StatusCode
        }
        catch [System.Net.WebException] {
            $response = $_.Exception.Response
            if ($null -eq $response) { throw }

            try {
                $code = [int]$response.StatusCode
            }
            finally {
                $response.Close()
            }
        }

        Assert-Http "Student role $role rejected" $code 409
    }

    $users = Invoke-RestMethod `
        -Uri ($script:baseUrl + '/api/v1/admin/users') `
        -Headers $adminHeaders -TimeoutSec 12

    $createdStudent = @($users | Where-Object {
        $_.id -eq $studentId
    })

    if ($createdStudent.Count -ne 1 -or
        $createdStudent[0].role -ne 'User') {
        throw 'Student role was unexpectedly changed.'
    }

    Write-Host '[OK] Student role preserved' -ForegroundColor Green

    $duplicate = $student.Clone()
    $duplicate.email = 'second@example.test'

    $r = Post-Json '/api/v1/admin/students' $duplicate $adminHeaders
    Assert-Http 'Duplicate student number rejected' $r.Code 409

    $duplicate = $student.Clone()
    $duplicate.studentNumber = '000987655'

    $r = Post-Json '/api/v1/admin/students' $duplicate $adminHeaders
    Assert-Http 'Duplicate email rejected' $r.Code 409

    $invalid = $student.Clone()
    $invalid.studentNumber = 'ABC123'
    $invalid.email = 'invalid@example.test'

    $r = Post-Json '/api/v1/admin/students' $invalid $adminHeaders
    Assert-Http 'Invalid student number rejected' $r.Code 400

    $login = Post-Json '/api/v1/auth/student-token' @{
        studentNumber = $student.studentNumber
        password = $password
    }
    Assert-Http 'Created student login' $login.Code 200

    $studentToken = ($login.Body | ConvertFrom-Json).accessToken
    $studentHeaders = @{ Authorization = "Bearer $studentToken" }

    $me = Invoke-RestMethod `
        -Uri ($script:baseUrl + '/api/v1/auth/me') `
        -Headers $studentHeaders -TimeoutSec 12

    if ($me.id -ne $studentId) {
        throw 'Student identity mismatch.'
    }

    $r = Post-Json '/api/v1/admin/students' $duplicate $studentHeaders
    Assert-Http 'Student cannot create accounts' $r.Code 403

    $r = Post-Json '/api/v1/auth/token' @{
        email = $student.email
        password = $password
    }
    Assert-Http 'Student email login rejected' $r.Code 401

    $audit = Invoke-RestMethod `
        -Uri ($script:baseUrl + '/api/v1/admin/audit') `
        -Headers $adminHeaders -TimeoutSec 12

    $entries = @($audit | Where-Object {
        $_.action -eq 'student_account_created' -and
        $_.targetUserId -eq $studentId
    })

    if ($entries.Count -ne 1 -or $entries[0].actorId -ne $adminId) {
        throw 'Student audit verification failed.'
    }

    Write-Host '[OK] Student creation audit verified' -ForegroundColor Green
    Write-Host 'STUDENT PROVISIONING SMOKE PASSED' -ForegroundColor Green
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
