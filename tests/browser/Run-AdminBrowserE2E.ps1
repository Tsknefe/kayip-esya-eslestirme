# Real Chrome UI tests against an in-process fake API.
# Does not modify PostgreSQL, SQLite, real admin accounts or running demo.
param(
    [string]$RepoRoot = (Join-Path $env:USERPROFILE 'Desktop\kayip-esya-eslestirme'),
    [string]$Python = 'python'
)

$ErrorActionPreference = 'Stop'
$RepoRoot = [IO.Path]::GetFullPath($RepoRoot)
$tests = Join-Path $RepoRoot 'tests\browser'
if (-not (Test-Path -LiteralPath (Join-Path $tests 'test_admin_panel.py'))) {
    throw 'Browser test file missing; update feature/ownership-verification first.'
}

$command = Get-Command $Python -ErrorAction SilentlyContinue
if ($null -eq $command) {
    throw "Python was not found: $Python. Use -Python with your Python 3 executable."
}
& $command.Source -c 'import playwright.sync_api'
if ($LASTEXITCODE -ne 0) {
    throw 'Playwright is missing. Install only into your chosen Python environment: python -m pip install playwright'
}

Write-Host 'Running isolated real-Chrome admin panel UI tests...' -ForegroundColor Cyan
Write-Host 'No real backend, PostgreSQL, JWT, Docker or Ollama is used.' -ForegroundColor Cyan
Push-Location $RepoRoot
try {
    & $command.Source -m unittest discover -s $tests -p 'test_admin_panel.py' -v
    if ($LASTEXITCODE -ne 0) {
        throw ('Browser UI regression tests failed (exit code ' + $LASTEXITCODE + ').')
    }
    Write-Host 'Browser UI test suite passed.' -ForegroundColor Green
}
finally {
    Pop-Location
}
