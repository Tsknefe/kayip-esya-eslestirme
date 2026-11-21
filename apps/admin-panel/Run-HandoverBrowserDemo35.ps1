# Step 35.4.7. Temporary two-account browser demo of QR handover, SQLite ONLY.
# No real PostgreSQL, persistent project DB, real photos, Redis or RabbitMQ.
# Keep this PowerShell window open while using the user portal.
param([string]$RepoRoot=(Join-Path $env:USERPROFILE 'Desktop\kayip-esya-eslestirme'),
      [int]$ApiPort=5080, [int]$UiPort=5173)

$ErrorActionPreference='Stop'
$script:api=$null
$script:ui=$null
$script:demoReady=$false
$script:tempDir=Join-Path ([IO.Path]::GetTempPath()) ('KE-HandoverDemo-'+[Guid]::NewGuid().ToString('N'))
$script:base='http://127.0.0.1:'+$ApiPort
$script:front='http://127.0.0.1:'+$UiPort
$names=@('Database__Provider','ConnectionStrings__Default','ASPNETCORE_ENVIRONMENT',
 'DOTNET_ENVIRONMENT','Jwt__Secret','Redis__Enabled','RabbitMq__Enabled',
 'Elasticsearch__Enabled','Observability__Enabled','LocalAi__Enabled',
 'PhotoStorage__Root','Admin__UserIds','Cors__AllowedOrigins__0')
$old=@{}
foreach($key in $names){$old[$key]=[Environment]::GetEnvironmentVariable($key,'Process')}

