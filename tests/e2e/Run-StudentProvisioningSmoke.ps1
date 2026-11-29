# Compatibility entry point: direct provisioning is retired (HTTP 410).
param([string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path)
$ErrorActionPreference = 'Stop'
$target = Join-Path $RepoRoot 'tests\e2e\Run-StudentApplicationReviewSmoke.ps1'
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $target -RepoRoot $RepoRoot
if ($LASTEXITCODE -ne 0) { throw 'Student approval security regression failed.' }
Write-Host 'STUDENT PROVISIONING SMOKE PASSED (approval flow)' -ForegroundColor Green
