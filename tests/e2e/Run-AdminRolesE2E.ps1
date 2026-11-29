# Admin role integration test; isolated SQLite, no real database modification.
param([string]$RepoRoot = (Join-Path $env:USERPROFILE 'Desktop\kayip-esya-eslestirme'))
$ErrorActionPreference = 'Stop'
$script:temp = Join-Path ([IO.Path]::GetTempPath()) ('KayipEsya-Admin-' + [Guid]::NewGuid().ToString('N'))
$script:child = $null
$script:count = 0
$script:passed = $false
$vars = @('ConnectionStrings__Default','StudentApplications__EnableDraftRegistration','Database__Provider','ASPNETCORE_ENVIRONMENT',
 'DOTNET_ENVIRONMENT','Jwt__Secret','Redis__Enabled','RabbitMq__Enabled',
 'Elasticsearch__Enabled','Observability__Enabled','LocalAi__Enabled',
 'PhotoStorage__Root','Admin__UserIds','Cors__AllowedOrigins__0')
$saved = @{}
foreach ($key in $vars) { $saved[$key] = [Environment]::GetEnvironmentVariable($key,'Process') }

function Assert-Check([string]$Label,[bool]$Ok) {
    if (-not $Ok) { throw ('FAILED: ' + $Label) }
    $script:count++
    Write-Host ('[OK] ' + $Label) -ForegroundColor Green
}
. (Join-Path $PSScriptRoot 'RegistrationEvidenceFixture.ps1')
function Send-Http([string]$Method,[string]$Path,[object]$Json=$null,[string]$Token='') {
    if ($Method -eq 'POST' -and $Path -ceq '/api/v1/auth/register') {
        $Json = Add-TestRegistrationEvidence $script:url $Json
    }
    $headers = @{}
    if ($Token) { $headers['Authorization'] = 'Bearer ' + $Token }
    $request = @{ Uri=($script:url+$Path); Method=$Method; Headers=$headers;
                  UseBasicParsing=$true; TimeoutSec=15; ErrorAction='Stop' }
    if ($null -ne $Json) {
        $body = ConvertTo-Json -InputObject $Json -Compress -Depth 6
        $request.ContentType = 'application/json; charset=utf-8'
        $request.Body = [Text.UTF8Encoding]::new($false).GetBytes($body)
    }
    try {
        $response = Invoke-WebRequest @request
        $data = $null
        if ($response.Content) { $data = ConvertFrom-Json -InputObject $response.Content }
        return [pscustomobject]@{ Status=[int]$response.StatusCode; Data=$data }
    }
    catch {
        if ($null -eq $_.Exception.Response) { throw }
        return [pscustomobject]@{ Status=[int]$_.Exception.Response.StatusCode; Data=$null }
    }
}
function Verify-Status([string]$Label,[object]$Response,[int]$Expected) {
    Assert-Check ($Label + ' HTTP ' + $Expected) ($Response.Status -eq $Expected)
}
function Stop-TestApi {
    if ($null -eq $script:child) { return }
    try {
        if (-not $script:child.HasExited) {
            Stop-Process -Id $script:child.Id -Force -ErrorAction SilentlyContinue
            $null = $script:child.WaitForExit(5000)
        }
        $script:child.Dispose()
    } finally { $script:child = $null }
}
function Start-TestApi {
    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
    $listener.Start()
    $port = $listener.LocalEndpoint.Port
    $listener.Stop()
    $script:url = 'http://127.0.0.1:' + $port
    $args = @{
        FilePath=(Get-Command dotnet).Source
        ArgumentList=('"' + $script:dll + '" --urls ' + $script:url)
        WorkingDirectory=$script:project
        PassThru=$true
        WindowStyle='Hidden'
        RedirectStandardOutput=(Join-Path $script:temp 'api.stdout.log')
        RedirectStandardError=(Join-Path $script:temp 'api.stderr.log')
    }
    $script:child = Start-Process @args
    for ($i=0; $i -lt 60; $i++) {
        if ($script:child.HasExited) { break }
        try {
            $health = Invoke-RestMethod ($script:url + '/health') -TimeoutSec 2
            if ($health.status -eq 'ok') { return }
        } catch {}
        Start-Sleep -Milliseconds 350
    }
    throw ('API failed to start; logs in ' + $script:temp)
}
function New-TestAccount([string]$Email,[string]$Name) {
    $secret='Temporary123456!'
    Verify-Status ('Register '+$Name) (Send-Http 'POST' '/api/v1/auth/register' @{
        email=$Email; displayName=$Name; password=$secret }) 202
    $result = Send-Http 'POST' '/api/v1/auth/token' @{ email=$Email; password=$secret }
    Verify-Status ('Login '+$Name) $result 200
    return [string]$result.Data.accessToken
}
try {
    Write-Host '1. Building test solution' -ForegroundColor Cyan
    $RepoRoot=[IO.Path]::GetFullPath($RepoRoot)
    $script:project=Join-Path $RepoRoot 'src\KayipEsya.Api'
    $script:dll=Join-Path $script:project 'bin\Debug\net10.0\KayipEsya.Api.dll'
    & dotnet build (Join-Path $RepoRoot 'KayipEsya.slnx') --configuration Debug --nologo -v:q
    if ($LASTEXITCODE -ne 0) { throw 'Build failed; database was not modified.' }
    New-Item -ItemType Directory -Path $script:temp -Force | Out-Null

    $env:ConnectionStrings__Default = 'Data Source=' + (Join-Path $script:temp 'roles.db')
    $env:Database__Provider = 'Sqlite'
    $env:ASPNETCORE_ENVIRONMENT='Development'
    $env:DOTNET_ENVIRONMENT='Development'
    $env:StudentApplications__EnableDraftRegistration = 'true'
    $env:Redis__Enabled='false'
    $env:RabbitMq__Enabled='false'
    $env:Elasticsearch__Enabled='false'
    $env:Observability__Enabled='false'
    $env:LocalAi__Enabled='false'
    $env:PhotoStorage__Root=Join-Path $script:temp 'photos'
    $env:Admin__UserIds=''
    $env:Cors__AllowedOrigins__0='http://localhost:5173'
    $bytes=New-Object byte[] 48
    $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    $env:Jwt__Secret=[Convert]::ToBase64String($bytes)

    Write-Host '2. Create accounts without admin allowlist' -ForegroundColor Cyan
    Start-TestApi
    $tag=[Guid]::NewGuid().ToString('N')
    $root=New-TestAccount ('root-'+$tag+'@example.com') 'Root'
    $member=New-TestAccount ('member-'+$tag+'@example.com') 'Member'
    $reviewer=New-TestAccount ('reviewer-'+$tag+'@example.com') 'Reviewer'
    $rootMe=Send-Http 'GET' '/api/v1/auth/me' $null $root
    $memberMe=Send-Http 'GET' '/api/v1/auth/me' $null $member
    Verify-Status 'Read root identity' $rootMe 200
    Verify-Status 'Read member identity' $memberMe 200
    $rootId=[string]$rootMe.Data.id
    $memberId=[string]$memberMe.Data.id
    $reviewerMe=Send-Http 'GET' '/api/v1/auth/me' $null $reviewer
    Verify-Status 'Read independent reviewer identity' $reviewerMe 200
    $reviewerId=[string]$reviewerMe.Data.id
    Verify-Status 'Ordinary root cannot read dashboard' (Send-Http 'GET' '/api/v1/admin/summary' $null $root) 403
    $allowedPreflight=Invoke-WebRequest -Uri ($script:url+'/api/v1/admin/me') -Method Options -UseBasicParsing -Headers @{
        Origin='http://localhost:5173'
        'Access-Control-Request-Method'='GET'
    } -ErrorAction Stop
    Assert-Check 'Explicit frontend origin receives CORS access' (
        $allowedPreflight.Headers['Access-Control-Allow-Origin'] -eq 'http://localhost:5173')
    $blockedPreflight=Invoke-WebRequest -Uri ($script:url+'/api/v1/admin/me') -Method Options -UseBasicParsing -Headers @{
        Origin='https://untrusted.example'
        'Access-Control-Request-Method'='GET'
    } -ErrorAction Stop
    Assert-Check 'Unconfigured browser origin is not granted CORS' (
        [string]::IsNullOrEmpty($blockedPreflight.Headers['Access-Control-Allow-Origin']))

    Verify-Status 'Ordinary user cannot inspect admin capabilities' (Send-Http 'GET' '/api/v1/admin/me' $null $root) 403

    Write-Host '3. Restart isolated API with explicit root ID' -ForegroundColor Cyan
    Stop-TestApi
    $env:Admin__UserIds=$rootId
    Start-TestApi
    Verify-Status 'Explicit bootstrap root reads dashboard' (Send-Http 'GET' '/api/v1/admin/summary' $null $root) 200
    $rootCapabilities=Send-Http 'GET' '/api/v1/admin/me' $null $root
    Verify-Status 'Bootstrap root can read admin capabilities' $rootCapabilities 200
    Assert-Check 'Bootstrap account stays ordinary DB user with root permissions' (
        $rootCapabilities.Data.role -eq 'User' -and
        $rootCapabilities.Data.bootstrapAdministrator -eq $true -and
        $rootCapabilities.Data.capabilities.canManageRoles -eq $true -and
        $rootCapabilities.Data.capabilities.canRestoreReports -eq $true)
    Verify-Status 'Member denied dashboard' (Send-Http 'GET' '/api/v1/admin/summary' $null $member) 403
    Verify-Status 'Member cannot self-promote' (Send-Http 'PUT' ('/api/v1/admin/users/'+$memberId+'/role') @{role='Administrator'} $member) 403

    Write-Host '4. Test persisted role assignments' -ForegroundColor Cyan
    $staff=Send-Http 'PUT' ('/api/v1/admin/users/'+$memberId+'/role') @{role='Staff'} $root
    Verify-Status 'Root grants Staff' $staff 200
    Assert-Check 'Role persisted as Staff' ($staff.Data.role -eq 'Staff')
    Verify-Status 'Staff sees summary without renewing JWT' (Send-Http 'GET' '/api/v1/admin/summary' $null $member) 200
    $staffCapabilities=Send-Http 'GET' '/api/v1/admin/me' $null $member
    Verify-Status 'Staff panel capability profile' $staffCapabilities 200
    Assert-Check 'Staff UI permissions prohibit moderation and role changes' (
        $staffCapabilities.Data.role -eq 'Staff' -and
        $staffCapabilities.Data.capabilities.canViewDashboard -eq $true -and
        $staffCapabilities.Data.capabilities.canReviewModeration -eq $false -and
        $staffCapabilities.Data.capabilities.canManageRoles -eq $false)
    Verify-Status 'Staff cannot list users' (Send-Http 'GET' '/api/v1/admin/users' $null $member) 403
    Verify-Status 'Staff cannot view audits' (Send-Http 'GET' '/api/v1/admin/audit' $null $member) 403
    Verify-Status 'Staff cannot view moderation queue' (Send-Http 'GET' '/api/v1/admin/moderation' $null $member) 403
    Verify-Status 'Anonymous cannot access moderation queue' (Send-Http 'GET' '/api/v1/admin/moderation') 401
    Verify-Status 'Anonymous cannot flag reports' (Send-Http 'POST' '/api/v1/moderation/flags' @{targetType='Report';targetId=[Guid]::NewGuid();reason='Other';note='Unauthorized fixture'}) 401

    Verify-Status 'Root grants Moderator' (Send-Http 'PUT' ('/api/v1/admin/users/'+$memberId+'/role') @{role='Moderator'} $root) 200
    Verify-Status 'Moderator may list users' (Send-Http 'GET' '/api/v1/admin/users' $null $member) 200
    $modCapabilities=Send-Http 'GET' '/api/v1/admin/me' $null $member
    Verify-Status 'Moderator panel capability profile' $modCapabilities 200
    Assert-Check 'Moderator UI may review but not restore items' (
        $modCapabilities.Data.role -eq 'Moderator' -and
        $modCapabilities.Data.capabilities.canReviewModeration -eq $true -and
        $modCapabilities.Data.capabilities.canRestoreReports -eq $false)
    Verify-Status 'Moderator cannot view audits' (Send-Http 'GET' '/api/v1/admin/audit' $null $member) 403

    Write-Host '5. Test safe moderation workflow (three independent accounts)' -ForegroundColor Cyan
    Verify-Status 'Root grants independent Moderator' (Send-Http 'PUT' ('/api/v1/admin/users/'+$reviewerId+'/role') @{role='Moderator'} $root) 200
    $when=[DateTimeOffset]::UtcNow.AddMinutes(-15).ToString('o')
    $lost=Send-Http 'POST' '/api/v1/reports/' @{
        reportType='Lost'; category='Kulaklik'; title='Test lost headphones'
        description='Synthetic moderation test'; color='Siyah'; brand='Sony'
        locationText='Test library'; occurredAt=$when
    } $root
    Verify-Status 'Create root test report' $lost 201
    $found=Send-Http 'POST' '/api/v1/reports/' @{
        reportType='Found'; category='Kulaklik'; title='Test found headphones'
        description='Synthetic found item'; color='Siyah'; brand='Sony'
        locationText='Test library'; occurredAt=$when
    } $member
    Verify-Status 'Create member test report' $found 201
    $rootReportId=[string]$lost.Data.id
    $memberReportId=[string]$found.Data.id
    Verify-Status 'Cannot flag own item' (Send-Http 'POST' '/api/v1/moderation/flags' @{
        targetType='Report'; targetId=$rootReportId; reason='SuspectedFraud'
        note='Testing self-report denial'
    } $root) 404
    Verify-Status 'Invalid reason rejected' (Send-Http 'POST' '/api/v1/moderation/flags' @{
        targetType='Report'; targetId=$rootReportId; reason=999
        note='Testing validation failure'
    } $member) 400

    $flag=Send-Http 'POST' '/api/v1/moderation/flags' @{
        targetType='Report'; targetId=$rootReportId; reason='InappropriateContent'
        note='Synthetic content for moderator review'
    } $member
    Verify-Status 'Member flags another account item' $flag 201
    $caseId=[string]$flag.Data.id
    Verify-Status 'Duplicate flags rejected' (Send-Http 'POST' '/api/v1/moderation/flags' @{
        targetType='Report'; targetId=$rootReportId; reason='InappropriateContent'
        note='Another synthetic report for same item'
    } $member) 409
    $mine=Send-Http 'GET' '/api/v1/moderation/mine' $null $member
    Verify-Status 'Reporter views own case statuses' $mine 200
    Assert-Check 'Case is visible only to its reporter' (@($mine.Data | Where-Object {$_.id -eq $caseId}).Count -eq 1)
    Verify-Status 'Moderator may view moderation queue' (Send-Http 'GET' '/api/v1/admin/moderation' $null $member) 200
    # Member has Moderator role here. The flag cannot be reviewed by its reporter.
    Verify-Status 'Flag reporter cannot review own case' (Send-Http 'PUT' ('/api/v1/admin/moderation/'+$caseId+'/decision') @{
        status='Dismissed'; note='Attempted conflict of interest'
    } $member) 403
    Verify-Status 'Item owner cannot review the complaint either' (Send-Http 'PUT' ('/api/v1/admin/moderation/'+$caseId+'/decision') @{
        status='Dismissed'; note='Item owner must not review own item'
    } $root) 403
    $pending=Send-Http 'GET' '/api/v1/admin/moderation?status=Pending' $null $reviewer
    Verify-Status 'Independent moderator sees pending queue' $pending 200
    Assert-Check 'Pending queue contains submitted case' (@($pending.Data | Where-Object {$_.id -eq $caseId}).Count -eq 1)
    $detail=Send-Http 'GET' ('/api/v1/admin/moderation/'+$caseId) $null $reviewer
    Verify-Status 'Independent moderator reads case details' $detail 200
    $review=Send-Http 'PUT' ('/api/v1/admin/moderation/'+$caseId+'/decision') @{
        status='Escalated'; note='Requires an independent institutional check'
    } $reviewer
    Verify-Status 'Independent moderator escalates case' $review 200
    Verify-Status 'Repeated decision cannot overwrite existing result' (Send-Http 'PUT' ('/api/v1/admin/moderation/'+$caseId+'/decision') @{
        status='Dismissed'; note='Should be blocked after escalation'
    } $reviewer) 409
    $original=Send-Http 'GET' ('/api/v1/reports/'+$rootReportId) $null $root
    Verify-Status 'Item still exists after escalation' $original 200
    Assert-Check 'Moderation does not alter ownership or report status' ($original.Data.status -eq 'Active')

    Write-Host '6. Test audited hide and safe restoration' -ForegroundColor Cyan
    $visibilityEndpoint='/api/v1/admin/reports/'+$rootReportId+'/visibility'
    Verify-Status 'Explicit visibility value is required' (Send-Http 'PUT' $visibilityEndpoint @{
        reason='Missing required hide or restore intent'
    } $reviewer) 400
    Verify-Status 'Cannot hide report without escalated case' (Send-Http 'PUT' $visibilityEndpoint @{
        hidden=$true; reason='Missing independent case reference'
    } $reviewer) 400
    Verify-Status 'Reporter cannot hide flagged report' (Send-Http 'PUT' $visibilityEndpoint @{
        hidden=$true; moderationCaseId=$caseId; reason='Reporter cannot execute moderation action'
    } $member) 403
    Verify-Status 'Owner cannot hide their own report as administrator' (Send-Http 'PUT' $visibilityEndpoint @{
        hidden=$true; moderationCaseId=$caseId; reason='Item owner must be denied'
    } $root) 403
    $hide=Send-Http 'PUT' $visibilityEndpoint @{
        hidden=$true; moderationCaseId=$caseId; reason='Independent review confirmed temporary hiding'
    } $reviewer
    Verify-Status 'Independent moderator hides escalated report' $hide 200
    Assert-Check 'Hidden flag is stored' ($hide.Data.isHidden -eq $true)
    $hiddenAdminList=Send-Http 'GET' '/api/v1/admin/reports?isHidden=true' $null $reviewer
    Verify-Status 'Moderator filters hidden reports' $hiddenAdminList 200
    Assert-Check 'Hidden filter includes moderated item' (
        @($hiddenAdminList.Data | Where-Object { $_.id -eq $rootReportId }).Count -eq 1)
    $activeAdminList=Send-Http 'GET' '/api/v1/admin/reports?isHidden=false' $null $reviewer
    Verify-Status 'Moderator filters visible reports' $activeAdminList 200
    Assert-Check 'Visible filter excludes hidden item' (
        @($activeAdminList.Data | Where-Object { $_.id -eq $rootReportId }).Count -eq 0)
    Verify-Status 'Repeated hide action rejected' (Send-Http 'PUT' $visibilityEndpoint @{
        hidden=$true; moderationCaseId=$caseId; reason='Repeated visibility transition is invalid'
    } $reviewer) 409

    $private=Send-Http 'GET' ('/api/v1/reports/'+$rootReportId) $null $root
    Verify-Status 'Owner can still see original hidden report' $private 200
    Assert-Check 'Report lifecycle remains Active while hidden' (
        $private.Data.status -eq 'Active' -and $private.Data.isHidden -eq $true)

    $hiddenSearch=Send-Http 'GET' '/api/v1/search/reports?q=Test%20lost' $null $member
    Verify-Status 'Searching while report hidden is allowed' $hiddenSearch 200
    Assert-Check 'Hidden report never appears in search' (
        @($hiddenSearch.Data | Where-Object { $_.id -eq $rootReportId }).Count -eq 0)

    $hiddenFiltered=Send-Http 'GET' '/api/v1/search/reports?reportType=Lost&category=Kulaklik' $null $member
    Verify-Status 'Filtered search allowed while report hidden' $hiddenFiltered 200
    Assert-Check 'Filtered search excludes hidden report' (
        @($hiddenFiltered.Data | Where-Object { $_.id -eq $rootReportId }).Count -eq 0)

    $hiddenPaged=Send-Http 'GET' '/api/v1/search/reports?q=Test%20lost&page=1&limit=1' $null $member
    Verify-Status 'Paged search allowed while report hidden' $hiddenPaged 200
    Assert-Check 'Paged search excludes hidden report' (
        @($hiddenPaged.Data.items | Where-Object { $_.id -eq $rootReportId }).Count -eq 0)

    $hiddenMatches=Send-Http 'GET' ('/api/v1/reports/'+$memberReportId+'/matches') $null $member
    Verify-Status 'Matching still works while source item active' $hiddenMatches 200
    Assert-Check 'Hidden candidate absent from matches' (
        @($hiddenMatches.Data | Where-Object { $_.candidate.id -eq $rootReportId }).Count -eq 0)
    $hiddenHybrid=Send-Http 'GET' ('/api/v1/reports/'+$memberReportId+'/hybrid-matches') $null $member
    Verify-Status 'Hybrid matching still responds while candidate hidden' $hiddenHybrid 200
    Assert-Check 'Hidden candidate absent from hybrid matches' (
        @($hiddenHybrid.Data | Where-Object { $_.candidate.id -eq $rootReportId }).Count -eq 0)
    Verify-Status 'A new user cannot flag a hidden report' (Send-Http 'POST' '/api/v1/moderation/flags' @{
        targetType='Report'; targetId=$rootReportId; reason='Other'
        note='Hidden report must not accept fresh flags'
    } $reviewer) 404

    Verify-Status 'Cannot claim hidden report' (Send-Http 'POST' '/api/v1/claims/' @{
        lostReportId=$rootReportId; foundReportId=$memberReportId
    } $root) 400

    Verify-Status 'Staff-level moderator cannot restore hidden report' (Send-Http 'PUT' $visibilityEndpoint @{
        hidden=$false; reason='Restoration should require Administrator role'
    } $reviewer) 403
    Verify-Status 'Root promotes independent reviewer to Administrator' (Send-Http 'PUT' ('/api/v1/admin/users/'+$reviewerId+'/role') @{
        role='Administrator'
    } $root) 200
    $unhide=Send-Http 'PUT' $visibilityEndpoint @{
        hidden=$false; reason='Appeal verified and restriction may be reversed'
    } $reviewer
    Verify-Status 'Administrator restores report with reason' $unhide 200
    Assert-Check 'Visibility restored' ($unhide.Data.isHidden -eq $false)
    $visibleAdminList=Send-Http 'GET' '/api/v1/admin/reports?isHidden=false' $null $reviewer
    Verify-Status 'Visible admin list updates after restoration' $visibleAdminList 200
    Assert-Check 'Restored item is listed as visible' (
        @($visibleAdminList.Data | Where-Object { $_.id -eq $rootReportId }).Count -eq 1)
    $visible=Send-Http 'GET' ('/api/v1/reports/'+$rootReportId) $null $root
    Verify-Status 'Owner can still access restored report' $visible 200
    Assert-Check 'Original report status preserved after restoration' (
        $visible.Data.status -eq 'Active' -and $visible.Data.isHidden -eq $false)
    $visibleSearch=Send-Http 'GET' '/api/v1/search/reports?q=Test%20lost' $null $member
    Verify-Status 'Search works after restoration' $visibleSearch 200
    Assert-Check 'Restored report returns to search' (
        @($visibleSearch.Data | Where-Object { $_.id -eq $rootReportId }).Count -eq 1)
    $filtered=Send-Http 'GET' '/api/v1/search/reports?reportType=Lost&category=Kulaklik&brand=sony&color=Siyah&location=library' $null $member
    Verify-Status 'Filter-only search accepts combined filters' $filtered 200
    Assert-Check 'Combined filters return restored matching report' (
        @($filtered.Data | Where-Object { $_.id -eq $rootReportId }).Count -eq 1)
    $turkishCategory=Send-Http 'GET' '/api/v1/search/reports?reportType=Lost&category=Kulakl%C4%B1k&color=S%C4%B0YAH' $null $member
    Verify-Status 'Turkish spelling and uppercase dotted I filters accepted' $turkishCategory 200
    Assert-Check 'Turkish spelling matches ASCII category and color' (
        @($turkishCategory.Data | Where-Object { $_.id -eq $rootReportId }).Count -eq 1)
    $wrongBrand=Send-Http 'GET' '/api/v1/search/reports?q=Test%20lost&brand=JBL' $null $member
    Verify-Status 'Text and brand filter combined' $wrongBrand 200
    Assert-Check 'Wrong brand excludes matching title' (
        @($wrongBrand.Data | Where-Object { $_.id -eq $rootReportId }).Count -eq 0)
    $ownFiltered=Send-Http 'GET' '/api/v1/search/reports?reportType=Found' $null $member
    Verify-Status 'Type-only search is allowed' $ownFiltered 200
    Assert-Check 'Filter-only search excludes own report' (
        @($ownFiltered.Data | Where-Object { $_.id -eq $memberReportId }).Count -eq 0)
    Verify-Status 'Unknown report type rejected' (Send-Http 'GET' '/api/v1/search/reports?reportType=999' $null $member) 400
    Verify-Status 'Empty search without filters rejected' (Send-Http 'GET' '/api/v1/search/reports?q=' $null $member) 400
    Verify-Status 'Anonymous filter-only search denied' (Send-Http 'GET' '/api/v1/search/reports?reportType=Lost') 401

    $campusDay=([DateTimeOffset]::Parse($when)).ToOffset([TimeSpan]::FromHours(3))
    $day=$campusDay.ToString('yyyy-MM-dd',[Globalization.CultureInfo]::InvariantCulture)
    $otherDay=$campusDay.AddDays(-1).ToString('yyyy-MM-dd',[Globalization.CultureInfo]::InvariantCulture)
    $dated=Send-Http 'GET' "/api/v1/search/reports?dateFrom=$day&dateTo=$day&reportType=Lost&page=1&limit=1" $null $member
    Verify-Status 'Campus date range and pagination accepted' $dated 200
    Assert-Check 'Inclusive campus date returns correct event' (
        @($dated.Data.items | Where-Object { $_.id -eq $rootReportId }).Count -eq 1 -and
        $dated.Data.page -eq 1 -and $dated.Data.pageSize -eq 1 -and $dated.Data.hasNext -eq $false)
    $outside=Send-Http 'GET' "/api/v1/search/reports?dateTo=$otherDay&page=1" $null $member
    Verify-Status 'Upper date boundary accepted' $outside 200
    Assert-Check 'Previous date excludes current campus event' (
        @($outside.Data.items | Where-Object { $_.id -eq $rootReportId }).Count -eq 0)
    $pageOne=Send-Http 'GET' '/api/v1/search/reports?q=headphones&page=1&limit=1' $null $reviewer
    $pageTwo=Send-Http 'GET' '/api/v1/search/reports?q=headphones&page=2&limit=1' $null $reviewer
    Verify-Status 'First page accepted' $pageOne 200
    Verify-Status 'Second page accepted' $pageTwo 200
    Assert-Check 'Paging returns distinct reports and correct next state' (
        @($pageOne.Data.items).Count -eq 1 -and @($pageTwo.Data.items).Count -eq 1 -and
        $pageOne.Data.items[0].id -ne $pageTwo.Data.items[0].id -and
        $pageOne.Data.hasNext -eq $true -and $pageTwo.Data.hasNext -eq $false -and
        $pageTwo.Data.page -eq 2)
    $ownPage=Send-Http 'GET' '/api/v1/search/reports?q=headphones&page=1&limit=10' $null $member
    Verify-Status 'Paged search by report owner accepted' $ownPage 200
    Assert-Check 'Paged search excludes own reports' (
        @($ownPage.Data.items | Where-Object { $_.id -eq $memberReportId }).Count -eq 0)
    Verify-Status 'Invalid calendar date rejected' (Send-Http 'GET' '/api/v1/search/reports?dateFrom=2026-02-30&page=1' $null $member) 400
    Verify-Status 'Reversed date range rejected' (Send-Http 'GET' "/api/v1/search/reports?dateFrom=$day&dateTo=$otherDay&page=1" $null $member) 400
    Verify-Status 'Page zero rejected' (Send-Http 'GET' '/api/v1/search/reports?q=headphones&page=0' $null $member) 400
    Verify-Status 'Page above bound rejected' (Send-Http 'GET' '/api/v1/search/reports?q=headphones&page=1001' $null $member) 400
    Verify-Status 'Anonymous paged search denied' (Send-Http 'GET' '/api/v1/search/reports?q=headphones&page=1') 401

    $restoredMatch=Send-Http 'GET' ('/api/v1/reports/'+$memberReportId+'/matches') $null $member
    Verify-Status 'Matching works after report restore' $restoredMatch 200
    Assert-Check 'Restored report becomes a candidate again' (
        @($restoredMatch.Data | Where-Object { $_.candidate.id -eq $rootReportId }).Count -eq 1)
    $vAudit=Send-Http 'GET' '/api/v1/admin/visibility-audit' $null $reviewer
    Verify-Status 'Administrator reads visibility audit' $vAudit 200
    Assert-Check 'Both visibility transitions are audited' (
        @($vAudit.Data | Where-Object { $_.reportId -eq $rootReportId }).Count -eq 2)

    $claim=Send-Http 'POST' '/api/v1/claims/' @{
        lostReportId=$rootReportId; foundReportId=$memberReportId
    } $root
    Verify-Status 'Create synthetic ownership claim' $claim 201
    $claimId=[string]$claim.Data.id
    Verify-Status 'Anonymous denied admin claims' (Send-Http 'GET' '/api/v1/admin/claims') 401
    $claimList=Send-Http 'GET' '/api/v1/admin/claims?status=Pending&offset=0&limit=1' $null $root
    Verify-Status 'Bootstrap reads paged pending claims' $claimList 200
    $listed=@($claimList.Data | Where-Object { $_.id -eq $claimId })
    Assert-Check 'Claim preserves IDs and adds correct current report titles' (
        $listed.Count -eq 1 -and $listed[0].lostReportId -eq $rootReportId -and
        $listed[0].foundReportId -eq $memberReportId -and $listed[0].requesterId -eq $rootId -and
        $listed[0].status -eq 'Pending' -and
        $listed[0].lostReportTitle -ceq 'Test lost headphones' -and
        $listed[0].foundReportTitle -ceq 'Test found headphones')
    Assert-Check 'Claim projection exposes no additional report details' (
        @($listed[0].PSObject.Properties.Name | Where-Object {
            $_ -notin @('id','lostReportId','foundReportId','requesterId','status','createdAtUtc','reviewedAtUtc','deliveredAtUtc','lostReportTitle','foundReportTitle')
        }).Count -eq 0)
    $approvedList=Send-Http 'GET' '/api/v1/admin/claims?status=Approved' $null $root
    Verify-Status 'Approved claim filter remains valid' $approvedList 200
    Assert-Check 'Pending claim excluded from approved results' (@($approvedList.Data | Where-Object { $_.id -eq $claimId }).Count -eq 0)
    $claimFlag=Send-Http 'POST' '/api/v1/moderation/flags' @{
        targetType='OwnershipClaim'; targetId=$claimId; reason='SuspectedFraud'
        note='Request needs manual verification review'
    } $root
    Verify-Status 'Claim participant reports suspicious claim' $claimFlag 201
    $claimCaseId=[string]$claimFlag.Data.id
    Verify-Status 'Claim participant cannot review own claim' (Send-Http 'PUT' ('/api/v1/admin/moderation/'+$claimCaseId+'/decision') @{
        status='Dismissed'; note='Conflict check on claim reviewer'
    } $member) 403
    Verify-Status 'Independent moderator resolves claim flag' (Send-Http 'PUT' ('/api/v1/admin/moderation/'+$claimCaseId+'/decision') @{
        status='Dismissed'; note='No evidence provided in synthetic fixture'
    } $reviewer) 200
    $claimCheck=Send-Http 'GET' ('/api/v1/claims/'+$claimId) $null $root
    Verify-Status 'Original claim remains accessible' $claimCheck 200
    Assert-Check 'Moderation did not approve or deliver claim' ($claimCheck.Data.status -eq 'Pending')

    Verify-Status 'Root grants Staff for claim title check' (Send-Http 'PUT' ('/api/v1/admin/users/'+$memberId+'/role') @{role='Staff'} $root) 200
    $staffClaims=Send-Http 'GET' '/api/v1/admin/claims?status=Pending' $null $member
    Verify-Status 'Staff may read admin claim titles' $staffClaims 200
    Assert-Check 'Staff sees same claim titles' (@($staffClaims.Data | Where-Object {
        $_.id -eq $claimId -and $_.lostReportTitle -ceq 'Test lost headphones' -and $_.foundReportTitle -ceq 'Test found headphones'
    }).Count -eq 1)
    Verify-Status 'Root grants Administrator' (Send-Http 'PUT' ('/api/v1/admin/users/'+$memberId+'/role') @{role='Administrator'} $root) 200
    $audit=Send-Http 'GET' '/api/v1/admin/audit' $null $member
    Verify-Status 'Administrator reads audits' $audit 200
    $adminCapabilities=Send-Http 'GET' '/api/v1/admin/me' $null $member
    Verify-Status 'Delegated Administrator capability profile' $adminCapabilities 200
    Assert-Check 'Delegated admin may restore but cannot delegate roles' (
        $adminCapabilities.Data.role -eq 'Administrator' -and
        $adminCapabilities.Data.capabilities.canRestoreReports -eq $true -and
        $adminCapabilities.Data.capabilities.canManageRoles -eq $false)
    Assert-Check 'Three role changes recorded' (@($audit.Data).Count -ge 3)
    Verify-Status 'Stored Admin cannot grant roles without bootstrap' (Send-Http 'PUT' ('/api/v1/admin/users/'+$rootId+'/role') @{role='User'} $member) 403
    Verify-Status 'Invalid role rejected' (Send-Http 'PUT' ('/api/v1/admin/users/'+$memberId+'/role') @{role=999} $root) 400

    Verify-Status 'Root revokes role' (Send-Http 'PUT' ('/api/v1/admin/users/'+$memberId+'/role') @{role='User'} $root) 200
    Verify-Status 'Existing JWT loses access immediately' (Send-Http 'GET' '/api/v1/admin/summary' $null $member) 403
    Verify-Status 'Revoked account cannot read claim titles' (Send-Http 'GET' '/api/v1/admin/claims' $null $member) 403
    Verify-Status 'Revoked account also loses admin capability profile' (Send-Http 'GET' '/api/v1/admin/me' $null $member) 403
    Verify-Status 'Root still reads audits' (Send-Http 'GET' '/api/v1/admin/audit' $null $root) 200

    Write-Host ('SUCCESS: '+$script:count+' role, audit, moderation and visibility checks passed.') -ForegroundColor Green
    Write-Host 'Real PostgreSQL database and photos were not touched.' -ForegroundColor Green
    $script:passed=$true
}
catch {
    Write-Host ('ADMIN TEST FAILED: '+$_.Exception.Message) -ForegroundColor Red
    Write-Host ('Diagnostic logs: '+$script:temp) -ForegroundColor Yellow
    throw
}
finally {
    Stop-TestApi
    foreach($key in $vars) { [Environment]::SetEnvironmentVariable($key,$saved[$key],'Process') }
    if($script:passed) { Remove-Item -Path $script:temp -Recurse -Force -ErrorAction SilentlyContinue }
}
