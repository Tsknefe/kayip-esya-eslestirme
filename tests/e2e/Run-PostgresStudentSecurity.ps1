param([string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path)
$ErrorActionPreference = 'Stop'
& {
    Set-Location -LiteralPath $RepoRoot
    $root = $PWD.Path
    if (!(Test-Path -LiteralPath (Join-Path $root 'KayipEsya.slnx'))) { throw 'Unexpected repository root.' }
    $path = Join-Path $root 'tests/e2e/Run-StudentApplicationReviewSmoke.ps1'
    $source = [IO.File]::ReadAllText($path).Replace("`r`n","`n")
    function Replace-Exact([string]$text,[string]$old,[string]$new,[string]$label) {
        # Normalize the source AND both here-string anchors on Windows.
        $text = $text.Replace("`r`n","`n")
        $old = $old.Replace("`r`n","`n")
        $new = $new.Replace("`r`n","`n")
        $count = [regex]::Matches($text,[regex]::Escape($old)).Count
        if ($count -ne 1) { throw "Unexpected smoke test source: $label (matches: $count)" }
        Write-Host "[OK] Source anchor: $label" -ForegroundColor Green
        return $text.Replace($old,$new)
    }
    $source = Replace-Exact $source "'Database__Provider' = 'Sqlite'" "'Database__Provider' = 'Postgres'" 'provider'
    $source = Replace-Exact $source '$env:Database__ApplyPostgresMigrationsOnStartup = ''false''' '$env:Database__ApplyPostgresMigrationsOnStartup = ''true''' 'migration flag'
    $old = @'
    $env:ConnectionStrings__Postgres =
        'Host=127.0.0.1;Port=1;Database=isolated;Username=test;Password=test'
'@
    $new = @'
    if ($env:KE_APPROVAL_TEST_CONTAINER -notmatch '^ke-approval-review-[a-f0-9]{12}$' -or
        $env:ConnectionStrings__Postgres -notmatch '^Host=127\.0\.0\.1;Port=[0-9]+;Database=student_synthetic;Username=postgres;Password=[a-f0-9]{32}$') {
        throw 'Unsafe PostgreSQL test configuration.'
    }
'@
    $source = Replace-Exact $source $old $new 'isolated connection guard'
    Write-Host '[OK] Connection guard prepared before Docker startup' -ForegroundColor Green
    $start = $source.IndexOf('    $dbPath = Join-Path')
    $end = $source.IndexOf('    $admin = Post-Json')
    if ($start -lt 0 -or $end -le $start -or -not $source.Substring($start,$end-$start).Contains('import sqlite3')) { throw 'Unexpected fixture block.' }
    $fixture = @'
    $container = $env:KE_APPROVAL_TEST_CONTAINER
    $guidValue = ([guid]$adminId).ToString('D')
    $sql = @"
BEGIN;
CREATE TEMP TABLE fixture_legal ON COMMIT DROP AS
 SELECT l.* FROM "RegistrationLegalAcceptances" l JOIN "Users" u ON u."Id" = l."UserId" WHERE u."Email" = 'admin@example.test';
DO `$`$ BEGIN
 IF (SELECT count(*) FROM "Users") <> 2 OR (SELECT count(*) FROM "RegistrationLegalAcceptances") <> 2 OR (SELECT count(*) FROM fixture_legal) <> 1 THEN
  RAISE EXCEPTION 'Unexpected synthetic fixture counts';
 END IF;
END `$`$;
DELETE FROM "RegistrationLegalAcceptances" WHERE "UserId" IN (SELECT "UserId" FROM fixture_legal);
UPDATE "Users" SET "Id" = '$guidValue'::uuid WHERE "Email" = 'admin@example.test';
UPDATE fixture_legal SET "UserId" = '$guidValue'::uuid;
INSERT INTO "RegistrationLegalAcceptances" SELECT * FROM fixture_legal;
DO `$`$ BEGIN
 IF (SELECT count(*) FROM "Users" WHERE "Id" = '$guidValue'::uuid AND "Email" = 'admin@example.test') <> 1 OR (SELECT count(*) FROM "RegistrationLegalAcceptances" WHERE "UserId" = '$guidValue'::uuid) <> 1 OR (SELECT count(*) FROM "RegistrationLegalAcceptances") <> 2 THEN
  RAISE EXCEPTION 'Synthetic admin evidence mismatch';
 END IF;
END `$`$;
COMMIT;
SELECT count(*) FROM "Users" WHERE "Id" = '$guidValue'::uuid;
"@
    $updated = ($sql | docker exec -i $container psql -X -w -q -A -t -U postgres -d student_synthetic -v ON_ERROR_STOP=1 | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or $updated -ne '1') { throw 'Synthetic PostgreSQL admin preparation failed.' }
    Write-Host '[OK] PostgreSQL synthetic administrator prepared' -ForegroundColor Green
'@
    $source = $source.Substring(0,$start) + $fixture + "`n`n" + $source.Substring($end)
    $start = $source.LastIndexOf('    $python = @"')
    $end = $source.IndexOf("    Write-Host 'STUDENT APPLICATION REVIEW SMOKE PASSED'")
    if ($start -lt 0 -or $end -le $start -or -not $source.Substring($start,$end-$start).Contains('RegistrationLegalAcceptances')) { throw 'Unexpected persistence test block.' }
    $verify = @'
    $sql = @"
SELECT count(*) FROM "StudentApplications";
SELECT count(*) FROM "StudentApplications" WHERE "Status" = 1 AND "ApprovedUserId" = "Id" AND "PasswordHash" IS NULL AND "ReviewedAtUtc" IS NOT NULL AND "ReviewedByUserId" = '$adminId'::uuid AND "DecisionReasonCode" = 'verified';
SELECT count(*) FROM "StudentApplications" WHERE "Status" = 2 AND "ApprovedUserId" IS NULL AND "PasswordHash" IS NULL AND "ReviewedAtUtc" IS NOT NULL AND "ReviewedByUserId" = '$adminId'::uuid AND "DecisionReasonCode" = 'identity_not_verified';
SELECT count(*) FROM "Users" WHERE "StudentNumber" IS NOT NULL;
SELECT count(*) FROM "Users" u JOIN "StudentApplications" a ON u."Id" = a."Id" WHERE a."Status" = 1 AND u."StudentNumber" = '000123456' AND u."PasswordHash" IS NOT NULL;
SELECT count(*) FROM "RegistrationLegalAcceptances";
SELECT count(*) FROM "Users";
SELECT count(*) FROM "RegistrationLegalAcceptances" l JOIN "Users" u ON l."UserId" = u."Id";
SELECT count(*) FROM "RegistrationLegalAcceptances" l JOIN "StudentApplications" a ON l."UserId" = a."ApprovedUserId" WHERE a."Status" = 1 AND l."PrivacyNoticeVersion" = a."PrivacyNoticeVersion" AND l."PrivacyNoticeSha256" = a."PrivacyNoticeSha256" AND l."TermsVersion" = a."TermsVersion" AND l."TermsSha256" = a."TermsSha256" AND l."PrivacyAcknowledgedAtUtc" = a."PrivacyAcknowledgedAtUtc" AND l."TermsAcceptedAtUtc" = a."TermsAcceptedAtUtc";
SELECT count(*) FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261128155747_PostgresStudentApprovalPrivacy';
"@
    $result = @($sql | docker exec -i $container psql -X -w -q -A -t -U postgres -d student_synthetic -v ON_ERROR_STOP=1)
    if ($LASTEXITCODE -ne 0 -or ($result -join '|') -ne '2|1|1|1|1|3|3|3|1|1') { throw 'PostgreSQL persistence validation failed.' }
    Write-Host '[OK] PostgreSQL approval and rejection states verified' -ForegroundColor Green
    Write-Host '[OK] Exactly one student, three accounts and three linked legal acceptances persisted' -ForegroundColor Green
    Write-Host '[OK] Completed application password hashes cleared' -ForegroundColor Green
    Write-Host '[OK] Legal evidence, reviewer and migration verified' -ForegroundColor Green
'@
    $source = $source.Substring(0,$start) + $verify + "`n`n" + $source.Substring($end)
    $source = $source.Replace('disposable SQLite database','disposable PostgreSQL database')
    $tokens = $null; $errors = $null
    $null = [System.Management.Automation.Language.Parser]::ParseInput($source,[ref]$tokens,[ref]$errors)
    if (@($errors).Count -ne 0) { $errors | Format-List Message,Extent | Out-Host; throw 'Generated test syntax invalid.' }
    Write-Host '[OK] Generated PowerShell syntax verified' -ForegroundColor Green
    $name = 'ke-approval-review-' + [guid]::NewGuid().ToString('N').Substring(0,12)
    $launcher = Join-Path $env:TEMP "$name.ps1"
    $keys = @('POSTGRES_PASSWORD','KE_APPROVAL_TEST_CONTAINER','ConnectionStrings__Postgres')
    $previous = @{}
    foreach ($key in $keys) { $previous[$key] = [Environment]::GetEnvironmentVariable($key,'Process') }
    $created = $false
    try {
        dotnet build KayipEsya.slnx --configuration Debug
        if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
        $image = (docker image inspect 'postgres:17-alpine' --format '{{.Id}}' | Out-String).Trim()
        if ($LASTEXITCODE -ne 0 -or $image -notmatch '^sha256:[a-f0-9]{64}$') { throw 'Local PostgreSQL image missing.' }
        $password = [guid]::NewGuid().ToString('N')
        $env:POSTGRES_PASSWORD = $password
        $env:KE_APPROVAL_TEST_CONTAINER = $name
        docker run -d --pull never --name $name --publish '127.0.0.1::5432' --tmpfs '/var/lib/postgresql/data:rw,size=512m,mode=0700' --env POSTGRES_PASSWORD --env POSTGRES_DB=student_synthetic $image | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Temporary PostgreSQL startup failed.' }
        $created = $true
        $mapped = (docker port $name 5432/tcp | Out-String).Trim()
        if ($LASTEXITCODE -ne 0 -or $mapped -notmatch '^127\.0\.0\.1:([0-9]+)$') { throw 'Unsafe test port mapping.' }
        $port = [int]$Matches[1]
        if ($port -lt 1024 -or $port -in @(5432,5433,5434)) { throw 'Unsafe test port.' }
        $ready = $false
        for ($i=0; $i -lt 120; $i++) {
            docker exec $name pg_isready -h 127.0.0.1 -U postgres -d student_synthetic *> $null
            if ($LASTEXITCODE -eq 0) { $ready = $true; break }
            Start-Sleep -Milliseconds 500
        }
        if (-not $ready) { throw 'Temporary PostgreSQL not ready.' }
        $env:ConnectionStrings__Postgres = "Host=127.0.0.1;Port=$port;Database=student_synthetic;Username=postgres;Password=$password"
        [IO.File]::WriteAllText($launcher,$source,[Text.UTF8Encoding]::new($false))
        powershell.exe -NoProfile -ExecutionPolicy Bypass -File $launcher -RepoRoot $root
        if ($LASTEXITCODE -ne 0) { throw 'PostgreSQL review test failed.' }
    }
    finally {
        foreach ($key in $keys) { [Environment]::SetEnvironmentVariable($key,$previous[$key],'Process') }
        if (Test-Path -LiteralPath $launcher) { Remove-Item -LiteralPath $launcher }
        if ($created) {
            docker rm -f -v $name | Out-Null
            if ($LASTEXITCODE -ne 0) { throw 'Temporary container cleanup failed.' }
        }
    }
    Write-Host '[OK] Isolated test cleanup completed' -ForegroundColor Green
    Write-Host 'POSTGRES STUDENT APPLICATION REVIEW PASSED' -ForegroundColor Green
    Write-Host 'POSTGRES STUDENT SECURITY PASSED' -ForegroundColor Green
}
