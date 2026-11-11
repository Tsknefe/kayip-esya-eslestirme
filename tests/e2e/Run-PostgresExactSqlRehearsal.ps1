# Step 28.8.7 - Test EXACT checksum-verified EF SQL on a restored copy.
# NEVER connects to or changes the real Compose database or its named volume.
# Windows PowerShell 5.1, Docker Desktop, local postgres:17-alpine image.
param(
 [Parameter(Mandatory=$true)][string]$BackupPath,
 [Parameter(Mandatory=$true)][string]$SqlPath,
 [Parameter(Mandatory=$true)][string]$ExpectedBackupSha256,
 [Parameter(Mandatory=$true)][string]$ExpectedSqlSha256
)
$ErrorActionPreference='Stop'
$script:container='ke-sql28-'+[Guid]::NewGuid().ToString('N').Substring(0,12)
$script:created=$false
$script:passed=$false
$script:tmp=Join-Path ([IO.Path]::GetTempPath()) ('KE-ExactSql-'+[Guid]::NewGuid().ToString('N'))
$script:checks=0
function Verify([string]$label,[bool]$ok){
 if(-not $ok){throw ('EXACT-SQL REHEARSAL FAILED: '+$label)}
 $script:checks++
 Write-Host ('[OK] '+$label) -ForegroundColor Green
}
function Pg([string]$query){
 # Pipeline stdin prevents PowerShell 5.1 from stripping quoted identifiers.
 $result=$query | & docker exec -i $script:container psql -X -U ketest -d ketest -q -A -t -v ON_ERROR_STOP=1 2>&1
 if($LASTEXITCODE -ne 0){throw ('Disposable PostgreSQL query failed: '+($result|Out-String))}
 return ($result|Out-String).Trim()
}
function Count([string]$sql){
 $result=Pg $sql
 if($result -notmatch '^[0-9]+$'){throw ('Expected numeric count but got '+$result)}
 return [long]$result
}
function Fingerprint([string]$table){
 # Compare all original JSON columns and strip ONLY the additive migration
 # field from the Users/Reports tables. No source values leave PostgreSQL.
 switch($table){
  'Users' {$expr='(to_jsonb(t) - ''Role'')::text'}
  'Reports' {$expr='(to_jsonb(t) - ''IsHidden'')::text'}
  'OwnershipClaims' {$expr='to_jsonb(t)::text'}
  default {throw 'Unexpected fingerprint table'}
 }
 $query='SELECT md5(COALESCE(string_agg(' + $expr +
  ', ''|'' ORDER BY t."Id"), '''')) FROM "' + $table + '" t;'
 $result=Pg $query
 if($result -notmatch '^[a-f0-9]{32}$'){throw ('Invalid fingerprint for '+$table)}
 return $result
}
try{
 Write-Host '1. Verify exact backup and SQL inputs' -ForegroundColor Cyan
 $BackupPath=[IO.Path]::GetFullPath($BackupPath)
 $SqlPath=[IO.Path]::GetFullPath($SqlPath)
 Verify 'Backup is a .dump file' ((Test-Path -LiteralPath $BackupPath -PathType Leaf) -and
  [IO.Path]::GetExtension($BackupPath).Equals('.dump',[StringComparison]::OrdinalIgnoreCase))
 Verify 'SQL is a .sql file' ((Test-Path -LiteralPath $SqlPath -PathType Leaf) -and
  [IO.Path]::GetExtension($SqlPath).Equals('.sql',[StringComparison]::OrdinalIgnoreCase))
 $file=[IO.File]::OpenRead($BackupPath)
 try {$magic=New-Object byte[] 5;$n=$file.Read($magic,0,5)}
 finally {$file.Dispose()}
 Verify 'Archive PGDMP header is correct' ($n -eq 5 -and
  [Text.Encoding]::ASCII.GetString($magic) -ceq 'PGDMP')
 Verify 'Expected SHA256 values are 64 hexadecimal characters' (
  $ExpectedBackupSha256 -match '^[a-fA-F0-9]{64}$' -and
  $ExpectedSqlSha256 -match '^[a-fA-F0-9]{64}$')
 $backupHash=(Get-FileHash -LiteralPath $BackupPath -Algorithm SHA256).Hash
 $sqlHash=(Get-FileHash -LiteralPath $SqlPath -Algorithm SHA256).Hash
 Verify 'Backup matches the verified SHA256' ($backupHash -ieq $ExpectedBackupSha256)
 Verify 'SQL matches the previously reviewed SHA256' ($sqlHash -ieq $ExpectedSqlSha256)
 $sqlText=[IO.File]::ReadAllText($SqlPath)
 foreach($id in @('20261110143000_PostgresAdminRolesAndAudit',
                   '20261110171500_PostgresModerationCases',
                   '20261110180000_PostgresReportVisibility')){
  Verify ('Reviewed SQL contains '+$id) ($sqlText.Contains($id))
 }
 Verify 'Reviewed SQL excludes original baseline migration' (
  -not $sqlText.Contains('20261109110301_PostgresInitial'))
 Verify 'Reviewed SQL excludes direct DROP/TRUNCATE/DELETE' (
  -not [regex]::IsMatch($sqlText,
   '(?im)^\s*(?:DROP\s+(?:TABLE|COLUMN|SCHEMA)|TRUNCATE\s+|DELETE\s+FROM\s+|ALTER\s+TABLE\b[^\r\n;]*\bDROP\s+)'))
 Verify 'Reviewed SQL contains no psql shell or include metacommands' (
  -not [regex]::IsMatch($sqlText,'(?m)^\s*\\(?:!|i|ir|include)\b'))
 Write-Host ('Verified backup SHA256: '+$backupHash)
 Write-Host ('Verified SQL SHA256: '+$sqlHash)

 & docker info --format '{{.ServerVersion}}' *> $null
 if($LASTEXITCODE -ne 0){throw 'Docker Desktop unavailable'}
 & docker image inspect 'postgres:17-alpine' *> $null
 if($LASTEXITCODE -ne 0){throw 'Local postgres:17-alpine image missing; nothing was pulled'}
 New-Item -Path $script:tmp -ItemType Directory -Force | Out-Null
 $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
 $bytes=New-Object byte[] 32
 try {$rng.GetBytes($bytes)} finally {$rng.Dispose()}
 $password=-join ($bytes | ForEach-Object {$_.ToString('x2')})
 $envFile=Join-Path $script:tmp 'scratch.env'
 [IO.File]::WriteAllLines($envFile,@(
  'POSTGRES_USER=ketest',
  'POSTGRES_DB=ketest',
  ('POSTGRES_PASSWORD='+$password)
 ),[Text.UTF8Encoding]::new($false))

 Write-Host '2. Create new, private, tmpfs PostgreSQL with NO published port' -ForegroundColor Cyan
 $run=@('run','--detach','--rm','--pull','never',
  '--name',$script:container,
  '--label','com.kayipesya.scope=exact-sql-rehearsal',
  '--tmpfs','/var/lib/postgresql/data:rw,size=512m,mode=0700',
  '--env-file',$envFile,'postgres:17-alpine')
 $started=& docker @run 2>&1
 if($LASTEXITCODE -ne 0){throw ('Scratch PostgreSQL startup failed: '+($started|Out-String))}
 $script:created=$true
 Verify 'Private PostgreSQL copy created' $true
 $ready=$false
 for($i=0;$i -lt 100;$i++){
  & docker exec $script:container pg_isready -U ketest -d ketest *> $null
  if($LASTEXITCODE -eq 0){$ready=$true;break}
  Start-Sleep -Milliseconds 300
 }
 Verify 'Private PostgreSQL ready' $ready

 Write-Host '3. Restore the original backup to the private database' -ForegroundColor Cyan
 $restoreTarget=$script:container+':/tmp/original.dump'
 $copy=& docker cp $BackupPath $restoreTarget 2>&1
 if($LASTEXITCODE -ne 0){throw ('Copy backup failed: '+($copy|Out-String))}
 $restored=& docker exec $script:container pg_restore -U ketest -d ketest --exit-on-error --single-transaction --no-owner --no-acl '/tmp/original.dump' 2>&1
 if($LASTEXITCODE -ne 0){throw ('Restore failed: '+($restored|Out-String))}
 Verify 'Backup restored into temporary PostgreSQL' $true
 Verify 'Backup contains one initial migration' (
  (Count 'SELECT count(*) FROM "__EFMigrationsHistory";') -eq 1)
 Verify 'Backup migration is exactly PostgresInitial' (
  (Pg 'SELECT "MigrationId" FROM "__EFMigrationsHistory";') -eq '20261109110301_PostgresInitial')
 $baseline=@{}
 $fingerprints=@{}
 foreach($table in @('Users','Reports','OwnershipClaims')){
  $baseline[$table]=Count ('SELECT count(*) FROM "'+$table+'";')
  $fingerprints[$table]=Fingerprint $table
 }
 Write-Host ('Original copy: '+$baseline.Users+' users, '+$baseline.Reports+
  ' reports, '+$baseline.OwnershipClaims+' claims')
 Verify 'Original backup matches reviewed 2/3/0 state' (
  $baseline.Users -eq 2 -and $baseline.Reports -eq 3 -and $baseline.OwnershipClaims -eq 0)

 Write-Host '4. Apply the reviewed SQL to THIS TEMPORARY COPY ONLY' -ForegroundColor Cyan
 $sqlTarget=$script:container+':/tmp/approved-review.sql'
 $copied=& docker cp $SqlPath $sqlTarget 2>&1
 if($LASTEXITCODE -ne 0){throw ('Could not copy SQL into private database container: '+($copied|Out-String))}
 Verify 'Exact reviewed SQL copied to private container' $true
 # For rehearsal only. This does NOT reference the Compose database or its port.
 $applied=& docker exec $script:container psql -X -U ketest -d ketest -v ON_ERROR_STOP=1 -f '/tmp/approved-review.sql' 2>&1
 if($LASTEXITCODE -ne 0){throw ('Exact SQL failed ON TEMPORARY COPY: '+($applied|Out-String))}
 Verify 'Exact reviewed SQL executed on temporary database' $true

 Write-Host '5. Verify new schema, migration IDs and unchanged old data' -ForegroundColor Cyan
 $migrationRows=@((Pg 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId";') -split '\r?\n')
 $expected=@('20261109110301_PostgresInitial','20261110143000_PostgresAdminRolesAndAudit',
  '20261110171500_PostgresModerationCases','20261110180000_PostgresReportVisibility')
 Verify 'Migration history now has exactly four rows' ($migrationRows.Count -eq 4)
 for($i=0;$i -lt 4;$i++){
  Verify ('Migration '+($i+1)+' has correct ID') (
   [string]::Equals([string]$migrationRows[$i],[string]$expected[$i],[StringComparison]::Ordinal))
 }
 foreach($table in @('AdminAuditLogs','ModerationCases','ReportVisibilityAudits')){
  Verify ($table+' exists') (
   (Count ("SELECT count(*) FROM information_schema.tables WHERE table_schema='public' AND table_name='"+$table+"';")) -eq 1)
 }
 Verify 'Role column exists' (
  (Count "SELECT count(*) FROM information_schema.columns WHERE table_name='Users' AND column_name='Role';") -eq 1)
 Verify 'IsHidden column exists' (
  (Count "SELECT count(*) FROM information_schema.columns WHERE table_name='Reports' AND column_name='IsHidden';") -eq 1)
 Verify 'All original users retain User role' (
  (Count 'SELECT count(*) FROM "Users" WHERE "Role" <> 0;') -eq 0)
 Verify 'All original reports remain visible' (
  (Count 'SELECT count(*) FROM "Reports" WHERE "IsHidden" <> FALSE;') -eq 0)
 foreach($table in @('Users','Reports','OwnershipClaims')){
  Verify ($table+' count unchanged') (
   (Count ('SELECT count(*) FROM "'+$table+'";')) -eq $baseline[$table])
  Verify ($table+' original content fingerprint unchanged') (
   (Fingerprint $table) -ceq $fingerprints[$table])
 }
 $script:passed=$true
 Write-Host ''
 Write-Host ('SUCCESS: '+$script:checks+' EXACT-SQL RESTORED-COPY CHECKS PASSED.') -ForegroundColor Green
 Write-Host 'Only the disposable tmpfs-backed copy was changed. Source PostgreSQL and backup remain unchanged.' -ForegroundColor Green
}
catch{
 Write-Host ('EXACT SQL REHEARSAL ERROR: '+$_.Exception.Message) -ForegroundColor Red
 throw
}
finally{
 if($script:created -and $script:container -match '^ke-sql28-[a-f0-9]{12}$'){
  try{& docker stop $script:container *> $null}catch{}
 }
 if((Split-Path $script:tmp -Leaf) -match '^KE-ExactSql-[a-f0-9]{32}$' -and (Test-Path -LiteralPath $script:tmp)){
  Remove-Item -LiteralPath $script:tmp -Recurse -Force -ErrorAction SilentlyContinue
 }
}
