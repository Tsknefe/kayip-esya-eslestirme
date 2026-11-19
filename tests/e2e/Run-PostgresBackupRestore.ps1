# Step 28.8.4: backup and isolated restore of the existing Compose PostgreSQL.
# Windows PowerShell 5.1. NO migrations and NO changes to source database rows.
param([string]$BackupDirectory = '')
$ErrorActionPreference='Stop'
$script:sourceContainer=''
$script:scratchContainer='ke-restore28-'+[Guid]::NewGuid().ToString('N').Substring(0,12)
$script:scratchStarted=$false
$script:sourceTemp='/tmp/ke28_backup_'+[Guid]::NewGuid().ToString('N')+'.dump'
$script:backupPart=''
$script:backupFinal=''
$script:envFile=Join-Path ([IO.Path]::GetTempPath()) ('ke28-restore-'+[Guid]::NewGuid().ToString('N')+'.env')
$script:checks=0

function Verify([string]$label,[bool]$condition){
 if(-not $condition){throw ('BACKUP/RESTORE FAILED: '+$label)}
 $script:checks++
 Write-Host ('[OK] '+$label) -ForegroundColor Green
}
function Read-Count([string]$container,[string]$user,[string]$db,[string]$sql){
 # Pipe SQL to psql - preserve quoted identifiers under Windows PowerShell 5.1.
 $batch='BEGIN TRANSACTION READ ONLY;'+[Environment]::NewLine+$sql+[Environment]::NewLine+'COMMIT;'
 $result=$batch | & docker exec -i $container psql -X -q -A -t -v ON_ERROR_STOP=1 -U $user -d $db 2>&1
 if($LASTEXITCODE -ne 0){throw ('Read-only SQL failed: '+($result|Out-String))}
 $lines=@($result|ForEach-Object{[string]$_}|Where-Object{$_.Trim().Length -gt 0})
 if($lines.Count -ne 1 -or $lines[0] -notmatch '^[0-9]+$'){
  throw ('Count query did not return a single number: '+($lines|Out-String))
 }
 return [long]$lines[0]
}
function Get-Counts([string]$container,[string]$user,[string]$db){
 return @{
  users=(Read-Count $container $user $db 'SELECT count(*) FROM "Users";')
  reports=(Read-Count $container $user $db 'SELECT count(*) FROM "Reports";')
  claims=(Read-Count $container $user $db 'SELECT count(*) FROM "OwnershipClaims";')
  migrations=(Read-Count $container $user $db 'SELECT count(*) FROM "__EFMigrationsHistory";')
 }
}
try{
 Write-Host '1. Locate existing Compose PostgreSQL (no lifecycle operations)' -ForegroundColor Cyan
 $ids=@(& docker ps --quiet --filter 'label=com.docker.compose.project=kayip-esya-local' --filter 'label=com.docker.compose.service=postgres')
 if($LASTEXITCODE -ne 0){throw 'Docker Desktop unavailable.'}
 $ids=@($ids|Where-Object{-not [string]::IsNullOrWhiteSpace($_)})
 Verify 'Exactly one existing Compose PostgreSQL found' ($ids.Count -eq 1)
 $script:sourceContainer=[string]$ids[0]
 Verify 'Source container ID is valid' ($script:sourceContainer -match '^[a-f0-9]{12,64}$')
 $mountJson=(& docker inspect --format '{{json .Mounts}}' $script:sourceContainer|Out-String).Trim()
 if($LASTEXITCODE -ne 0){throw 'Could not inspect PostgreSQL mount.'}
 $mounts=ConvertFrom-Json -InputObject $mountJson
 $volumes=@($mounts|Where-Object{$_.Destination -eq '/var/lib/postgresql/data'})
 Verify 'Source PostgreSQL data uses a persistent named volume' ($volumes.Count -eq 1 -and $volumes[0].Type -eq 'volume')
 $sourceUser=(& docker exec $script:sourceContainer printenv POSTGRES_USER|Out-String).Trim()
 if($LASTEXITCODE -ne 0){throw 'POSTGRES_USER unavailable.'}
 $sourceDb=(& docker exec $script:sourceContainer printenv POSTGRES_DB|Out-String).Trim()
 if($LASTEXITCODE -ne 0){throw 'POSTGRES_DB unavailable.'}
 Verify 'Source database and role identifier format' (
  $sourceUser -cmatch '^[A-Za-z_][A-Za-z_0-9]{0,62}$' -and
  $sourceDb -cmatch '^[A-Za-z_][A-Za-z_0-9]{0,62}$')
 $image=(& docker inspect --format '{{.Config.Image}}' $script:sourceContainer|Out-String).Trim()
 Verify 'Postgres 17-alpine is the source image' ($image -eq 'postgres:17-alpine')

 if([string]::IsNullOrWhiteSpace($BackupDirectory)){
  if(Test-Path -LiteralPath 'D:\'){$BackupDirectory='D:\KayipEsya-Backups'}
  else{$BackupDirectory=Join-Path $env:USERPROFILE 'Documents\KayipEsya-Backups'}
 }
 $BackupDirectory=[IO.Path]::GetFullPath($BackupDirectory)
 New-Item -ItemType Directory -Path $BackupDirectory -Force|Out-Null
 $name='kayipesya_pg17_'+(Get-Date -Format 'yyyyMMdd_HHmmss')+'_'+[Guid]::NewGuid().ToString('N').Substring(0,8)
 $script:backupFinal=Join-Path $BackupDirectory ($name+'.dump')
 $script:backupPart=$script:backupFinal+'.partial'
 Verify 'Backup path is new' (
  -not (Test-Path -LiteralPath $script:backupFinal) -and
  -not (Test-Path -LiteralPath $script:backupPart))
 Write-Host ('Backup destination: '+$script:backupFinal)

 Write-Host '2. Read metadata only (no user values)' -ForegroundColor Cyan
 $sourceCounts=Get-Counts $script:sourceContainer $sourceUser $sourceDb
 Write-Host ('Users='+$sourceCounts.users+', reports='+$sourceCounts.reports+
  ', claims='+$sourceCounts.claims+', migration history='+$sourceCounts.migrations)

 Write-Host '3. Create PostgreSQL custom archive using pg_dump' -ForegroundColor Cyan
 # Custom archive first written to container /tmp, NOT the PostgreSQL data volume.
 $dumpOutput=& docker exec $script:sourceContainer pg_dump -U $sourceUser -d $sourceDb --format=custom --compress=6 --no-owner --no-acl --file=$script:sourceTemp 2>&1
 if($LASTEXITCODE -ne 0){throw ('pg_dump failed: '+($dumpOutput|Out-String))}
 Verify 'pg_dump custom backup created' $true
 $copyFrom=$script:sourceContainer+':'+$script:sourceTemp
 $copy=& docker cp $copyFrom $script:backupPart 2>&1
 if($LASTEXITCODE -ne 0){throw ('Backup copy failed: '+($copy|Out-String))}
 Verify 'Backup archive copied to host' (
  (Test-Path -LiteralPath $script:backupPart) -and
  (Get-Item -LiteralPath $script:backupPart).Length -gt 1024)
 $stream=[IO.File]::OpenRead($script:backupPart)
 try{$magic=New-Object byte[] 5;$read=$stream.Read($magic,0,5)}
 finally{$stream.Dispose()}
 Verify 'Archive header is PostgreSQL PGDMP' (
  $read -eq 5 -and [Text.Encoding]::ASCII.GetString($magic) -ceq 'PGDMP')
 Move-Item -LiteralPath $script:backupPart -Destination $script:backupFinal -ErrorAction Stop
 $sha=(Get-FileHash -LiteralPath $script:backupFinal -Algorithm SHA256).Hash
 Verify 'Backup SHA256 verified' ($sha -match '^[0-9A-F]{64}$')

 Write-Host '4. Restore into a NEW tmpfs-only container (no published port)' -ForegroundColor Cyan
 $imageCheck=& docker image inspect 'postgres:17-alpine' --format '{{.Id}}' 2>&1
 if($LASTEXITCODE -ne 0){throw 'Local postgres:17-alpine image absent. Backup preserved.'}
 $bytes=New-Object byte[] 32
 $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
 try{$rng.GetBytes($bytes)}finally{$rng.Dispose()}
 $scratchPassword=-join ($bytes|ForEach-Object{$_.ToString('x2')})
 [IO.File]::WriteAllLines($script:envFile,@(
  'POSTGRES_USER=ketest','POSTGRES_DB=ketest',('POSTGRES_PASSWORD='+$scratchPassword)
 ),[Text.UTF8Encoding]::new($false))
 $runResult=& docker run --detach --rm --pull never --name $script:scratchContainer --label 'com.kayipesya.scope=isolated-pg-restore-test' --tmpfs '/var/lib/postgresql/data:rw,size=512m,mode=0700' --env-file $script:envFile 'postgres:17-alpine' 2>&1
 if($LASTEXITCODE -ne 0){throw ('Scratch container failed: '+($runResult|Out-String))}
 $script:scratchStarted=$true
 Verify 'Isolated restore container created' $true
 # During postgres:17 initdb the temporary postmaster may look "ready".
 # Wait until PID 1 is the final postgres process, then require two successful
 # SQL probes. Expected failed probes must not throw in Windows PowerShell 5.1.
 $ready=$false
 $stableProbes=0
 for($i=0;$i -lt 100;$i++){
  $pidOneName=(& docker exec $script:scratchContainer cat /proc/1/comm|Out-String).Trim()
  if($LASTEXITCODE -eq 0 -and $pidOneName -eq 'postgres'){
   $savedPreference=$ErrorActionPreference
   try{
    $ErrorActionPreference='Continue'
    $probe=& docker exec $script:scratchContainer psql -X -q -A -t -U 'ketest' -d 'ketest' -c 'SELECT 1;' 2>$null
    $probeExit=$LASTEXITCODE
   }finally{$ErrorActionPreference=$savedPreference}
   if($probeExit -eq 0 -and ($probe|Out-String).Trim() -eq '1'){
    $stableProbes++
    if($stableProbes -ge 2){$ready=$true;break}
   }else{$stableProbes=0}
  }else{$stableProbes=0}
  Start-Sleep -Milliseconds 750
 }
 Verify 'Isolated PostgreSQL stable after final server startup' $ready
 $copyTo=$script:scratchContainer+':/tmp/restore.dump'
 $copyResult=& docker cp $script:backupFinal $copyTo 2>&1
 if($LASTEXITCODE -ne 0){throw ('Copy to scratch container failed: '+($copyResult|Out-String))}
 Verify 'Archive copied into isolated container' $true
 $restoreResult=& docker exec $script:scratchContainer pg_restore -U 'ketest' -d 'ketest' --exit-on-error --single-transaction --no-owner --no-acl '/tmp/restore.dump' 2>&1
 if($LASTEXITCODE -ne 0){throw ('pg_restore failed; host backup preserved: '+($restoreResult|Out-String))}
 Verify 'Backup restored in one transaction' $true

 Write-Host '5. Compare source snapshot counts to restored counts' -ForegroundColor Cyan
 $restoredCounts=Get-Counts $script:scratchContainer 'ketest' 'ketest'
 Write-Host ('Restored users='+$restoredCounts.users+', reports='+$restoredCounts.reports+
  ', claims='+$restoredCounts.claims+', migration history='+$restoredCounts.migrations)
 foreach($key in @('users','reports','claims','migrations')){
  Verify ('Restore count '+$key+' matches') ($sourceCounts[$key] -eq $restoredCounts[$key])
 }
 Write-Host ''
 Write-Host 'SUCCESS: POSTGRES BACKUP AND ISOLATED RESTORE VERIFIED.' -ForegroundColor Green
 Write-Host ('Backup path: '+$script:backupFinal)
 Write-Host ('Backup bytes: '+(Get-Item -LiteralPath $script:backupFinal).Length)
 Write-Host ('SHA256: '+$sha)
 Write-Host ('Checks passed: '+$script:checks)
 Write-Host 'Actual PostgreSQL data, migrations and Compose volumes were unchanged.' -ForegroundColor Green
 Write-Host 'Store this backup securely and keep a second protected copy.' -ForegroundColor Yellow
}
catch{
 Write-Host ('BACKUP/RESTORE ERROR: '+$_.Exception.Message) -ForegroundColor Red
 if($script:backupFinal -and (Test-Path -LiteralPath $script:backupFinal)){
  Write-Host ('Backup retained despite verification failure: '+$script:backupFinal) -ForegroundColor Yellow
 }
 throw
}
finally{
 # Stop ONLY the unique temporary restore container created by this script.
 if($script:scratchStarted -and $script:scratchContainer -match '^ke-restore28-[a-f0-9]{12}$'){
  try{& docker stop $script:scratchContainer *> $null}catch{}
 }
 # Remove ONLY the /tmp archive created by this script in the source container.
 if($script:sourceContainer -match '^[a-f0-9]{12,64}$' -and
    $script:sourceTemp -match '^/tmp/ke28_backup_[a-f0-9]{32}[.]dump$'){
  try{& docker exec $script:sourceContainer rm -f -- $script:sourceTemp *> $null}catch{}
 }
 if(Test-Path -LiteralPath $script:envFile){
  Remove-Item -LiteralPath $script:envFile -Force -ErrorAction SilentlyContinue
 }
 if($script:backupPart -and (Test-Path -LiteralPath $script:backupPart)){
  Remove-Item -LiteralPath $script:backupPart -Force -ErrorAction SilentlyContinue
 }
}
