# Real local Ollama integration test (Windows PowerShell 5.1).
# Uses a temporary SQLite database and a synthetic photo; real data is untouched.
param([string]$RepoRoot = (Join-Path $env:USERPROFILE 'Desktop\kayip-esya-eslestirme'),
      [string]$Model = 'gemma3:4b')

$ErrorActionPreference = 'Stop'
$script:process = $null
$script:ok = $false
$script:count = 0
$script:temp = Join-Path ([IO.Path]::GetTempPath()) ('KayipEsya-RealAI-' + [Guid]::NewGuid().ToString('N'))
$keys = @('StudentApplications__EnableDraftRegistration','Database__Provider','ConnectionStrings__Default','ASPNETCORE_ENVIRONMENT',
    'DOTNET_ENVIRONMENT','Jwt__Secret','Redis__Enabled','RabbitMq__Enabled',
    'Elasticsearch__Enabled','Observability__Enabled','LocalAi__Enabled',
    'LocalAi__BaseUrl','LocalAi__ChatModel','LocalAi__VisionModel','PhotoStorage__Root')
$old = @{}
foreach ($key in $keys) { $old[$key] = [Environment]::GetEnvironmentVariable($key, 'Process') }

function Check([string]$Name, [bool]$Condition) {
    if (-not $Condition) { throw ('FAILED: ' + $Name) }
    $script:count++
    Write-Host ('[OK] ' + $Name) -ForegroundColor Green
}

. (Join-Path $PSScriptRoot 'RegistrationEvidenceFixture.ps1')
function Api([string]$Method, [string]$Path, [object]$Data = $null, [string]$Token = '') {
    if ($Method -eq 'POST' -and $Path -ceq '/api/v1/auth/register') {
        $Data = Add-TestRegistrationEvidence $script:url $Data
    }
    $headers = @{}
    if ($Token) { $headers['Authorization'] = 'Bearer ' + $Token }
    $req = @{ Uri = $script:url + $Path; Method = $Method; Headers = $headers;
              TimeoutSec = 240; ErrorAction = 'Stop' }
    if ($null -ne $Data) {
        $req['ContentType'] = 'application/json; charset=utf-8'
        $json = ConvertTo-Json -InputObject $Data -Compress -Depth 8
        $req['Body'] = [Text.UTF8Encoding]::new($false).GetBytes($json)
    }
    return Invoke-RestMethod @req
}

