# Step 28.8.6: OFFLINE SQL generation for only the 3 pending PostgreSQL migrations.
# Does not connect to PostgreSQL, access Docker, or apply any SQL.
param(
    [string]$RepoRoot = (Join-Path $env:USERPROFILE 'Desktop\kayip-esya-eslestirme'),
    [string]$OutputDirectory = ''
)
$ErrorActionPreference = 'Stop'

function Check([string]$label,[bool]$condition) {
    if (-not $condition) { throw ('POSTGRES SQL REVIEW FAILED: ' + $label) }
    Write-Host ('[OK] ' + $label) -ForegroundColor Green
}
$RepoRoot = [IO.Path]::GetFullPath($RepoRoot)
$project = Join-Path $RepoRoot 'src\KayipEsya.Api\KayipEsya.Api.csproj'
Check 'API project exists' (Test-Path -LiteralPath $project -PathType Leaf)
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path ([IO.Path]::GetTempPath()) (
        'KE-PostgresPendingSQL-' + [Guid]::NewGuid().ToString('N'))
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
Write-Host '1. Verify installed dotnet-ef 10 (offline)' -ForegroundColor Cyan
$efVersion = & dotnet ef --version 2>&1
if ($LASTEXITCODE -ne 0) { throw ('dotnet ef CLI failed: ' + ($efVersion | Out-String)) }
Check 'EF Core 10 tooling is available' (($efVersion | Out-String) -match '\b10[.]')
Write-Host '2. Build current PostgreSQL migrations (no database connection)' -ForegroundColor Cyan
& dotnet build $project --configuration Debug --nologo -v:q
if ($LASTEXITCODE -ne 0) { throw 'Build failed. Stop the local admin demo and retry.' }
$efArgs = @('--project',$project,'--startup-project',$project,
            '--context','PostgresAppDbContext','--no-build')
$drift = & dotnet ef migrations has-pending-model-changes @efArgs 2>&1
if ($LASTEXITCODE -ne 0) {
    throw ('PostgreSQL model differs from snapshot or EF check failed: ' +
           ($drift | Out-String))
}
Check 'Model and PostgreSQL snapshot agree' $true

Write-Host '3. Generate REVIEW-ONLY SQL strictly after PostgresInitial' -ForegroundColor Cyan
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$sqlPath = Join-Path $OutputDirectory 'pending-3-postgres-migrations-REVIEW-ONLY.sql'
$from = '20261109110301_PostgresInitial'
$to = '20261110180000_PostgresReportVisibility'
$result = & dotnet ef migrations script $from $to @efArgs --idempotent --output $sqlPath 2>&1
if ($LASTEXITCODE -ne 0) { throw ('SQL generation failed: ' + ($result | Out-String)) }
Check 'SQL review file exists' (Test-Path -LiteralPath $sqlPath -PathType Leaf)
$sql = [IO.File]::ReadAllText($sqlPath)
Check 'Generated SQL is nonempty' ($sql.Length -gt 500)
$expected = @(
    '20261110143000_PostgresAdminRolesAndAudit',
    '20261110171500_PostgresModerationCases',
    '20261110180000_PostgresReportVisibility'
)
foreach ($migrationId in $expected) {
    Check ('SQL includes ' + $migrationId) ($sql.Contains($migrationId))
}
Check 'SQL does not re-apply PostgresInitial' (
    -not $sql.Contains('20261109110301_PostgresInitial'))
foreach ($table in @('AdminAuditLogs','ModerationCases','ReportVisibilityAudits')) {
    Check ('SQL creates ' + $table) (
        $sql.Contains('CREATE TABLE "' + $table + '"'))
}
Check 'SQL adds Role to Users' ($sql.Contains('ADD "Role"'))
Check 'SQL adds IsHidden to Reports' ($sql.Contains('ADD "IsHidden"'))
foreach ($table in @('Users','Reports','OwnershipClaims')) {
    Check ('SQL does not recreate existing ' + $table + ' table') (
        -not $sql.Contains('CREATE TABLE "' + $table + '"'))
}
$destructive = [regex]::Match($sql,
    '(?im)^\s*(?:DROP\s+(?:TABLE|COLUMN|SCHEMA)|TRUNCATE\s+|DELETE\s+FROM\s+|ALTER\s+TABLE\b[^\r\n;]*\bDROP\s+)')
Check 'No direct DROP / TRUNCATE / DELETE operations detected' (-not $destructive.Success)
$sha = (Get-FileHash -LiteralPath $sqlPath -Algorithm SHA256).Hash
Write-Host ''
Write-Host 'POSTGRES PENDING-MIGRATION SQL REVIEW GENERATED.' -ForegroundColor Green
Write-Host ('SQL file (NOT executed): ' + $sqlPath)
Write-Host ('SHA256: ' + $sha)
Write-Host 'No database or Docker service was contacted or modified.' -ForegroundColor Green
Write-Host 'Human review of this SQL and a fresh, verified backup are mandatory before any live migration.' -ForegroundColor Yellow
