# PostgreSQL schema preflight. OFFLINE: no database or Docker connection.
# Requires dotnet-ef 10.x and the .NET SDK. Never calls database update.
param(
    [string]$RepoRoot = (Join-Path $env:USERPROFILE 'Desktop\kayip-esya-eslestirme'),
    [string]$OutputDirectory = ''
)
$ErrorActionPreference = 'Stop'

function Check([string]$Message, [bool]$Condition) {
    if (-not $Condition) { throw ("PRE-FLIGHT FAILED: " + $Message) }
    Write-Host ('[OK] ' + $Message) -ForegroundColor Green
}

$RepoRoot = [IO.Path]::GetFullPath($RepoRoot)
$project = Join-Path $RepoRoot 'src\KayipEsya.Api\KayipEsya.Api.csproj'
if (-not (Test-Path -LiteralPath $project)) {
    throw 'API project not found. Supply the correct -RepoRoot.'
}
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path ([IO.Path]::GetTempPath()) (
        'KE-PostgresPreflight-' + [Guid]::NewGuid().ToString('N'))
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)

Write-Host '1. Offline PostgreSQL migration review (NO DATABASE CONNECTION)' -ForegroundColor Cyan
Write-Host 'This script never calls docker, database update or MigrateAsync.' -ForegroundColor Cyan

# The EF Core 10 design-time PostgresAppDbContextFactory is intentionally
# connection-free. The --no-connect flag is explicit for the migration list.
$checkEf = & dotnet ef --version 2>&1
if ($LASTEXITCODE -ne 0) {
    throw ('dotnet ef CLI is unavailable. Install dotnet-ef 10.x ' +
           '(e.g. dotnet tool install --global dotnet-ef --version 10.0.13).')
}
Check 'dotnet ef CLI is version 10.x' (($checkEf | Out-String) -match '10[.]')

# Build against the current branch rather than stale DLLs.
Write-Host '2. Build current project' -ForegroundColor Cyan
& dotnet build $project --configuration Debug --nologo -v:q
if ($LASTEXITCODE -ne 0) {
    throw 'Project build failed. If the live demo is running, stop it before rebuilding.'
}

$base = @('--project', $project, '--startup-project', $project,
          '--context', 'PostgresAppDbContext', '--no-build')
Write-Host '3. Enumerate the PostgreSQL migration chain without connecting' -ForegroundColor Cyan
# Prefer EF Core's machine-readable JSON rather than parsing formatted console
# text. The first migration name was truncated by terminal-format parsing,
# even though EF Core printed the complete name in the raw listing.
$listing = & dotnet ef migrations list @base --no-connect --json --no-color 2>&1
if ($LASTEXITCODE -ne 0) {
    throw ("Unable to list PostgreSQL migrations offline: " + ($listing | Out-String))
}
$rawListing = $listing | Out-String
# dotnet-ef may wrap JSON with //BEGIN and //END diagnostics, so isolate only
# the JSON array. Do not parse migration names with regular expressions.
$jsonMatch = [regex]::Match($rawListing, '(?s)\[\s*\{.*?\}\s*\]')
if (-not $jsonMatch.Success) {
    throw ('EF Core did not return a JSON migration list: ' + $rawListing)
}
try {
    # Windows PowerShell 5.1 may emit a JSON array as ONE pipeline
    # object. Do not pipe ConvertFrom-Json into @(...): that can wrap
    # the entire migration array as one item and join all IDs.
    $migrationRows = ConvertFrom-Json -InputObject $jsonMatch.Value
}
catch {
    throw ('EF Core migration JSON could not be parsed: ' + $_.Exception.Message)
}
$found = @()
foreach ($migration in $migrationRows) {
    $id = [string]$migration.id
    if ($id -cnotmatch '^[0-9]{14}_[A-Za-z][A-Za-z0-9_]*
$expected = @(
    '20261109110301_PostgresInitial',
    '20261110143000_PostgresAdminRolesAndAudit',
    '20261110171500_PostgresModerationCases',
    '20261110180000_PostgresReportVisibility'
)
Write-Host 'Migration IDs returned by EF Core JSON:' -ForegroundColor Cyan
foreach ($id in $found) {
    Write-Host ('  ' + $id)
}
Check 'Exactly four migration IDs were discovered' ($ids.Count -eq $expected.Count)
for ($i=0; $i -lt $expected.Count; $i++) {
    $sameId = [string]::Equals(
        [string]$ids[$i], [string]$expected[$i],
        [StringComparison]::Ordinal)
    if (-not $sameId) {
        Write-Host ('Expected: ' + $expected[$i]) -ForegroundColor Yellow
        Write-Host ('Actual:   ' + $ids[$i]) -ForegroundColor Yellow
        Write-Host 'Raw EF JSON output:' -ForegroundColor Yellow
        Write-Host $rawListing
    }
    Check ('Migration ' + ($i+1) + ': ' + $expected[$i]) $sameId
}

Write-Host '4. Compare code model against the final migration snapshot' -ForegroundColor Cyan
$changes = & dotnet ef migrations has-pending-model-changes @base 2>&1
if ($LASTEXITCODE -ne 0) {
    throw ('EF model differs from PostgreSQL migration snapshot or the check failed: ' +
        ($changes | Out-String))
}
Check 'No pending model changes detected' $true

New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$sqlPath = Join-Path $OutputDirectory 'postgres-schema-idempotent-REVIEW-ONLY.sql'
Write-Host '5. Generate idempotent SQL for offline inspection only' -ForegroundColor Cyan
$generated = & dotnet ef migrations script 0 @base --idempotent --output $sqlPath 2>&1
if ($LASTEXITCODE -ne 0) {
    throw ('EF migration SQL generation failed: ' + ($generated | Out-String))
}
Check 'SQL file generated' (Test-Path -LiteralPath $sqlPath)
$sql = [IO.File]::ReadAllText($sqlPath)
Check 'SQL is not empty and records migration history' (
    $sql.Length -gt 1000 -and $sql.Contains('__EFMigrationsHistory'))
Check 'SQL contains expected report-visibility field' ($sql.Contains('IsHidden'))
Check 'SQL contains new moderation audit table' ($sql.Contains('ReportVisibilityAudits'))

# This project's expected upgrades are additive. Flag potentially destructive
# SQL for human review, including statements from any new migration.
$destructive = [regex]::Match(
    $sql,
    '(?im)^\s*(DROP\s+(?:TABLE|COLUMN|SCHEMA)|TRUNCATE\s+|DELETE\s+FROM\s+|ALTER\s+TABLE\b[^\r\n;]*\bDROP\s+)'
)
Check 'No direct DROP/TRUNCATE/DELETE statements detected' (-not $destructive.Success)

Write-Host ''
Write-Host 'POSTGRES OFFLINE PRE-FLIGHT PASSED.' -ForegroundColor Green
Write-Host ('SQL for manual review (NOT executed): ' + $sqlPath)
Write-Host ('Migration count: ' + $ids.Count)
Write-Host 'No PostgreSQL, Docker, Redis, RabbitMQ or user data was changed.' -ForegroundColor Green
Write-Host 'Next: isolate PostgreSQL in a new disposable container and test migration execution.' -ForegroundColor Cyan
) {
        throw ('Unexpected migration JSON entry, expected exactly one ID: ' +
            ($migration | ConvertTo-Json -Compress -Depth 4))
    }
    $found += $id
}
$ids = @($found | Sort-Object)
$expected = @(
    '20261109110301_PostgresInitial',
    '20261110143000_PostgresAdminRolesAndAudit',
    '20261110171500_PostgresModerationCases',
    '20261110180000_PostgresReportVisibility'
)
Write-Host 'Migration IDs returned by EF Core JSON:' -ForegroundColor Cyan
foreach ($id in $found) {
    Write-Host ('  ' + $id)
}
Check 'Exactly four migration IDs were discovered' ($ids.Count -eq $expected.Count)
for ($i=0; $i -lt $expected.Count; $i++) {
    $sameId = [string]::Equals(
        [string]$ids[$i], [string]$expected[$i],
        [StringComparison]::Ordinal)
    if (-not $sameId) {
        Write-Host ('Expected: ' + $expected[$i]) -ForegroundColor Yellow
        Write-Host ('Actual:   ' + $ids[$i]) -ForegroundColor Yellow
        Write-Host 'Raw EF JSON output:' -ForegroundColor Yellow
        Write-Host $rawListing
    }
    Check ('Migration ' + ($i+1) + ': ' + $expected[$i]) $sameId
}