function Make-Image([string]$FilePath) {
    Add-Type -AssemblyName System.Drawing
    $bmp = [Drawing.Bitmap]::new(400, 400)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $ink = [Drawing.Color]::FromArgb(30,30,35)
    $pen = [Drawing.Pen]::new($ink, 25)
    $brush = [Drawing.SolidBrush]::new($ink)
    try {
        $g.Clear([Drawing.Color]::White)
        $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
        # A simple original illustration of black headphones. No private image data.
        $g.DrawArc($pen, 95, 65, 210, 260, 180, 180)
        $g.FillEllipse($brush, 74, 193, 65, 128)
        $g.FillEllipse($brush, 261, 193, 65, 128)
        $bmp.Save($FilePath, [Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $pen.Dispose(); $brush.Dispose(); $g.Dispose(); $bmp.Dispose()
    }
}

function Upload([string]$Path, [string]$Token, [string]$FilePath) {
    $boundary = '----Smoke' + [Guid]::NewGuid().ToString('N')
    $crlf = [string][char]13 + [string][char]10
    $headText = '--' + $boundary + $crlf +
        'Content-Disposition: form-data; name="file"; filename="headphones.png"' + $crlf +
        'Content-Type: image/png' + $crlf + $crlf
    $tailText = $crlf + '--' + $boundary + '--' + $crlf
    $head = [Text.Encoding]::ASCII.GetBytes($headText)
    $img = [IO.File]::ReadAllBytes($FilePath)
    $tail = [Text.Encoding]::ASCII.GetBytes($tailText)
    $body = New-Object byte[] ($head.Length + $img.Length + $tail.Length)
    [Array]::Copy($head, 0, $body, 0, $head.Length)
    [Array]::Copy($img, 0, $body, $head.Length, $img.Length)
    [Array]::Copy($tail, 0, $body, $head.Length + $img.Length, $tail.Length)
    $params = @{
        Uri = $script:url + $Path; Method = 'POST'; UseBasicParsing = $true
        Headers = @{ Authorization = 'Bearer ' + $Token }
        ContentType = 'multipart/form-data; boundary=' + $boundary
        Body = $body; TimeoutSec = 45; ErrorAction = 'Stop'
    }
    return Invoke-WebRequest @params
}

try {
    Write-Host '1. Ollama readiness' -ForegroundColor Cyan
    $tags = Invoke-RestMethod 'http://127.0.0.1:11434/api/tags' -TimeoutSec 10
    Check ('Model available: ' + $Model) (@($tags.models | Where-Object { $_.name -eq $Model }).Count -gt 0)

    $RepoRoot = [IO.Path]::GetFullPath($RepoRoot)
    $project = Join-Path $RepoRoot 'src\KayipEsya.Api'
    $dll = Join-Path $project 'bin\Debug\net10.0\KayipEsya.Api.dll'
    if (-not (Test-Path $dll)) {
        throw 'Compiled API missing. First run: dotnet build KayipEsya.slnx'
    }
    New-Item -ItemType Directory -Path $script:temp -Force | Out-Null
    $stdout = Join-Path $script:temp 'api.stdout.log'
    $stderr = Join-Path $script:temp 'api.stderr.log'
    $socket = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $socket.Start()
    $port = $socket.LocalEndpoint.Port
    $socket.Stop()
    $script:url = 'http://127.0.0.1:' + $port

    # Settings inherited by the separate disposable API process only.
    $env:Database__Provider = 'Sqlite'
    $env:ConnectionStrings__Default = 'Data Source=' + (Join-Path $script:temp 'test.db')
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $env:DOTNET_ENVIRONMENT = 'Development'
    $env:StudentApplications__EnableDraftRegistration = 'true'
    $env:Redis__Enabled = 'false'
    $env:RabbitMq__Enabled = 'false'
    $env:Elasticsearch__Enabled = 'false'
    $env:Observability__Enabled = 'false'
    $env:LocalAi__Enabled = 'true'
    $env:LocalAi__BaseUrl = 'http://127.0.0.1:11434/'
    $env:LocalAi__ChatModel = $Model
    $env:LocalAi__VisionModel = $Model
    $env:PhotoStorage__Root = Join-Path $script:temp 'photos'
    $randomBytes = New-Object byte[] 48
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($randomBytes) } finally { $rng.Dispose() }
    $env:Jwt__Secret = [Convert]::ToBase64String($randomBytes)

    Write-Host '2. Start isolated API' -ForegroundColor Cyan
    $start = @{
        FilePath = (Get-Command dotnet).Source
        ArgumentList = ('"' + $dll + '" --urls ' + $script:url)
        WorkingDirectory = $project
        PassThru = $true
        WindowStyle = 'Hidden'
        RedirectStandardOutput = $stdout
        RedirectStandardError = $stderr
    }
    $script:process = Start-Process @start
    $ready = $false
    for ($i = 0; $i -lt 60; $i++) {
        if ($script:process.HasExited) { break }
        try {
            $health = Invoke-RestMethod ($script:url + '/health') -TimeoutSec 2
            if ($health.status -eq 'ok') { $ready = $true; break }
        } catch {}
        Start-Sleep -Milliseconds 350
    }
    Check 'Temporary API health' $ready

    Write-Host '3. Live AI chat test' -ForegroundColor Cyan
    $email = 'ai-' + [Guid]::NewGuid().ToString('N') + '@example.com'
    $password = 'TemporarySmoke123!'
    $null = Api 'POST' '/api/v1/auth/register' @{
        email = $email; displayName = 'AI Smoke'; password = $password
    }
    $login = Api 'POST' '/api/v1/auth/token' @{ email = $email; password = $password }
    $token = [string]$login.accessToken
    Check 'Temporary user JWT acquired' (-not [string]::IsNullOrWhiteSpace($token))
    $chat = Api 'POST' '/api/v1/assistant/ai-message' @{
        text = 'Siyah Sony kulakligimi kutuphanede kaybettim. Guvenli bildirim nasil yaparim?'
    } $token
    Check 'Real Gemma inference used (not fallback)' ($chat.aiUsed -eq $true)
    Check 'Turkish AI answer within response limit' (
        -not [string]::IsNullOrWhiteSpace($chat.reply) -and $chat.reply.Length -le 400)
    # A lost-item owner cannot approve a stranger's ownership claim or deliver items.
    $roleReply = $chat.reply.ToLowerInvariant()
    Check 'Lost-owner AI does not instruct approval and delivery' (
        $roleReply -notmatch 'teslimat yap|onaylay.{0,35}teslim|talebi geldiğinde onayla')
    Write-Host ('AI answer: ' + $chat.reply) -ForegroundColor DarkGray

    Write-Host '4. Live AI vision test' -ForegroundColor Cyan
    $report = Api 'POST' '/api/v1/reports/' @{
        reportType = 'Lost'
        category = 'Kulaklik'
        title = 'Temporary headphone test'
        description = 'Disposable automatic test record'
        color = 'Siyah'
        brand = 'Sony'
        locationText = 'Test kutuphane'
        occurredAt = [DateTimeOffset]::UtcNow.AddMinutes(-10).ToString('o')
    } $token
    $reportId = [string]$report.id
    Check 'Temporary report created' (-not [string]::IsNullOrWhiteSpace($reportId))
    $file = Join-Path $script:temp 'headphones.png'
    Make-Image $file
    $uploaded = Upload ('/api/v1/reports/' + $reportId + '/photo/?autoRecognize=true') $token $file
    Check 'Synthetic photo upload succeeded' ($uploaded.StatusCode -eq 201)
    $autoResponse = ConvertFrom-Json -InputObject $uploaded.Content
    Check 'Auto recognition returned a learned-model suggestion' (
        $autoResponse.aiStatus -eq 'ready' -and
        $autoResponse.aiSuggestion.method -eq 'ollama_vision_model_v1')
    Check 'Auto-filled fields require user review' ($autoResponse.aiSuggestion.requiresReview -eq $true)


    $vision = Api 'POST' ('/api/v1/reports/' + $reportId + '/photo/recognize') $null $token
    Check 'Actual Gemma vision model returned suggestion' (
        $vision.method -eq 'ollama_vision_model_v1' -and $vision.requiresReview -eq $true)
    Write-Host ('Vision suggestion: ' + $vision.category + ' / ' + $vision.color +
        ' / ' + $vision.brand) -ForegroundColor DarkGray
    $record = Api 'GET' ('/api/v1/reports/' + $reportId) $null $token
    Check 'Model did not modify saved report' (
        $record.category -eq 'Kulaklik' -and $record.color -eq 'Siyah' -and $record.brand -eq 'Sony')

    Write-Host ('SUCCESS: ' + $script:count + ' live-model integration checks passed.') -ForegroundColor Green
    Write-Host 'Existing PostgreSQL data was NOT changed.' -ForegroundColor Green
    $script:ok = $true
}
catch {
    Write-Host ('REAL MODEL TEST FAILED: ' + $_.Exception.Message) -ForegroundColor Red
    Write-Host ('Diagnostics: ' + $script:temp) -ForegroundColor Yellow
    throw
}
finally {
    if ($null -ne $script:process) {
        try {
            if (-not $script:process.HasExited) {
                Stop-Process -Id $script:process.Id -Force -ErrorAction SilentlyContinue
                $null = $script:process.WaitForExit(3000)
            }
        } catch {}
        $script:process.Dispose()
    }
    foreach ($key in $keys) {
        [Environment]::SetEnvironmentVariable($key, $old[$key], 'Process')
    }
    if ($script:ok) {
        Remove-Item -Path $script:temp -Recurse -Force -ErrorAction SilentlyContinue
    }
}
