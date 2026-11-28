# Phase 5.23B.3: run the existing ownership/lifecycle HTTP fixture on disposable PostgreSQL.
# Never targets Compose, a real connection string or a persistent data volume.
param([string]$RepoRoot=(Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path)
$ErrorActionPreference = 'Stop'
$name = 'ke-pg523-' + [Guid]::NewGuid().ToString('N').Substring(0,16)
$created = $false
$passed = $false
$keys = @('POSTGRES_PASSWORD','P02_TEST_POSTGRES_SOCKET','P02_TEST_POSTGRES_TCP_PORT',
    'P02_TEST_POSTGRES_TCP_PASSWORD','P02_TEST_POSTGRES_TCP_MARKER')
$previous = @{}
foreach ($key in $keys) { $previous[$key] = [Environment]::GetEnvironmentVariable($key,'Process') }

function New-HexSecret {
    $bytes = New-Object byte[] 32
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes); return (-join ($bytes | ForEach-Object { $_.ToString('x2') })) }
    finally { $rng.Dispose() }
}

try {
    $project = Join-Path $RepoRoot 'tests\KayipEsya.Tests\KayipEsya.Tests.csproj'
    if (-not (Test-Path -LiteralPath $project -PathType Leaf)) { throw 'Test project missing.' }
    & docker info --format '{{.ServerVersion}}' *> $null
    if ($LASTEXITCODE -ne 0) { throw 'Docker Desktop is not running.' }
    & docker image inspect postgres:17-alpine *> $null
    if ($LASTEXITCODE -ne 0) { throw 'postgres:17-alpine is not locally available; no pull attempted.' }

    $password = New-HexSecret
    $marker = New-HexSecret
    $env:POSTGRES_PASSWORD = $password
    $run = @('run','--detach','--rm','--pull','never','--name',$name,
        '--label','com.kayipesya.scope=isolated-pg-lifecycle-test',
        '--publish','127.0.0.1::5432',
        '--tmpfs','/var/lib/postgresql/data:rw,size=512m,mode=0700',
        '--env','POSTGRES_USER=postgres','--env','POSTGRES_DB=p02_synthetic',
        '--env','POSTGRES_PASSWORD','postgres:17-alpine')
    & docker @run | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Scratch PostgreSQL startup failed.' }
    $created = $true
    $mapped = (& docker port $name '5432/tcp' | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or $mapped -notmatch '^127[.]0[.]0[.]1:([0-9]+)$') {
        throw 'Scratch loopback port mapping unavailable.'
    }
    $port = [int]$Matches[1]
    if ($port -lt 1024 -or $port -in @(5432,5433,5434)) { throw 'Unsafe test port.' }
    $ready = $false
    for ($i=0; $i -lt 120; $i++) {
        & docker exec $name pg_isready -h 127.0.0.1 -U postgres -d p02_synthetic *> $null
        if ($LASTEXITCODE -eq 0) { $ready = $true; break }
        Start-Sleep -Milliseconds 500
    }
    if (-not $ready) { throw 'Scratch PostgreSQL did not become ready.' }
    # The fresh database must carry a per-run marker before any test schema is created.
    "COMMENT ON DATABASE p02_synthetic IS '$marker';" |
        & docker exec -i $name psql -X -U postgres -d p02_synthetic -v ON_ERROR_STOP=1 | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Scratch marker setup failed.' }

    $env:P02_TEST_POSTGRES_SOCKET = $null
    $env:P02_TEST_POSTGRES_TCP_PORT = [string]$port
    $env:P02_TEST_POSTGRES_TCP_PASSWORD = $password
    $env:P02_TEST_POSTGRES_TCP_MARKER = $marker
    Write-Host '[OK] Disposable PostgreSQL on random loopback port; tmpfs only.' -ForegroundColor Green
    & dotnet test $project --filter 'FullyQualifiedName~OwnershipApprovalIntegrationTests' --nologo
    if ($LASTEXITCODE -ne 0) { throw 'PostgreSQL ownership/lifecycle tests failed.' }
    # The fixture drops only its generated schemas. Check that none were left over.
    $remaining = ("SELECT count(*) FROM pg_namespace WHERE nspname LIKE 'claims_%';" |
        & docker exec -i $name psql -X -U postgres -d p02_synthetic -At -v ON_ERROR_STOP=1 |
        Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or $remaining -ne '0') { throw 'Scratch schema cleanup check failed.' }
    $passed = $true
}
finally {
    foreach ($key in $keys) { [Environment]::SetEnvironmentVariable($key,$previous[$key],'Process') }
    if ($created) {
        & docker rm -f $name | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Scratch container cleanup failed: $name" }
    }
}
if ($passed) {
    Write-Host 'PHASE 5.23B.3 POSTGRES VALIDATION PASS' -ForegroundColor Green
    Write-Host 'Only the disposable test container was removed; existing Compose untouched.'
}