function Require-FreePort([int]$Port){
 if($Port -lt 1024 -or $Port -gt 65535){throw "Invalid port: $Port"}
 $listener=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,$Port)
 try{$listener.Start()}catch{throw "Port $Port is already occupied. Use a different port."}
 finally{$listener.Stop()}
}
function Api([string]$Verb,[string]$Path,[object]$Body=$null,[string]$Token=''){
 $headers=@{}
 if($Token){$headers.Authorization='Bearer '+$Token}
 $params=@{Uri=$script:base+$Path;Method=$Verb;Headers=$headers;TimeoutSec=20;ErrorAction='Stop'}
 if($null -ne $Body){
  $params.ContentType='application/json; charset=utf-8'
  $data=ConvertTo-Json -InputObject $Body -Depth 6 -Compress
  $params.Body=[Text.UTF8Encoding]::new($false).GetBytes($data)
 }
 return Invoke-RestMethod @params
}
function Stop-Api {
 if($null -ne $script:api){
  try{
   if(-not $script:api.HasExited){
    Stop-Process -Id $script:api.Id -Force -ErrorAction SilentlyContinue
    $null=$script:api.WaitForExit(3500)
   }
  }finally{$script:api.Dispose();$script:api=$null}
 }
}
function Start-Api([string]$Name){
 $args=@{
  FilePath=(Get-Command dotnet).Source
  ArgumentList=('"' + $script:dll + '" --urls ' + $script:base)
  WorkingDirectory=$script:apiDir
  PassThru=$true
  WindowStyle='Hidden'
  RedirectStandardOutput=(Join-Path $script:tempDir ('api-'+$Name+'.out.log'))
  RedirectStandardError=(Join-Path $script:tempDir ('api-'+$Name+'.err.log'))
 }
 $script:api=Start-Process @args
 for($n=0;$n -lt 65;$n++){
  if($script:api.HasExited){break}
  try{
   $response=Invoke-RestMethod ($script:base+'/health') -TimeoutSec 2
   if($response.status -eq 'ok'){return}
  }catch{}
  Start-Sleep -Milliseconds 350
 }
 throw ('Temporary API did not start. See '+$script:tempDir)
}
function Account([string]$Email,[string]$Name,[string]$Password){
 $reg=Api 'POST' '/api/v1/auth/register' @{
  email=$Email;displayName=$Name;password=$Password
 }
 $login=Api 'POST' '/api/v1/auth/token' @{email=$Email;password=$Password}
 if(-not $reg.id -or -not $login.accessToken){throw "Demo registration failed for $Name"}
 return [pscustomobject]@{Id=[string]$reg.id;Token=[string]$login.accessToken}
}
try{
 $RepoRoot=[IO.Path]::GetFullPath($RepoRoot)
 $script:apiDir=Join-Path $RepoRoot 'src\KayipEsya.Api'
 $uiDir=Join-Path $RepoRoot 'apps\admin-panel'
 $script:dll=Join-Path $script:apiDir 'bin\Debug\net10.0\KayipEsya.Api.dll'
 if(-not (Test-Path (Join-Path $uiDir 'user-portal\index.html'))){throw 'User portal files missing.'}
 $actualBranch=(& git -C $RepoRoot branch --show-current | Out-String).Trim()
 if($actualBranch -ne 'feature/step35-4-secure-handover'){throw 'Unexpected Git branch.'}
 $expectedLocal=@(
   'src/KayipEsya.Api/Data/Migrations/AppDbContextModelSnapshot.cs'
   'src/KayipEsya.Api/Data/PostgresMigrations/PostgresAppDbContextModelSnapshot.cs'
   'src/KayipEsya.Api/Data/Migrations/20261121084951_AddClaimHandoverTokens.cs'
   'src/KayipEsya.Api/Data/Migrations/20261121084951_AddClaimHandoverTokens.Designer.cs'
   'src/KayipEsya.Api/Data/PostgresMigrations/20261121084954_PostgresClaimHandoverTokens.cs'
   'src/KayipEsya.Api/Data/PostgresMigrations/20261121084954_PostgresClaimHandoverTokens.Designer.cs'
 )
 $local=@(& git -C $RepoRoot status --porcelain=v1 --untracked-files=all | Sort-Object)
 $localPaths=@($local | ForEach-Object {$_.Substring(3).Replace('\','/')} | Sort-Object)
 if($local.Count -ne 6 -or ($localPaths -join '|') -cne (($expectedLocal | Sort-Object) -join '|')){
   throw 'Expected six uncommitted migration/snapshot files only. No files changed.'
 }
 if($ApiPort -eq $UiPort){throw 'API and UI ports must differ.'}
 Require-FreePort $ApiPort
 Require-FreePort $UiPort
 Write-Host '1) Compiling temporary handover demo backend...' -ForegroundColor Cyan
 & dotnet build (Join-Path $RepoRoot 'KayipEsya.slnx') --configuration Debug --nologo -v:q
 if($LASTEXITCODE -ne 0){throw 'Build failed. No demo data created.'}
 New-Item -ItemType Directory -Path $script:tempDir -Force | Out-Null
 $env:Database__Provider='Sqlite'
 $env:ConnectionStrings__Default='Data Source='+(Join-Path $script:tempDir 'demo.db')
 $env:ASPNETCORE_ENVIRONMENT='Development'
 $env:DOTNET_ENVIRONMENT='Development'
 $env:Redis__Enabled='false'
 $env:RabbitMq__Enabled='false'
 $env:Elasticsearch__Enabled='false'
 $env:Observability__Enabled='false'
 $env:LocalAi__Enabled='false'
 $env:PhotoStorage__Root=Join-Path $script:tempDir 'photos'
 $env:Admin__UserIds=''
 $env:Cors__AllowedOrigins__0=$script:front
 $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
 try{
  $key=New-Object byte[] 48
  $rng.GetBytes($key)
  $env:Jwt__Secret=[Convert]::ToBase64String($key)
  $passbytes=New-Object byte[] 18
  $rng.GetBytes($passbytes)
  $password='Test!'+[Convert]::ToBase64String($passbytes).Replace('+','A').Replace('/','B').TrimEnd('=')
 }finally{$rng.Dispose()}

 Write-Host '2) Creating isolated SQLite accounts, claim and approved handover...' -ForegroundColor Cyan
 Start-Api 'setup'
 $salt=[Guid]::NewGuid().ToString('N')
 $lostEmail='demo-lost-'+$salt+'@example.com'
 $foundEmail='demo-found-'+$salt+'@example.com'
 $lostUser=Account $lostEmail 'Kaybeden Kullanici' $password
 $foundUser=Account $foundEmail 'Bulan Kullanici' $password
 $when=[DateTimeOffset]::UtcNow.AddMinutes(-30).ToString('o')
 $lost=Api 'POST' '/api/v1/reports/' @{
  reportType='Lost';category='Kulaklik';title='Siyah kablosuz kulaklik'
  description='Gecici demo kaydi';color='Siyah';brand='Sony'
  locationText='Kutuphane';occurredAt=$when
 } $lostUser.Token
 $found=Api 'POST' '/api/v1/reports/' @{
  reportType='Found';category='Kulaklik';title='Kutuphane siyah kulaklik'
  description='Gecici demo kaydi';color='Siyah';brand='Sony'
  locationText='Kutuphane';occurredAt=$when
 } $foundUser.Token
 $claim=Api 'POST' '/api/v1/claims/' @{
  lostReportId=$lost.id;foundReportId=$found.id
 } $lostUser.Token
 if(-not $claim.id){throw 'Demo claim was not created.'}
 $approval=Api 'POST' ('/api/v1/claims/'+$claim.id+'/review') @{
  decision='Approve'
  ownershipVerified=$true
 } $foundUser.Token
 if($approval.status -ne 'Approved'){throw 'Synthetic claim approval failed.'}

 Write-Host '3) Serving user portal with two approved synthetic accounts...' -ForegroundColor Cyan
 # Windows may resolve "python" to a Microsoft Store alias that does not
 # provide Python itself. Prefer a verified interpreter, then the py launcher.
 $pythonExecutable=$null
 $pythonArguments=''
 foreach($candidate in @('python','py')){
  $command=Get-Command $candidate -ErrorAction SilentlyContinue
  if($null -eq $command){continue}
  try{
   $candidateArgs=if($candidate -eq 'py'){@('-3','--version')}else{@('--version')}
   $versionText=(& $command.Source @candidateArgs 2>&1 | Out-String).Trim()
   if($LASTEXITCODE -eq 0 -and $versionText -match 'Python 3[.][0-9]+'){
    $pythonExecutable=$command.Source
    $pythonArguments=if($candidate -eq 'py'){'-3 '}else{''}
    break
   }
  }catch{
   # Some Windows configurations expose a Store alias named python.exe;
   # retry with the verified py -3 launcher instead.
   continue
  }
 }
 if(-not $pythonExecutable){
  throw 'Python 3 executable could not be verified. Run python --version or py -3 --version.'
 }
 $uiStdout=Join-Path $script:tempDir 'ui.out.log'
 $uiStderr=Join-Path $script:tempDir 'ui.err.log'
 $args=@{
  FilePath=$pythonExecutable
  ArgumentList=($pythonArguments+'-m http.server '+$UiPort+' --bind 127.0.0.1')
  WorkingDirectory=$uiDir
  PassThru=$true
  WindowStyle='Hidden'
  RedirectStandardOutput=$uiStdout
  RedirectStandardError=$uiStderr
 }
 $script:ui=Start-Process @args
 $ready=$false
 for($n=0;$n -lt 45;$n++){
  if($script:ui.HasExited){break}
  try{
   $page=Invoke-WebRequest ($script:front+'/') -UseBasicParsing -TimeoutSec 2
   if($page.StatusCode -eq 200 -and $page.Content.Contains('id="login-form"')){$ready=$true;break}
  }catch{}
  Start-Sleep -Milliseconds 250
 }
 if(-not $ready){
  $detail='Local HTTP server did not respond to '+$script:front
  if($script:ui.HasExited){$detail+=' (process exit code '+$script:ui.ExitCode+')'}
  if(Test-Path $uiStderr){
   $tail=(Get-Content $uiStderr -Tail 8 -ErrorAction SilentlyContinue | Out-String).Trim()
   if($tail){$detail+=[Environment]::NewLine+'Python stderr: '+$tail}
  }
  throw $detail
 }

 Write-Host ''
 $portalUrl=$script:front+'/user-portal/'
 Write-Host 'TEMPORARY QR HANDOVER PORTAL READY' -ForegroundColor Green
 Write-Host ('PORTAL:        '+$portalUrl)
 Write-Host ('API:           '+$script:base)
 Write-Host ('LOST ACCOUNT:  '+$lostEmail)
 Write-Host ('FOUND ACCOUNT: '+$foundEmail)
 Write-Host ('DEMO PASSWORD: '+$password)
 Write-Host 'Use separate browser tabs for the TWO demo accounts.' -ForegroundColor Cyan
 Write-Host 'PASSWORD IS DISPOSABLE. Do not include it or tokens in screenshots.' -ForegroundColor Yellow
 Write-Host 'CLAIM ALREADY APPROVED for this demo, no real property involved.' -ForegroundColor Green
 Write-Host 'No real PostgreSQL or permanent SQLite data was used.' -ForegroundColor Green
 $script:demoReady=$true
 Start-Process $portalUrl
 [void](Read-Host 'When finished, press ENTER here to stop demo and delete its temporary SQLite data')
}
catch{
 Write-Host ('DEMO ERROR: '+$_.Exception.Message) -ForegroundColor Red
 Write-Host ('Diagnostic folder: '+$script:tempDir) -ForegroundColor Yellow
 throw
}
finally{
 if($null -ne $script:ui){
  try{
   if(-not $script:ui.HasExited){
    Stop-Process -Id $script:ui.Id -Force -ErrorAction SilentlyContinue
    $null=$script:ui.WaitForExit(2500)
   }
  }catch{}
  $script:ui.Dispose()
 }
 Stop-Api
 foreach($key in $names){[Environment]::SetEnvironmentVariable($key,$old[$key],'Process')}
 # Cleanup is restricted to this script's exact temporary demo folder.
 # Retain logs on failure; never traverse user data directories.
 $demoParent=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([char]92)
 $actualParent=[IO.Path]::GetFullPath((Split-Path $script:tempDir -Parent)).TrimEnd([char]92)
 $demoLeaf=Split-Path $script:tempDir -Leaf
 if($script:demoReady -and
    $script:tempDir -is [string] -and
    $demoLeaf -match '^KE-HandoverDemo-[0-9a-f]{32} -and
    [string]::Equals($actualParent,$demoParent,[StringComparison]::OrdinalIgnoreCase) -and
    (Test-Path -LiteralPath $script:tempDir)){
  Remove-Item -LiteralPath $script:tempDir -Recurse -Force -ErrorAction SilentlyContinue
 }
}
 -and
    [string]::Equals($actualParent,$demoParent,[StringComparison]::OrdinalIgnoreCase) -and
    (Test-Path -LiteralPath $script:tempDir)){
  Remove-Item -LiteralPath $script:tempDir -Recurse -Force -ErrorAction SilentlyContinue
 }
}
