# Disposable PostgreSQL test: new Docker container, random loopback port,
# tmpfs-only database. No real Compose services or named volumes are used.
param([string]$RepoRoot=(Join-Path $env:USERPROFILE 'Desktop\kayip-esya-eslestirme'))
$ErrorActionPreference='Stop'
$script:container='ke-pg28-'+[Guid]::NewGuid().ToString('N').Substring(0,12)
$script:created=$false
$script:api=$null
$script:passed=$false
$script:temp=Join-Path ([IO.Path]::GetTempPath()) ('KE-PgIsolated-'+[Guid]::NewGuid().ToString('N'))
$keys=@('StudentApplications__EnableDraftRegistration','Database__Provider','Database__ApplyPostgresMigrationsOnStartup','ConnectionStrings__Postgres',
 'Jwt__Secret','ASPNETCORE_ENVIRONMENT','DOTNET_ENVIRONMENT','Admin__UserIds',
 'Redis__Enabled','RabbitMq__Enabled','Elasticsearch__Enabled','Observability__Enabled',
 'LocalAi__Enabled','PhotoStorage__Root')
$previous=@{}
foreach($key in $keys){$previous[$key]=[Environment]::GetEnvironmentVariable($key,'Process')}
$script:checks=0

function Verify([string]$label,[bool]$ok){
 if(-not $ok){throw ('FAILED: '+$label)}
 $script:checks++
 Write-Host ('[OK] '+$label) -ForegroundColor Green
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
  PassThru=$true
  WindowStyle='Hidden'
  RedirectStandardOutput=(Join-Path $script:temp ($name+'.stdout.log'))
  RedirectStandardError=(Join-Path $script:temp ($name+'.stderr.log'))
 }
 $script:api=Start-Process @args
 for($i=0;$i -lt 120;$i++){
  if($script:api.HasExited){return $false}
  try{
   $h=Invoke-RestMethod -Uri ($script:apiBase+'/health') -TimeoutSec 2
   if($h.status -eq 'ok'){return $true}
  }catch{}
  Start-Sleep -Milliseconds 300
 }
 return $false
}
function Sql([string]$query){
 # Windows PowerShell 5.1's native -c argument marshalling can strip the
 # double quotes from case-sensitive PostgreSQL identifiers. Send the SQL
 # through standard input instead, preserving its exact quoting.
 # -i attaches stdin; no shell or interpolation runs inside the container.
 $result=$query | & docker exec -i $script:container psql -X -U 'ketest' -d 'ketest' -t -A -v 'ON_ERROR_STOP=1' 2>&1
 if($LASTEXITCODE -ne 0){throw ('Scratch SQL failed: '+($result | Out-String))}
 return ($result | Out-String).Trim()
}
. (Join-Path $PSScriptRoot 'RegistrationEvidenceFixture.ps1')
function Api([string]$verb,[string]$path,[object]$body=$null,[string]$token=''){
    if ($verb -eq 'POST' -and $path -ceq '/api/v1/auth/register') {
        $body = Add-TestRegistrationEvidence $script:apiBase $body
    }
 $headers=@{}
 if($token){$headers.Authorization='Bearer '+$token}
 $request=@{Uri=$script:apiBase+$path;Method=$verb;Headers=$headers;TimeoutSec=20;ErrorAction='Stop'}
 if($null -ne $body){
  $request.ContentType='application/json; charset=utf-8'
  $json=ConvertTo-Json -InputObject $body -Compress -Depth 6
  $request.Body=[Text.UTF8Encoding]::new($false).GetBytes($json)
 }
 return Invoke-RestMethod @request
}
try{
 $RepoRoot=[IO.Path]::GetFullPath($RepoRoot)
 $script:projectDir=Join-Path $RepoRoot 'src\KayipEsya.Api'
 $project=Join-Path $script:projectDir 'KayipEsya.Api.csproj'
 $script:dll=Join-Path $script:projectDir 'bin\Debug\net10.0\KayipEsya.Api.dll'
 if(-not (Test-Path -LiteralPath $project)){throw 'API project missing. Check -RepoRoot.'}
 & docker info --format '{{.ServerVersion}}' *> $null
 if($LASTEXITCODE -ne 0){throw 'Docker Desktop is not running.'}
 & docker image inspect 'postgres:17-alpine' *> $null
 if($LASTEXITCODE -ne 0){throw 'postgres:17-alpine is not locally available; no pull attempted.'}

 New-Item -ItemType Directory -Path $script:temp -Force | Out-Null
 $bytes=New-Object byte[] 32
 $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
 try{
  $rng.GetBytes($bytes)
  $password=(-join ($bytes|ForEach-Object{$_.ToString('x2')}))
  $rng.GetBytes($bytes)
  $env:Jwt__Secret=[Convert]::ToBase64String($bytes)
 }finally{$rng.Dispose()}
 $envPath=Join-Path $script:temp 'postgres.env'
 [IO.File]::WriteAllLines($envPath,@('POSTGRES_USER=ketest','POSTGRES_DB=ketest',
  ('POSTGRES_PASSWORD='+$password)),[Text.UTF8Encoding]::new($false))

 Write-Host '1. New tmpfs-only PostgreSQL container (not Docker Compose)' -ForegroundColor Cyan
 $run=@('run','--detach','--rm','--pull','never','--name',$script:container,
        '--label','com.kayipesya.scope=isolated-pg-migration-test',
        '--publish','127.0.0.1::5432',
        '--tmpfs','/var/lib/postgresql/data:rw,size=512m,mode=0700',
        '--env-file',$envPath,'postgres:17-alpine')
 $started=& docker @run 2>&1
 if($LASTEXITCODE -ne 0){throw ('Docker scratch startup failed: '+($started|Out-String))}
 $script:created=$true
 $mapped=(& docker port $script:container '5432/tcp' 2>&1|Out-String).Trim()
 if($LASTEXITCODE -ne 0 -or $mapped -notmatch '127[.]0[.]0[.]1:([0-9]+)'){
  throw ('Scratch port mapping unavailable: '+$mapped)
 }
 $port=[int]$Matches[1]
 Verify 'Scratch PostgreSQL does not use real Compose port 5434' ($port -ne 5434)
 $ready=$false
 for($n=0;$n -lt 100;$n++){
  & docker exec $script:container pg_isready -U 'ketest' -d 'ketest' *> $null
  if($LASTEXITCODE -eq 0){$ready=$true;break}
  Start-Sleep -Milliseconds 300
 }
 Verify 'Scratch PostgreSQL is ready' $ready

 Write-Host '2. Building backend (close a running demo API first)' -ForegroundColor Cyan
 & dotnet build $project --configuration Debug --nologo -v:q
 if($LASTEXITCODE -ne 0){throw 'Build failed; close the demo to unlock DLLs and retry.'}
 $env:Database__Provider='Postgres'
 $env:ConnectionStrings__Postgres=('Host=127.0.0.1;Port='+$port+
  ';Database=ketest;Username=ketest;Password='+$password+';Timeout=5;Command Timeout=20')
 $env:ASPNETCORE_ENVIRONMENT='Development'
 $env:DOTNET_ENVIRONMENT='Development'
 $env:StudentApplications__EnableDraftRegistration = 'true'
 $env:Admin__UserIds=''
 $env:Redis__Enabled='false'
 $env:RabbitMq__Enabled='false'
 $env:Elasticsearch__Enabled='false'
 $env:Observability__Enabled='false'
 $env:LocalAi__Enabled='false'
 $env:PhotoStorage__Root=Join-Path $script:temp 'photos'
 $listener=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
 try{$listener.Start();$apiPort=$listener.LocalEndpoint.Port}finally{$listener.Stop()}
 $script:apiBase='http://127.0.0.1:'+$apiPort

 Write-Host '3. Verifying default NO-MIGRATION startup behavior' -ForegroundColor Cyan
 $env:Database__ApplyPostgresMigrationsOnStartup='false'
 $initial=Start-Api 'no-opt-in'
 Verify 'API refuses pending migration without opt-in' (-not $initial)
 Stop-Api
 $stderrPath=Join-Path $script:temp 'no-opt-in.stderr.log'
 $stderr=if(Test-Path $stderrPath){[IO.File]::ReadAllText($stderrPath)}else{''}
 Verify 'Refusal names the pending migrations' ($stderr.Contains('PostgreSQL schema has pending migrations'))
 Verify 'Refusal left migration history absent' ((Sql "SELECT count(*) FROM pg_tables WHERE schemaname='public' AND tablename='__EFMigrationsHistory';") -eq '0')

 Write-Host '4. Opt-in migration of SCRATCH PostgreSQL ONLY' -ForegroundColor Cyan
 $env:Database__ApplyPostgresMigrationsOnStartup='true'
 $up=Start-Api 'explicit-scratch'
 Verify 'Opt-in API started after scratch migrations' $up
 $migrationDir=Join-Path $RepoRoot 'src\KayipEsya.Api\Data\PostgresMigrations'
 $expectedIds=@(Get-ChildItem -LiteralPath $migrationDir -File -Filter '*.cs' | ForEach-Object {
  $migrationSource=[IO.File]::ReadAllText($_.FullName)
  $match=[regex]::Match($migrationSource,'\[Migration\("([0-9]{14}_[A-Za-z0-9_]+)"\)\]')
  if($match.Success){
   $id=$match.Groups[1].Value
   if($_.Name -cne ($id+'.cs') -and $_.Name -cne ($id+'.Designer.cs')){
    throw 'Unexpected migration identity.'
   }
   if(-not (Test-Path -LiteralPath (Join-Path $migrationDir ($id+'.cs')))){
    throw 'Migration implementation missing.'
   }
   $id
  }elseif($_.Name -like '*.Designer.cs'){
   throw 'Migration designer identity missing.'
  }
 } | Sort-Object)
 if($expectedIds.Count -lt 14 -or @($expectedIds|Select-Object -Unique).Count -ne $expectedIds.Count){
  throw 'Incomplete or duplicate migration chain.'
 }
 if($expectedIds -cnotcontains '20261117150000_PostgresClaimMessages'){
  throw 'ClaimMessages migration missing.'
 }
 if($expectedIds -cnotcontains '20261128155747_PostgresStudentApprovalPrivacy'){
  throw 'Student approval migration missing.'
 }
 Write-Host "Expected migration count: $($expectedIds.Count)" -ForegroundColor Cyan
 $expectedSql=($expectedIds|ForEach-Object {"'"+$_+"'"}) -join ','
 $totalSql='SELECT count(*) FROM "__EFMigrationsHistory";'
 $matchSql='SELECT count(*) FROM "__EFMigrationsHistory" WHERE "MigrationId" IN ('+$expectedSql+');'
 Verify 'Exact source migration identities installed only in scratch DB' ([int](Sql $totalSql) -eq $expectedIds.Count -and [int](Sql $matchSql) -eq $expectedIds.Count)
 Verify 'IsHidden column exists' ((Sql "SELECT count(*) FROM information_schema.columns WHERE table_name='Reports' AND column_name='IsHidden';") -eq '1')
 Verify 'ModerationCases table exists' ((Sql "SELECT count(*) FROM information_schema.tables WHERE table_name='ModerationCases';") -eq '1')
 Verify 'ReportVisibilityAudits table exists' ((Sql "SELECT count(*) FROM information_schema.tables WHERE table_name='ReportVisibilityAudits';") -eq '1')

 Write-Host '5. Writing only demo users, one report and one complaint' -ForegroundColor Cyan
 $tag=[Guid]::NewGuid().ToString('N')
 $loginPass='DemoTemp123456!'
 $mailA='pg-a-'+$tag+'@example.com'
 $mailB='pg-b-'+$tag+'@example.com'
 $a=Api 'POST' '/api/v1/auth/register' @{email=$mailA;password=$loginPass;displayName='Test A'}
 $b=Api 'POST' '/api/v1/auth/register' @{email=$mailB;password=$loginPass;displayName='Test B'}
 Verify 'Two registration requests accepted' ([bool]$a.message -and [bool]$b.message)
 $ta=Api 'POST' '/api/v1/auth/token' @{email=$mailA;password=$loginPass}
 $tb=Api 'POST' '/api/v1/auth/token' @{email=$mailB;password=$loginPass}
 Verify 'Both test users logged in' ([bool]$ta.accessToken -and [bool]$tb.accessToken)
 $meA=Api 'GET' '/api/v1/auth/me' $null $ta.accessToken
 $meB=Api 'GET' '/api/v1/auth/me' $null $tb.accessToken
 Verify 'Both identities available only after authentication' ([bool]$meA.id -and [bool]$meB.id)
 $report=Api 'POST' '/api/v1/reports/' @{
  reportType='Lost';category='Kulaklik';title='Scratch Postgres kulaklik'
  description='Only temporary data';color='Siyah';brand='Sony'
  locationText='Lab';occurredAt=[DateTimeOffset]::UtcNow.AddMinutes(-20).ToString('o')
 } $ta.accessToken
 Verify 'Report created in scratch PostgreSQL' ([bool]$report.id)
 $flag=Api 'POST' '/api/v1/moderation/flags' @{
  targetType='Report';targetId=$report.id;reason='IncorrectInformation'
  note='Temporary integration test needs a review.'
 } $tb.accessToken
 Verify 'Moderation case created in scratch PostgreSQL' ([bool]$flag.id)
 Verify 'Two users exist in scratch PostgreSQL' ((Sql 'SELECT count(*) FROM "Users";') -eq '2')
 Verify 'One report exists in scratch PostgreSQL' ((Sql 'SELECT count(*) FROM "Reports";') -eq '1')
 Verify 'One complaint exists in scratch PostgreSQL' ((Sql 'SELECT count(*) FROM "ModerationCases";') -eq '1')
 Verify 'New report is visible by default' ((Sql 'SELECT count(*) FROM "Reports" WHERE "IsHidden" = FALSE;') -eq '1')
 $script:passed=$true
 Write-Host ('SUCCESS: '+$script:checks+' isolated PostgreSQL checks passed.') -ForegroundColor Green
 Write-Host 'Existing Docker Compose and persistent volumes untouched.' -ForegroundColor Green
}
catch{
 Write-Host ('ISOLATED POSTGRES TEST FAILED: '+$_.Exception.Message) -ForegroundColor Red
 Write-Host ('Temporary diagnostics folder: '+$script:temp) -ForegroundColor Yellow
 throw
}
finally{
 Stop-Api
 if($script:created -and $script:container -match '^ke-pg28-[0-9a-f]{12}$'){
  # The --rm flag removes ONLY our uniquely-named ephemeral container.
  & docker stop $script:container *> $null
 }
 foreach($key in $keys){[Environment]::SetEnvironmentVariable($key,$previous[$key],'Process')}
 if($script:passed -and
    (Split-Path $script:temp -Leaf) -match '^KE-PgIsolated-[0-9a-f]{32}$' -and
    (Test-Path -LiteralPath $script:temp)){
  Remove-Item -LiteralPath $script:temp -Recurse -Force -ErrorAction SilentlyContinue
 }
}
