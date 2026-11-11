# Step 28.8.3 - existing Compose PostgreSQL READ-ONLY audit.
# This script does not start/stop containers, modify schemas, back up data,
# migrate, or print credentials or user-level records.
param()
$ErrorActionPreference = 'Stop'

function Check([string]$label,[bool]$ok){
 if(-not $ok){throw ('READ-ONLY CHECK STOPPED: '+$label)}
 Write-Host ('[OK] '+$label) -ForegroundColor Green
}
Write-Host '1. Locate running Compose PostgreSQL' -ForegroundColor Cyan
$ids = @(& docker ps --quiet --filter 'label=com.docker.compose.project=kayip-esya-local' --filter 'label=com.docker.compose.service=postgres')
if($LASTEXITCODE -ne 0){throw 'Docker ps failed; verify Docker Desktop.'}
$ids = @($ids | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
Check 'Exactly one running existing Compose postgres' ($ids.Count -eq 1)
$containerId = [string]$ids[0]
Check 'Container ID shape' ($containerId -match '^[0-9a-f]{12,64}$')
Write-Host ('Container: '+$containerId.Substring(0,12))

$mountJson=(& docker inspect --format '{{json .Mounts}}' $containerId | Out-String).Trim()
if($LASTEXITCODE -ne 0){throw 'Mount inspection failed.'}
$mounts=ConvertFrom-Json -InputObject $mountJson
$pgMounts=@($mounts | Where-Object {$_.Destination -eq '/var/lib/postgresql/data'})
Check 'Data mount exists' ($pgMounts.Count -eq 1)
Write-Host ('Data mount type: '+$pgMounts[0].Type)

# Read non-secret environment variables from inside the existing container.
$pgUser=(& docker exec $containerId printenv POSTGRES_USER | Out-String).Trim()
if($LASTEXITCODE -ne 0){throw 'POSTGRES_USER missing.'}
$pgDb=(& docker exec $containerId printenv POSTGRES_DB | Out-String).Trim()
if($LASTEXITCODE -ne 0){throw 'POSTGRES_DB missing.'}
Check 'Safe database and role identifiers' (
 $pgUser -cmatch '^[a-zA-Z_][a-zA-Z_0-9]{0,62}$' -and
 $pgDb -cmatch '^[a-zA-Z_][a-zA-Z_0-9]{0,62}$')

function Read-Sql([string]$sql){
 # Standard input keeps SQL double quotes intact under Windows PowerShell 5.1.
 $result = $sql | & docker exec -i $containerId psql -X -q -A -t -v ON_ERROR_STOP=1 -U $pgUser -d $pgDb 2>&1
 if($LASTEXITCODE -ne 0){throw ('Read-only query failed: '+($result | Out-String))}
 return @($result | ForEach-Object {[string]$_} | Where-Object {$_.Trim().Length -gt 0})
}

Write-Host '2. Schema summary (read-only transaction)' -ForegroundColor Cyan
$sql=@'
BEGIN TRANSACTION READ ONLY;
SELECT 'version=' || current_setting('server_version');
SELECT 'db=' || current_database();
SELECT 'read_only=' || current_setting('transaction_read_only');
SELECT 'migration_history=' || CASE WHEN to_regclass('public."__EFMigrationsHistory"') IS NULL THEN 'missing' ELSE 'present' END;
SELECT 'public_tables=' || count(*) FROM pg_catalog.pg_tables WHERE schemaname='public';
SELECT 'database_size_bytes=' || pg_database_size(current_database());
COMMIT;
'@
$summary=@(Read-Sql $sql)
foreach($entry in $summary){Write-Host ('  '+$entry)}
Check 'Transaction was read-only' ($summary -contains 'read_only=on')
$historyExists=$summary -contains 'migration_history=present'
foreach($table in @('Users','Reports','OwnershipClaims','AdminAuditLogs','ModerationCases','ReportVisibilityAudits')){
 $sql="BEGIN TRANSACTION READ ONLY; SELECT CASE WHEN to_regclass('public."+[char]34+$table+[char]34+"') IS NULL THEN 'missing' ELSE 'present' END; COMMIT;"
 $present=@(Read-Sql $sql)
 if($present -contains 'present'){
  $sql='BEGIN TRANSACTION READ ONLY; SELECT count(*) FROM public."'+$table+'"; COMMIT;'
  $rows=@(Read-Sql $sql)
  Check ('Count '+$table+' without reading personal rows') ($rows.Count -eq 1 -and $rows[0] -match '^[0-9]+$')
  Write-Host ('  '+$table+': '+$rows[0]+' rows')
 }else{
  Write-Host ('  '+$table+': absent')
 }
}
Write-Host '3. Migration history (read-only transaction)' -ForegroundColor Cyan
if($historyExists){
 $sql=@'
BEGIN TRANSACTION READ ONLY;
SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId";
COMMIT;
'@
 $applied=@(Read-Sql $sql)
 Write-Host ('Applied migration count: '+$applied.Count)
 foreach($m in $applied){Write-Host ('  '+$m)}
 $expected=@(
  '20261109110301_PostgresInitial',
  '20261110143000_PostgresAdminRolesAndAudit',
  '20261110171500_PostgresModerationCases',
  '20261110180000_PostgresReportVisibility'
 )
 $pending=@($expected | Where-Object {$applied -cnotcontains $_})
 Write-Host ('Expected migrations not yet applied: '+$pending.Count)
 foreach($m in $pending){Write-Host ('  PENDING: '+$m)}
 $other=@($applied | Where-Object {$expected -cnotcontains $_})
 foreach($m in $other){Write-Host ('  EXISTING OTHER: '+$m) -ForegroundColor Yellow}
}else{
 Write-Host 'Migration history absent; do not assume database is empty.' -ForegroundColor Yellow
}
Write-Host ''
Write-Host 'READ-ONLY POSTGRES INVENTORY COMPLETED.' -ForegroundColor Green
Write-Host 'No SQL writes, backup, migrations or Docker lifecycle operations were performed.'