Write-Host '4. Compare code model against the final migration snapshot' -ForegroundColor Cyan
$changes = & dotnet ef migrations has-pending-model-changes @base 2>&1
if ($LASTEXITCODE -ne 0) {
    throw ('EF model differs from PostgreSQL migration snapshot or the check failed: ' +
        ($changes | Out-String))
}
Check 'No pending model changes detected' $true

New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$sqlPath = Join-Path $OutputDirectory 'postgres-schema-idempotent-REVIEW-ONLY.sql'
Write-Host '5. Generate idempotent SQL for offline inspection only' -ForegroundColor Cyan
$generated = & dotnet ef migrations script 0 @base --idempotent --output $sqlPath 2>&1
if ($LASTEXITCODE -ne 0) {
    throw ('EF migration SQL generation failed: ' + ($generated | Out-String))
}
Check 'SQL file generated' (Test-Path -LiteralPath $sqlPath)
$sql = [IO.File]::ReadAllText($sqlPath)
Check 'SQL is not empty and records migration history' (
    $sql.Length -gt 1000 -and $sql.Contains('__EFMigrationsHistory'))
Check 'SQL contains expected report-visibility field' ($sql.Contains('IsHidden'))
Check 'SQL contains new moderation audit table' ($sql.Contains('ReportVisibilityAudits'))

# This project's expected upgrades are additive. Flag potentially destructive
# SQL for human review, including statements from any new migration.
$destructive = [regex]::Match(
    $sql,
    '(?im)^\s*(DROP\s+(?:TABLE|COLUMN|SCHEMA)|TRUNCATE\s+|DELETE\s+FROM\s+|ALTER\s+TABLE\b[^\r\n;]*\bDROP\s+)'
)
Check 'No direct DROP/TRUNCATE/DELETE statements detected' (-not $destructive.Success)

Write-Host ''
Write-Host 'POSTGRES OFFLINE PRE-FLIGHT PASSED.' -ForegroundColor Green
Write-Host ('SQL for manual review (NOT executed): ' + $sqlPath)
Write-Host ('Migration count: ' + $ids.Count)
Write-Host 'No PostgreSQL, Docker, Redis, RabbitMQ or user data was changed.' -ForegroundColor Green
Write-Host 'Next: isolate PostgreSQL in a new disposable container and test migration execution.' -ForegroundColor Cyan
