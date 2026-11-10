# Standalone temporary admin demo: no PostgreSQL, real photos, Redis or RabbitMQ.
# Keep this PowerShell window open while using the browser panel.
param([string]$RepoRoot=(Join-Path $env:USERPROFILE 'Desktop\kayip-esya-eslestirme'),
      [int]$ApiPort=5080, [int]$UiPort=5173)

$ErrorActionPreference='Stop'
$script:api=$null
$script:ui=$null
$script:root=Join-Path ([IO.Path]::GetTempPath()) ('KE-AdminDemo-'+[Guid]::NewGuid().ToString('N'))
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
  RedirectStandardOutput=(Join-Path $script:root ('api-'+$Name+'.out.log'))
  RedirectStandardError=(Join-Path $script:root ('api-'+$Name+'.err.log'))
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
 throw ('Temporary API did not start. See '+$script:root)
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
 if(-not (Test-Path (Join-Path $uiDir 'index.html'))){throw 'Missing panel files. Pull latest GitHub feature branch.'}
 if($ApiPort -eq $UiPort){throw 'API and UI ports must differ.'}
 Require-FreePort $ApiPort
 Require-FreePort $UiPort
 Write-Host '1) Compiling temporary demo backend...' -ForegroundColor Cyan
 & dotnet build (Join-Path $RepoRoot 'KayipEsya.slnx') --configuration Debug --nologo -v:q
 if($LASTEXITCODE -ne 0){throw 'Build failed. No demo data created.'}
 New-Item -ItemType Directory -Path $script:root -Force | Out-Null
 $env:Database__Provider='Sqlite'
 $env:ConnectionStrings__Default='Data Source='+(Join-Path $script:root 'demo.db')
 $env:ASPNETCORE_ENVIRONMENT='Development'
 $env:DOTNET_ENVIRONMENT='Development'
 $env:Redis__Enabled='false'
 $env:RabbitMq__Enabled='false'
 $env:Elasticsearch__Enabled='false'
 $env:Observability__Enabled='false'
 $env:LocalAi__Enabled='false'
 $env:PhotoStorage__Root=Join-Path $script:root 'photos'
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

 Write-Host '2) Creating isolated SQLite accounts and demo records...' -ForegroundColor Cyan
 Start-Api 'setup'
 $salt=[Guid]::NewGuid().ToString('N')
 $email='demo-admin-'+$salt+'@example.com'
 $root=Account $email 'Demo Admin' $password
 $lostUser=Account ('demo-lost-'+$salt+'@example.com') 'Kaybeden Kullanici' $password
 $foundUser=Account ('demo-found-'+$salt+'@example.com') 'Bulan Kullanici' $password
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
 $flag=Api 'POST' '/api/v1/moderation/flags' @{
  targetType='Report';targetId=$lost.id;reason='IncorrectInformation'
  note='Ornek ilanin bilgilerinin gozden gecirilmesi gerekiyor.'
 } $foundUser.Token
 if(-not $claim.id -or -not $flag.id){throw 'Demo seeding failed.'}

 Write-Host '3) Enabling explicit demo administrator...' -ForegroundColor Cyan
 Stop-Api
 $env:Admin__UserIds=$root.Id
 Start-Api 'final'
 $who=Api 'GET' '/api/v1/admin/me' $null $root.Token
 if(-not $who.capabilities.canManageRoles){throw 'Admin permissions could not be verified.'}

 Write-Host '4) Serving real admin UI from localhost...' -ForegroundColor Cyan
 $python=(Get-Command python -ErrorAction Stop).Source
 $args=@{
  FilePath=$python
  ArgumentList=('-m http.server '+$UiPort+' --bind 127.0.0.1')
  WorkingDirectory=$uiDir
  PassThru=$true
  WindowStyle='Hidden'
  RedirectStandardOutput=(Join-Path $script:root 'ui.out.log')
  RedirectStandardError=(Join-Path $script:root 'ui.err.log')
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
 if(-not $ready){throw ('UI server not ready. See '+$script:root)}

 Write-Host ''
 Write-Host 'DEMO PANEL READY' -ForegroundColor Green
 Write-Host ('URL:      '+$script:front)
 Write-Host ('API:      '+$script:base)
 Write-Host ('E-mail:   '+$email)
 Write-Host ('Password: '+$password)
 Write-Host 'This is a disposable DEMO password. Do not include it in screenshots.' -ForegroundColor Yellow
 Write-Host 'No real PostgreSQL data was used.' -ForegroundColor Green
 Start-Process $script:front
 [void](Read-Host 'When finished, press ENTER here to stop both servers and delete temporary data')
}
catch{
 Write-Host ('DEMO ERROR: '+$_.Exception.Message) -ForegroundColor Red
 Write-Host ('Diagnostic folder: '+$script:root) -ForegroundColor Yellow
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
 if(Test-Path $script:root){Remove-Item $script:root -Recurse -Force -ErrorAction SilentlyContinue}
}
