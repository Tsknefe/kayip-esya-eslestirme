# Step 28.8.5 - Restore a VERIFIED .dump and rehearse migrations on an isolated copy.
# Windows PowerShell 5.1 / dotnet 10 / postgres:17-alpine.
# NEVER connects to or mutates the real Compose PostgreSQL, its ports or volumes.
param(
 [Parameter(Mandatory=$true)][string]$BackupPath,
 [string]$RepoRoot=(Join-Path $env:USERPROFILE 'Desktop\kayip-esya-eslestirme')
)
$ErrorActionPreference='Stop'
$script:container='ke-migrate28-'+[Guid]::NewGuid().ToString('N').Substring(0,12)
$script:created=$false
$script:api=$null
$script:passed=$false
$script:temp=Join-Path ([IO.Path]::GetTempPath()) ('KE-MigrationRehearsal-'+[Guid]::NewGuid().ToString('N'))
$envKeys=@('Database__Provider','Database__ApplyPostgresMigrationsOnStartup',
 'ConnectionStrings__Postgres','Jwt__Secret','ASPNETCORE_ENVIRONMENT','DOTNET_ENVIRONMENT',
 'Admin__UserIds','Redis__Enabled','RabbitMq__Enabled','Elasticsearch__Enabled',
 'Observability__Enabled','LocalAi__Enabled','PhotoStorage__Root')
$prior=@{}
foreach($key in $envKeys){$prior[$key]=[Environment]::GetEnvironmentVariable($key,'Process')}
$script:checks=0

