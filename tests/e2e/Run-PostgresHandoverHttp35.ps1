# Step 35.4.5 - PostgreSQL HANDOVER HTTP TESTS, disposable loopback-only Docker.
# Does not use Compose PostgreSQL, production volumes or real credentials.
param([string]$RepoRoot = '')
$ErrorActionPreference='Stop'
$script:checks=0
$script:container='ke-pg3545-'+[Guid]::NewGuid().ToString('N').Substring(0,12)
$script:temp=Join-Path ([IO.Path]::GetTempPath()) ('KE-PG3545-'+[Guid]::NewGuid().ToString('N'))
$script:started=$false
$script:api=$null
$script:success=$false
$script:url=''
$script:saved=@{}
function Assert-Ok([string]$label,[bool]$ok){
 if(-not $ok){throw ('TEST FAILED: '+$label)}
 $script:checks++
 Write-Host ('[OK] '+$label) -ForegroundColor Green
}
function Get-DbCount([string]$sql){
 $r=$sql | docker exec -i $script:container psql -X -q -A -t -v ON_ERROR_STOP=1 -U ketest -d ketest 2>&1
 if($LASTEXITCODE -ne 0){throw 'Temporary PostgreSQL query failed'}
 $value=($r|Out-String).Trim()
 if($value -notmatch '^[0-9]+$'){throw 'Unexpected temporary PostgreSQL count'}
 return [int]$value
}
. (Join-Path $PSScriptRoot 'RegistrationEvidenceFixture.ps1')
function Http([string]$method,[string]$path,[object]$body=$null,[string]$token=''){
    if ($method -eq 'POST' -and $path -ceq '/api/v1/auth/register') {
        $body = Add-TestRegistrationEvidence $script:url $body
    }
 $headers=@{}
 if($token){$headers['Authorization']='Bearer '+$token}
 $request=@{Uri=$script:url+$path;Method=$method;Headers=$headers;UseBasicParsing=$true;TimeoutSec=30;ErrorAction='Stop'}
 if($null -ne $body){
  $json=ConvertTo-Json -InputObject $body -Compress -Depth 8
  $request['ContentType']='application/json; charset=utf-8'
  $request['Body']=[Text.UTF8Encoding]::new($false).GetBytes($json)
 }
 try{
  $r=Invoke-WebRequest @request
  $data=$null
  if($r.Content){$data=ConvertFrom-Json -InputObject $r.Content}
  return [pscustomobject]@{Status=[int]$r.StatusCode;Data=$data}
 }catch{
  if($null -eq $_.Exception.Response){throw}
  return [pscustomobject]@{Status=[int]$_.Exception.Response.StatusCode;Data=$null}
 }
}
function Expect([string]$label,[object]$response,[int]$status){
 Assert-Ok ($label+' HTTP '+$status) ($null -ne $response -and $response.Status -eq $status)
}
function Register([string]$email,[string]$display){
 Expect ('Register '+$display) (Http 'POST' '/api/v1/auth/register' @{
  email=$email;displayName=$display;password='SyntheticDemo123!'
 }) 202
 $r=Http 'POST' '/api/v1/auth/token' @{email=$email;password='SyntheticDemo123!'}
 Expect ('Login '+$display) $r 200
 Assert-Ok ('JWT '+$display) (-not [string]::IsNullOrWhiteSpace($r.Data.accessToken))
 return [string]$r.Data.accessToken
}
function Make-Report([string]$kind,[string]$token){
 $r=Http 'POST' '/api/v1/reports/' @{
  reportType=$kind;category='Kulaklik';title='Synthetic Sony headset';
  description='Synthetic PostgreSQL handover test';
  color='Siyah';brand='Sony';locationText='Temporary laboratory';
  occurredAt=[DateTimeOffset]::UtcNow.AddMinutes(-20).ToString('o')
 } $token
 Expect ('Create '+$kind) $r 201
 Assert-Ok ('Report ID '+$kind) ([string]$r.Data.id -match '^[0-9a-fA-F-]{36}$')
 return [string]$r.Data.id
}
try{
 Write-Host '1) Local and branch guards...' -ForegroundColor Cyan
 if(-not $RepoRoot){$RepoRoot=(Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path}
 $RepoRoot=[IO.Path]::GetFullPath($RepoRoot)
 $gitRoot=(& git -C $RepoRoot rev-parse --show-toplevel | Out-String).Trim()
 if($LASTEXITCODE -ne 0 -or -not $gitRoot){throw 'Git worktree required.'}
 Assert-Ok 'Expected repository worktree root' ([IO.Path]::GetFullPath($gitRoot) -eq [IO.Path]::GetFullPath($RepoRoot))
 $before=@(& git -C $RepoRoot status --porcelain=v1 --untracked-files=all | Sort-Object)
 if($LASTEXITCODE -ne 0){throw 'Git status failed.'}
 New-Item -ItemType Directory -Path $script:temp -Force | Out-Null
 $apiDir=Join-Path $RepoRoot 'src\KayipEsya.Api'
 $dll=Join-Path $apiDir 'bin\Debug\net10.0\KayipEsya.Api.dll'
 & dotnet build (Join-Path $RepoRoot 'KayipEsya.slnx') -c Debug --nologo -v:q
 if($LASTEXITCODE -ne 0){throw 'Build failed'}
 Assert-Ok 'API executable exists' (Test-Path $dll)
 & docker info --format '{{.ServerVersion}}' *> $null
 if($LASTEXITCODE -ne 0){throw 'Docker engine unavailable'}
 & docker image inspect 'postgres:17-alpine' --format '{{.Id}}' *> $null
 if($LASTEXITCODE -ne 0){throw 'Local postgres:17-alpine unavailable'}

 Write-Host '2) Temporary PostgreSQL (localhost, random port, no persistent volume)...' -ForegroundColor Cyan
 $bytes=New-Object byte[] 32
 $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
 try{$rng.GetBytes($bytes)}finally{$rng.Dispose()}
 $password=-join ($bytes|ForEach-Object {$_.ToString('x2')})
 $envfile=Join-Path $script:temp 'scratch.env'
 # Important for Windows PowerShell 5.1: construct every env-file line as an
 # individual string. Do not rely on expression parsing inside an array literal.
 $envLines=[string[]]@(
  'POSTGRES_USER=ketest'
  'POSTGRES_DB=ketest'
  ('POSTGRES_PASSWORD=' + $password)
 )
 [IO.File]::WriteAllLines($envfile,$envLines,[Text.UTF8Encoding]::new($false))
 $readEnv=[IO.File]::ReadAllLines($envfile,[Text.Encoding]::UTF8)
 Assert-Ok 'Scratch env file contains correct non-empty password (secret not logged)' (
  $password.Length -eq 64 -and
  $readEnv.Count -eq 3 -and
  $readEnv[0] -ceq 'POSTGRES_USER=ketest' -and
  $readEnv[1] -ceq 'POSTGRES_DB=ketest' -and
  $readEnv[2] -ceq ('POSTGRES_PASSWORD=' + $password)
 )
 # Reserve a free loopback host port. Docker's "127.0.0.1::5432"
 # random-port form is not reliably reported on this Windows Docker setup.
 # Keep a named disposable container until finally, so exit logs can be
 # captured if PostgreSQL dies during startup (without touching Compose).
 $portProbe=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
 $portProbe.Start()
 $pgPort=[int]$portProbe.LocalEndpoint.Port
 $portProbe.Stop()
 $publish='127.0.0.1:'+ $pgPort + ':5432'
 $run=@('run','--detach','--pull','never','--name',$script:container,
  '--label','com.kayipesya.scope=handover-pg-scratch',
  '--publish',$publish,'--tmpfs','/var/lib/postgresql/data:rw,size=512m,mode=0700',
  '--env-file',$envfile,'postgres:17-alpine')
 $priorErrorPreference=$ErrorActionPreference
 try {
  $ErrorActionPreference='Continue'
  $created=& docker @run 2>&1
  $runExit=$LASTEXITCODE
 } finally { $ErrorActionPreference=$priorErrorPreference }
 if($runExit -ne 0){throw 'Scratch PostgreSQL startup failed (Docker run).'}
 $script:started=$true
 # Inspect ONLY our newly created scratch container. Never output its env:
 # credentials would be exposed in user-visible console logs.
 $envJson=(& docker inspect --format '{{json .Config.Env}}' $script:container | Out-String).Trim()
 if($LASTEXITCODE -ne 0){throw 'Cannot inspect temporary container environment'}
 # Windows PowerShell 5.1's ConvertFrom-Json sometimes returns a nested array
 # for a JSON array. -ccontains then checks the wrapper object, not strings.
 # Search the original Docker JSON for three exact, quoted env entries instead.
 # Do not print the JSON: it contains a plaintext scratch password.
 $expectedDockerEntries=@(
  '"POSTGRES_USER=ketest"'
  '"POSTGRES_DB=ketest"'
  ('"POSTGRES_PASSWORD=' + $password + '"')
 )
 $envMatches=@($expectedDockerEntries | Where-Object { $envJson.Contains($_) })
 Assert-Ok 'Docker received all three scratch PostgreSQL settings (secret not logged)' (
  $envMatches.Count -eq 3
 )
 $expectedDockerEntries=$null
 $envJson=$null
 $portText=(& docker port $script:container '5432/tcp'|Out-String).Trim()
 Assert-Ok 'PostgreSQL port mapped only to expected loopback port' (
  $LASTEXITCODE -eq 0 -and
  $portText -ceq ('127.0.0.1:'+$pgPort)
 )
 $stable=0;$ready=$false
 for($i=0;$i -lt 110;$i++){
  $name=(& docker exec $script:container cat /proc/1/comm | Out-String).Trim()
  if($LASTEXITCODE -eq 0 -and $name -eq 'postgres'){
   $pref=$ErrorActionPreference
   try{
    $ErrorActionPreference='Continue'
    $ping=& docker exec $script:container psql -X -A -t -q -U ketest -d ketest -c 'SELECT 1;' 2>$null
    $status=$LASTEXITCODE
   }finally{$ErrorActionPreference=$pref}
   if($status -eq 0 -and ($ping|Out-String).Trim() -eq '1'){
    $stable++;if($stable -ge 2){$ready=$true;break}
   }else{$stable=0}
  }else{$stable=0}
  Start-Sleep -Milliseconds 500
 }
 Assert-Ok 'Scratch PostgreSQL fully initialized' $ready

 Write-Host '3) Start separate .NET API with ONLY scratch connection...' -ForegroundColor Cyan
 $socket=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
 $socket.Start()
 $apiPort=$socket.LocalEndpoint.Port
 $socket.Stop()
 $script:url='http://127.0.0.1:'+$apiPort
 $key=New-Object byte[] 48
 $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
 try{$rng.GetBytes($key)}finally{$rng.Dispose()}
 $settings=@{
  'Database__Provider'='Postgres'
  'ConnectionStrings__Postgres'=('Host=127.0.0.1;Port='+$pgPort+';Database=ketest;Username=ketest;Password='+$password+';Pooling=false;Timeout=5')
  'Database__ApplyPostgresMigrationsOnStartup'='true'
  'ASPNETCORE_ENVIRONMENT'='Development'
  'DOTNET_ENVIRONMENT'='Development'
  'StudentApplications__EnableDraftRegistration' = 'true'
  'Jwt__Secret'=[Convert]::ToBase64String($key)
  'Redis__Enabled'='false'
  'RabbitMq__Enabled'='false'
  'Elasticsearch__Enabled'='false'
  'Observability__Enabled'='false'
  'LocalAi__Enabled'='false'
  'PhotoStorage__Root'=(Join-Path $script:temp 'photos')
 }
 $stdout=Join-Path $script:temp 'api.stdout.log'
 $stderr=Join-Path $script:temp 'api.stderr.log'
 try{
  foreach($name in $settings.Keys){
   $script:saved[$name]=[Environment]::GetEnvironmentVariable($name,'Process')
   [Environment]::SetEnvironmentVariable($name,$settings[$name],'Process')
  }
  $dotnetExe=(Get-Command dotnet -ErrorAction Stop).Source
  $arguments='"'+$dll+'" --urls '+$script:url
  $script:api=Start-Process -FilePath $dotnetExe -ArgumentList $arguments -WorkingDirectory $apiDir -PassThru -WindowStyle Hidden -RedirectStandardOutput $stdout -RedirectStandardError $stderr
 }finally{
  foreach($name in $script:saved.Keys){
   [Environment]::SetEnvironmentVariable($name,$script:saved[$name],'Process')
  }
  $script:saved.Clear()
 }
 $healthy=$false
 for($i=0;$i -lt 110;$i++){
  if($script:api.HasExited){break}
  try{
   $r=Invoke-WebRequest -Uri ($script:url+'/health') -UseBasicParsing -TimeoutSec 2
   if($r.StatusCode -eq 200 -and $r.Content -match 'kayip-esya-api'){$healthy=$true;break}
  }catch{}
  Start-Sleep -Milliseconds 350
 }
 if(-not $healthy){throw ('Temporary API startup failed. Logs remain LOCAL at '+$script:temp)}
 Assert-Ok 'Scratch-backed API ready' $healthy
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
 Assert-Ok 'Exact source migration identities installed only in scratch DB' ((Get-DbCount $totalSql) -eq $expectedIds.Count -and (Get-DbCount $matchSql) -eq $expectedIds.Count)

 Write-Host '4) Real PostgreSQL API claim and handover security...' -ForegroundColor Cyan
 $s=[Guid]::NewGuid().ToString('N').Substring(0,12)
 $a=Register ('lost-'+$s+'@example.com') 'ScratchLostOwner'
 $b=Register ('found-'+$s+'@example.com') 'ScratchFoundOwner'
 $c=Register ('other-'+$s+'@example.com') 'ScratchOtherUser'
 $lost=Make-Report 'Lost' $a
 $found=Make-Report 'Found' $b
 $createdClaim=Http 'POST' '/api/v1/claims/' @{lostReportId=$lost;foundReportId=$found} $a
 Expect 'Claim created' $createdClaim 201
 $claimId=[string]$createdClaim.Data.id
 $claimPath='/api/v1/claims/'+$claimId
 $issue=$claimPath+'/handover-code'
 $deliver=$claimPath+'/deliver'
 Expect 'Preapproval handover code rejected' (Http 'POST' $issue $null $a) 409
 Expect 'Outsider code issuance denied' (Http 'POST' $issue $null $c) 404
 $approval=Http 'POST' ($claimPath+'/review') @{decision='Approve';ownershipVerified=$true} $b
 Expect 'Finder verifies and approves claim' $approval 200
 Assert-Ok 'Claim approved' ($approval.Data.status -eq 'Approved')
 Expect 'Approved claim cannot bypass code' (Http 'POST' $deliver @{} $b) 400
 $issued=Http 'POST' $issue $null $a
 Expect 'Claimant issues private challenge' $issued 200
 $code=[string]$issued.Data.code
 Assert-Ok 'Handover token is opaque' ($code -cmatch '^[A-Za-z0-9_-]{43}$')
 Expect 'Finder cannot issue claimant challenge' (Http 'POST' $issue $null $b) 404
 Expect 'Unrelated account cannot redeem' (Http 'POST' $deliver @{
  code=$code;physicalHandoverConfirmed=$true
 } $c) 404
 Expect 'Physical verification is mandatory' (Http 'POST' $deliver @{
  code=$code;physicalHandoverConfirmed=$false
 } $b) 400
 Expect 'Invalid challenge rejected' (Http 'POST' $deliver @{
  code=('A'*43);physicalHandoverConfirmed=$true
 } $b) 409

 Write-Host '5) Two concurrent attempts at the same challenge...' -ForegroundColor Cyan
 Add-Type -AssemblyName System.Net.Http
 $one=[Net.Http.HttpClient]::new();$two=[Net.Http.HttpClient]::new()
 $req1=$null;$req2=$null;$res1=$null;$res2=$null
 try{
  $one.Timeout=[TimeSpan]::FromSeconds(35)
  $two.Timeout=[TimeSpan]::FromSeconds(35)
  $uri=$script:url+$deliver
  $req1=[Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Post,$uri)
  $req2=[Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Post,$uri)
  $payload=ConvertTo-Json -InputObject @{code=$code;physicalHandoverConfirmed=$true} -Compress
  foreach($req in @($req1,$req2)){
   $req.Headers.Authorization=[Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer',$b)
   $req.Content=[Net.Http.StringContent]::new($payload,[Text.Encoding]::UTF8,'application/json')
  }
  $task1=$one.SendAsync($req1);$task2=$two.SendAsync($req2)
  $res1=$task1.GetAwaiter().GetResult();$res2=$task2.GetAwaiter().GetResult()
  $codes=@([int]$res1.StatusCode;[int]$res2.StatusCode)|Sort-Object
  Write-Host ('Concurrent PostgreSQL results: '+($codes -join ', ')) -ForegroundColor Cyan
  Assert-Ok 'Exactly one delivery succeeded and other was blocked' (
   $codes.Count -eq 2 -and $codes[0] -eq 200 -and $codes[1] -eq 409
  )
 }finally{
  foreach($item in @($res1,$res2,$req1,$req2,$one,$two)){
   if($null -ne $item){$item.Dispose()}
  }
  $payload=$null
 }
 $status=Http 'GET' $claimPath $null $a
 Expect 'Delivered claim visible to owner' $status 200
 Assert-Ok 'Claim is Delivered' ($status.Data.status -eq 'Delivered')
 Expect 'Replay rejected after consumption' (Http 'POST' $deliver @{
  code=$code;physicalHandoverConfirmed=$true
 } $b) 409
 Expect 'Issued code cannot be renewed after delivery' (Http 'POST' $issue $null $a) 409

 Write-Host '6) Scratch PostgreSQL integrity (aggregate counts only)...' -ForegroundColor Cyan
 Assert-Ok 'One token row persisted' (
  (Get-DbCount 'SELECT count(*) FROM public."ClaimHandoverTokens";') -eq 1
 )
 Assert-Ok 'Token consumed once' (
  (Get-DbCount 'SELECT count(*) FROM public."ClaimHandoverTokens" WHERE "ConsumedAtUtc" IS NOT NULL;') -eq 1
 )
 Assert-Ok 'Stored code is hex SHA-256 digest only' (
  (Get-DbCount 'SELECT count(*) FROM public."ClaimHandoverTokens" WHERE length("CodeSha256")=64;') -eq 1
 )
 Assert-Ok 'Delivery audit matches reviewer' (
  (Get-DbCount 'SELECT count(*) FROM public."ClaimHandoverTokens" t JOIN public."OwnershipClaims" c ON c."Id"=t."OwnershipClaimId" WHERE t."ConsumedById"=c."ReviewerId" AND t."ConsumedAtUtc"=c."DeliveredAtUtc";') -eq 1
 )
 Assert-Ok 'Exactly one delivered event notification' (
  (Get-DbCount 'SELECT count(*) FROM public."UserNotifications" WHERE "Kind"=4;') -eq 1
 )
 $code=$null;$a=$null;$b=$null;$c=$null
 $after=@(& git -C $RepoRoot status --porcelain=v1 --untracked-files=all|Sort-Object)
 Assert-Ok 'Git status unchanged' (($before -join '|') -ceq ($after -join '|'))
 $script:success=$true
 Write-Host ('ADIM 35.4.5 BASARILI - '+$script:checks+' checks') -ForegroundColor Green
 Write-Host 'Real Compose PostgreSQL and persistent data were untouched.' -ForegroundColor Green
}
finally{
 foreach($name in $script:saved.Keys){
  [Environment]::SetEnvironmentVariable($name,$script:saved[$name],'Process')
 }
 if($null -ne $script:api){
  try{
   if(-not $script:api.HasExited){
    Stop-Process -Id $script:api.Id -Force -ErrorAction SilentlyContinue
    $null=$script:api.WaitForExit(5000)
   }
  }catch{}
  $script:api.Dispose()
 }
 if($script:started -and $script:container -match '^ke-pg3545-[0-9a-f]{12}$'){
  # Only the uniquely named disposable scratch container may be removed.
  $cleanupPreference=$ErrorActionPreference
  try {
   $ErrorActionPreference='Continue'
   if(-not $script:success){
    $scratchLog=Join-Path $script:temp 'scratch-postgres.log'
    try {
     & docker logs $script:container 2>&1 |
       Out-File -LiteralPath $scratchLog -Encoding utf8
     Write-Host ('Scratch-only PostgreSQL diagnostics retained LOCALLY: '+$scratchLog) -ForegroundColor Yellow
    }catch{
     Write-Host 'Scratch PostgreSQL logs unavailable; other containers untouched.' -ForegroundColor Yellow
    }
   }
   & docker rm -f $script:container *> $null
   if($LASTEXITCODE -ne 0){
    Write-Host ('WARNING: inspect ONLY this scratch container: '+$script:container) -ForegroundColor Yellow
   }
  } finally { $ErrorActionPreference=$cleanupPreference }
 }
 # Delete the credential env-file even when a test fails and logs are retained.
 # Local diagnostics must not preserve a plaintext PostgreSQL password.
 $credentialFile=Join-Path $script:temp 'scratch.env'
 if(Test-Path -LiteralPath $credentialFile){
  Remove-Item -LiteralPath $credentialFile -Force -ErrorAction SilentlyContinue
 }
 if(Test-Path -LiteralPath $script:temp){
  if($script:success){
   Remove-Item -LiteralPath $script:temp -Recurse -Force -ErrorAction SilentlyContinue
  } else {
   Write-Host ('Scratch API diagnostics retained LOCALLY: '+$script:temp) -ForegroundColor Yellow
  }
 }
 Write-Host 'No real PostgreSQL migration, backup changes, commit or push.' -ForegroundColor Cyan
}