function Verify([string]$label,[bool]$ok){
 if(-not $ok){throw ('MIGRATION REHEARSAL FAILED: '+$label)}
 $script:checks++
 Write-Host ('[OK] '+$label) -ForegroundColor Green
}
function Sql([string]$query){
 # Pipeline stdin preserves case-sensitive double quotes on Windows PowerShell 5.1.
 $result=$query | & docker exec -i $script:container psql -X -U 'ketest' -d 'ketest' -q -t -A -v 'ON_ERROR_STOP=1' 2>&1
 if($LASTEXITCODE -ne 0){throw ('Scratch SQL failed: '+($result|Out-String))}
 return ($result|Out-String).Trim()
}
function N([string]$query){
 $text=Sql $query
 if($text -notmatch '^[0-9]+$'){throw ('SQL count was not numeric: '+$text)}
 return [long]$text
}
function Digest([string]$table){
 # No personal values or password hashes are copied into PowerShell.
 # Fingerprints are produced server-side from the original shared columns.
 $sql= switch($table) {
  'Users' {
   'SELECT md5(COALESCE(string_agg(to_jsonb(t)::text, ''|'' ORDER BY t."Id"), '''')) FROM (SELECT "Id","Email","DisplayName","PasswordHash","CreatedAtUtc" FROM "Users") t;'
  }
  'Reports' {
   'SELECT md5(COALESCE(string_agg(to_jsonb(t)::text, ''|'' ORDER BY t."Id"), '''')) FROM (SELECT "Id","OwnerId","ReportType","Status","Category","Title","Description","Color","Brand","LocationText","OccurredAtUtc","CreatedAtUtc" FROM "Reports") t;'
  }
  'OwnershipClaims' {
   'SELECT md5(COALESCE(string_agg(to_jsonb(t)::text, ''|'' ORDER BY t."Id"), '''')) FROM (SELECT "Id","LostReportId","FoundReportId","RequesterId","ReviewerId","Status","CreatedAtUtc","ReviewedAtUtc","DeliveredAtUtc" FROM "OwnershipClaims") t;'
  }
  default {throw 'Only the three known, original tables are allowed.'}
 }
 $value=Sql ('BEGIN TRANSACTION READ ONLY;'+[Environment]::NewLine+$sql+[Environment]::NewLine+'COMMIT;')
 if($value -notmatch '^[a-f0-9]{32}$'){throw ('Fingerprint was invalid for '+$table)}
 return $value
}
function Stop-Api {
 if($null -eq $script:api){return}
 try{
  if(-not $script:api.HasExited){
   Stop-Process -Id $script:api.Id -Force -ErrorAction SilentlyContinue
   $null=$script:api.WaitForExit(5000)
  }
 }finally{$script:api.Dispose();$script:api=$null}
}
function Start-Api([string]$name){
 $args=@{
  FilePath=(Get-Command dotnet -ErrorAction Stop).Source
  ArgumentList=('"'+$script:dll+'" --urls '+$script:apiBase)
  WorkingDirectory=$script:projectDir
  WindowStyle='Hidden'
  PassThru=$true
  RedirectStandardOutput=(Join-Path $script:temp ($name+'.out.log'))
  RedirectStandardError=(Join-Path $script:temp ($name+'.err.log'))
 }
 $script:api=Start-Process @args
 for($i=0;$i -lt 120;$i++){
  if($script:api.HasExited){return $false}
  try {
   $response=Invoke-RestMethod -Uri ($script:apiBase+'/health') -TimeoutSec 2
   if($response.status -eq 'ok'){return $true}
  }catch{}
  Start-Sleep -Milliseconds 300
 }
 return $false
}
try {
 $BackupPath=[IO.Path]::GetFullPath($BackupPath)
 $RepoRoot=[IO.Path]::GetFullPath($RepoRoot)
 $project=Join-Path $RepoRoot 'src\KayipEsya.Api\KayipEsya.Api.csproj'
 $script:projectDir=Join-Path $RepoRoot 'src\KayipEsya.Api'
 $script:dll=Join-Path $script:projectDir 'bin\Debug\net10.0\KayipEsya.Api.dll'
 Verify 'Backup file exists and has .dump extension' (
  (Test-Path -LiteralPath $BackupPath -PathType Leaf) -and
  [IO.Path]::GetExtension($BackupPath).Equals('.dump',[StringComparison]::OrdinalIgnoreCase))
 Verify 'API source project exists' (Test-Path -LiteralPath $project -PathType Leaf)
 $file=[IO.File]::OpenRead($BackupPath)
 try {$magic=New-Object byte[] 5;$n=$file.Read($magic,0,5)}
 finally {$file.Dispose()}
 Verify 'Backup has PostgreSQL PGDMP header' (
  $n -eq 5 -and [Text.Encoding]::ASCII.GetString($magic) -ceq 'PGDMP')
 $sha=(Get-FileHash -LiteralPath $BackupPath -Algorithm SHA256).Hash
 Verify 'Backup SHA256 calculated' ($sha -match '^[A-F0-9]{64}$')
 Write-Host ('Backup SHA256: '+$sha)
 & docker info --format '{{.ServerVersion}}' *> $null
 if($LASTEXITCODE -ne 0){throw 'Docker Desktop unavailable.'}
 & docker image inspect 'postgres:17-alpine' *> $null
 if($LASTEXITCODE -ne 0){throw 'Local postgres:17-alpine image missing. No pull attempted.'}

 New-Item -ItemType Directory -Path $script:temp -Force|Out-Null
 $bytes=New-Object byte[] 32
 $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
 try{
  $rng.GetBytes($bytes)
  $password=-join ($bytes|ForEach-Object{$_.ToString('x2')})
  $rng.GetBytes($bytes)
  $env:Jwt__Secret=[Convert]::ToBase64String($bytes)
 }finally{$rng.Dispose()}
 $envFile=Join-Path $script:temp 'scratch.env'
 [IO.File]::WriteAllLines($envFile,@('POSTGRES_USER=ketest','POSTGRES_DB=ketest',
  ('POSTGRES_PASSWORD='+$password)),[Text.UTF8Encoding]::new($false))

 Write-Host '1. Starting new tmpfs-only PostgreSQL on random loopback port' -ForegroundColor Cyan
 $run=@('run','--detach','--rm','--pull','never','--name',$script:container,
  '--label','com.kayipesya.scope=migration-copy-test','--publish','127.0.0.1::5432',
  '--tmpfs','/var/lib/postgresql/data:rw,size=512m,mode=0700',
  '--env-file',$envFile,'postgres:17-alpine')
 $result=& docker @run 2>&1
 if($LASTEXITCODE -ne 0){throw ('Scratch Docker startup failed: '+($result|Out-String))}
 $script:created=$true
 $mapped=(& docker port $script:container '5432/tcp' 2>&1|Out-String).Trim()
 if($LASTEXITCODE -ne 0 -or $mapped -notmatch '127[.]0[.]0[.]1:([0-9]+)'){
  throw ('Scratch localhost mapping unavailable: '+$mapped)
 }
 $port=[int]$Matches[1]
 Verify 'Port cannot collide with Compose PostgreSQL port 5434' ($port -ne 5434)
 $ready=$false
 for($i=0;$i -lt 100;$i++){
  & docker exec $script:container pg_isready -U ketest -d ketest *> $null
  if($LASTEXITCODE -eq 0){$ready=$true;break}
  Start-Sleep -Milliseconds 300
 }
 Verify 'Isolated PostgreSQL ready' $ready

 Write-Host '2. Restoring existing backup ONLY to isolated PostgreSQL' -ForegroundColor Cyan
 $target=$script:container+':/tmp/restore.dump'
 $copy=& docker cp $BackupPath $target 2>&1
 if($LASTEXITCODE -ne 0){throw ('Scratch backup copy failed: '+($copy|Out-String))}
 $restored=& docker exec $script:container pg_restore -U ketest -d ketest --exit-on-error --single-transaction --no-owner --no-acl '/tmp/restore.dump' 2>&1
 if($LASTEXITCODE -ne 0){throw ('Scratch restore failed: '+($restored|Out-String))}
 Verify 'Backup restored into disposable database' $true
 Verify 'Exactly one pre-existing migration in backup' (
  (N 'SELECT count(*) FROM "__EFMigrationsHistory";') -eq 1)
 Verify 'PostgresInitial matches expected baseline' (
  (Sql 'SELECT "MigrationId" FROM "__EFMigrationsHistory";') -eq
    '20261109110301_PostgresInitial')

 $beforeUsers=N 'SELECT count(*) FROM "Users";'
 $beforeReports=N 'SELECT count(*) FROM "Reports";'
 $beforeClaims=N 'SELECT count(*) FROM "OwnershipClaims";'
 $uHash=Digest 'Users'
 $rHash=Digest 'Reports'
 $cHash=Digest 'OwnershipClaims'
 Write-Host ('Copy baseline: users='+$beforeUsers+', reports='+$beforeReports+
  ', claims='+$beforeClaims+', migrations=1')
 Verify 'Expected source count baseline (2 users, 3 reports, 0 claims)' (
  $beforeUsers -eq 2 -and $beforeReports -eq 3 -and $beforeClaims -eq 0)

 Write-Host '3. Compile backend and configure scratch-only API' -ForegroundColor Cyan
 & dotnet build $project --configuration Debug --nologo -v:q
 if($LASTEXITCODE -ne 0){throw 'Build failed. Close running admin demo and retry.'}
 $env:Database__Provider='Postgres'
 $env:ConnectionStrings__Postgres=('Host=127.0.0.1;Port='+$port+
  ';Database=ketest;Username=ketest;Password='+$password+
  ';Timeout=5;Command Timeout=20')
 $env:ASPNETCORE_ENVIRONMENT='Development'
 $env:DOTNET_ENVIRONMENT='Development'
 $env:Admin__UserIds=''
 $env:Redis__Enabled='false'
 $env:RabbitMq__Enabled='false'
 $env:Elasticsearch__Enabled='false'
 $env:Observability__Enabled='false'
 $env:LocalAi__Enabled='false'
 $env:PhotoStorage__Root=Join-Path $script:temp 'photos'
 $tcp=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
 try{$tcp.Start();$apiPort=$tcp.LocalEndpoint.Port}finally{$tcp.Stop()}
 $script:apiBase='http://127.0.0.1:'+$apiPort

 Write-Host '4. Require deliberate opt-in before applying pending migrations' -ForegroundColor Cyan
 $env:Database__ApplyPostgresMigrationsOnStartup='false'
 $started=Start-Api 'refuse'
 Verify 'Restored copy refuses startup with 3 pending migrations' (-not $started)
 Stop-Api
 $errPath=Join-Path $script:temp 'refuse.err.log'
 $stderr=if(Test-Path $errPath){[IO.File]::ReadAllText($errPath)}else{''}
 Verify 'Startup explicitly reports pending migration gate' (
  $stderr.Contains('PostgreSQL schema has pending migrations'))
 Verify 'Refused startup kept the existing migration count 1' (
  (N 'SELECT count(*) FROM "__EFMigrationsHistory";') -eq 1)

 Write-Host '5. Apply migrations ONLY to the isolated restored COPY' -ForegroundColor Cyan
 $env:Database__ApplyPostgresMigrationsOnStartup='true'
 $started=Start-Api 'apply-copy-only'
 Verify 'API started after explicit isolated-copy migrations' $started
 $ids=@((Sql 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId";') -split '\r?\n')
 $expected=@('20261109110301_PostgresInitial',
  '20261110143000_PostgresAdminRolesAndAudit',
  '20261110171500_PostgresModerationCases',
  '20261110180000_PostgresReportVisibility')
 Verify 'Exactly four migration IDs are now applied' ($ids.Count -eq 4)
 for($i=0;$i -lt 4;$i++){
  Verify ('Applied migration '+($i+1)+': '+$expected[$i]) (
   [string]::Equals([string]$ids[$i],[string]$expected[$i],[StringComparison]::Ordinal))
 }
 Verify 'New user-role column exists' (
  (N "SELECT count(*) FROM information_schema.columns WHERE table_name='Users' AND column_name='Role';") -eq 1)
 Verify 'Report visibility column exists' (
  (N "SELECT count(*) FROM information_schema.columns WHERE table_name='Reports' AND column_name='IsHidden';") -eq 1)
 foreach($table in @('AdminAuditLogs','ModerationCases','ReportVisibilityAudits')){
  Verify ($table+' table exists') (
   (N ("SELECT count(*) FROM information_schema.tables WHERE table_schema='public' AND table_name='"+$table+"';")) -eq 1)
 }
 Verify 'All original users retain ordinary User role' (
  (N 'SELECT count(*) FROM "Users" WHERE "Role" <> 0;') -eq 0)
 Verify 'All original reports remain visible' (
  (N 'SELECT count(*) FROM "Reports" WHERE "IsHidden" <> FALSE;') -eq 0)

 Write-Host '6. Compare original row counts AND data fingerprints' -ForegroundColor Cyan
 Verify 'Original Users count unchanged' ((N 'SELECT count(*) FROM "Users";') -eq $beforeUsers)
 Verify 'Original Reports count unchanged' ((N 'SELECT count(*) FROM "Reports";') -eq $beforeReports)
 Verify 'Original OwnershipClaims count unchanged' ((N 'SELECT count(*) FROM "OwnershipClaims";') -eq $beforeClaims)
 Verify 'Original Users content fingerprint unchanged' ((Digest 'Users') -ceq $uHash)
 Verify 'Original Reports content fingerprint unchanged' ((Digest 'Reports') -ceq $rHash)
 Verify 'Original OwnershipClaims content fingerprint unchanged' ((Digest 'OwnershipClaims') -ceq $cHash)
 Stop-Api

 Write-Host '7. Confirm safe restart without migration opt-in' -ForegroundColor Cyan
 $env:Database__ApplyPostgresMigrationsOnStartup='false'
 $started=Start-Api 'up-to-date'
 Verify 'Fully migrated COPY starts safely without opt-in' $started
 Verify 'All four migrations retained after restart' (
  (N 'SELECT count(*) FROM "__EFMigrationsHistory";') -eq 4)

 $script:passed=$true
 Write-Host ''
 Write-Host ('SUCCESS: '+$script:checks+' RESTORED-COPY MIGRATION REHEARSAL CHECKS PASSED.') -ForegroundColor Green
 Write-Host 'All 3 pending migrations applied ONLY to disposable restored copy.' -ForegroundColor Green
 Write-Host 'Existing Compose PostgreSQL, source rows, pgdata and host backup were untouched.' -ForegroundColor Green
}
catch{
 Write-Host ('MIGRATION REHEARSAL ERROR: '+$_.Exception.Message) -ForegroundColor Red
 Write-Host ('Temporary diagnostics (may include operational logs): '+$script:temp) -ForegroundColor Yellow
 throw
}
finally{
 Stop-Api
 if($script:created -and $script:container -match '^ke-migrate28-[a-f0-9]{12}$'){
  try{& docker stop $script:container *> $null}catch{}
 }
 foreach($key in $envKeys){
  [Environment]::SetEnvironmentVariable($key,$prior[$key],'Process')
 }
 if($script:passed -and (Split-Path $script:temp -Leaf) -match '^KE-MigrationRehearsal-[a-f0-9]{32}$'){
  Remove-Item -LiteralPath $script:temp -Recurse -Force -ErrorAction SilentlyContinue
 }
}
